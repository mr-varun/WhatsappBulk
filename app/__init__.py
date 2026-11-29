import os
import re
import secrets
from flask import Flask
from app.extensions import db, login_manager, csrf
from app.models import User, Setting
import bcrypt


def create_app(data_dir: str = None, resource_dir: str = None) -> Flask:
    """
    Application factory.

    data_dir     — writable directory for app.db, uploads, secret.key, logs.
                   Defaults to <project_root>/instance/ in dev.
    resource_dir — read-only directory containing the bundled app package
                   (templates, static). Defaults to the project root.
                   In PyInstaller frozen mode pass sys._MEIPASS.
    """
    if data_dir is None:
        data_dir = os.path.join(os.path.dirname(__file__), '..', 'instance')
    data_dir = os.path.abspath(data_dir)
    os.makedirs(data_dir, exist_ok=True)
    os.makedirs(os.path.join(data_dir, 'uploads'), exist_ok=True)

    if resource_dir is None:
        resource_dir = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

    # Resolve template/static paths from resource_dir (works for both dev and
    # PyInstaller frozen mode where the app package is in sys._MEIPASS/app/)
    app_pkg_dir   = os.path.join(resource_dir, 'app')
    template_dir  = os.path.join(app_pkg_dir, 'templates')
    static_dir    = os.path.join(app_pkg_dir, 'static')

    app = Flask(
        __name__,
        template_folder=template_dir,
        static_folder=static_dir,
        static_url_path='/static',
    )

    # ── Secret key (persisted so sessions survive restarts) ───────────────────
    secret_file = os.path.join(data_dir, 'secret.key')
    if os.path.exists(secret_file):
        app.config['SECRET_KEY'] = open(secret_file).read().strip()
    else:
        key = secrets.token_hex(32)
        open(secret_file, 'w').write(key)
        app.config['SECRET_KEY'] = key

    # ── Flask config ──────────────────────────────────────────────────────────
    app.config['SQLALCHEMY_DATABASE_URI']       = f'sqlite:///{data_dir}/app.db'
    app.config['SQLALCHEMY_ENGINE_OPTIONS']     = {'connect_args': {'check_same_thread': False}}
    app.config['SQLALCHEMY_TRACK_MODIFICATIONS'] = False
    app.config['WTF_CSRF_FIELD_NAME']           = '_csrf_token'
    app.config['UPLOAD_FOLDER']                 = os.path.join(data_dir, 'uploads')
    app.config['MAX_CONTENT_LENGTH']            = 100 * 1024 * 1024
    app.config['DATA_DIR']                      = data_dir

    # ── Extensions ────────────────────────────────────────────────────────────
    db.init_app(app)
    login_manager.init_app(app)
    csrf.init_app(app)

    @login_manager.user_loader
    def load_user(user_id):
        return User.query.get(int(user_id))

    # ── Blueprints ────────────────────────────────────────────────────────────
    from app.blueprints.auth         import auth_bp
    from app.blueprints.dashboard    import dashboard_bp
    from app.blueprints.templates_bp import templates_bp
    from app.blueprints.contacts     import contacts_bp
    from app.blueprints.send         import send_bp
    from app.blueprints.campaigns    import campaigns_bp
    from app.blueprints.inbox        import inbox_bp
    from app.blueprints.autoreply    import autoreply_bp
    from app.blueprints.history      import history_bp
    from app.blueprints.reports      import reports_bp
    from app.blueprints.media        import media_bp
    from app.blueprints.whatsapp     import whatsapp_bp
    from app.blueprints.settings_bp  import settings_bp
    from app.blueprints.webhook      import webhook_bp

    app.register_blueprint(auth_bp)
    app.register_blueprint(dashboard_bp)
    app.register_blueprint(templates_bp)
    app.register_blueprint(contacts_bp)
    app.register_blueprint(send_bp)
    app.register_blueprint(campaigns_bp)
    app.register_blueprint(inbox_bp)
    app.register_blueprint(autoreply_bp)
    app.register_blueprint(history_bp)
    app.register_blueprint(reports_bp)
    app.register_blueprint(media_bp)
    app.register_blueprint(whatsapp_bp)
    app.register_blueprint(settings_bp)
    app.register_blueprint(webhook_bp)

    # ── Jinja2 globals and filters ────────────────────────────────────────────
    from app.utils import get_unread_count, get_wa_status, format_date, format_bytes, get_setting

    app.jinja_env.globals['get_unread_count'] = get_unread_count
    app.jinja_env.globals['get_wa_status']    = get_wa_status
    app.jinja_env.globals['format_date']      = format_date
    app.jinja_env.globals['format_bytes']     = format_bytes
    app.jinja_env.globals['get_setting']      = get_setting
    app.jinja_env.globals['APP_VERSION']      = '2.1'

    # APP_NAME is served via context processor so Settings changes reflect instantly
    @app.context_processor
    def inject_app_globals():
        return {'APP_NAME': get_setting('app_name', 'WA Bulk Sender')}

    # Filter: extract {{variable}} names from a template string
    def extract_vars_filter(text: str) -> list:
        return list(dict.fromkeys(re.findall(r'\{\{(\w+)\}\}', text or '')))

    app.jinja_env.filters['extract_vars'] = extract_vars_filter

    # ── Error handlers ───────────────────────────────────────────────────────
    from flask import render_template as _rt

    @app.errorhandler(404)
    def not_found(e):
        return _rt('errors/404.html'), 404

    @app.errorhandler(500)
    def server_error(e):
        return _rt('errors/500.html'), 500

    # ── DB init + seed ────────────────────────────────────────────────────────
    with app.app_context():
        db.create_all()
        _seed()

    # ── Campaign background worker ────────────────────────────────────────────
    from app import campaign_worker
    campaign_worker.start(app)

    return app


def _seed():
    # Default admin user
    if not User.query.first():
        hashed = bcrypt.hashpw(b'admin123', bcrypt.gensalt()).decode()
        db.session.add(User(username='admin', password=hashed, email='admin@example.com'))
        db.session.commit()

    # Default settings
    defaults = {
        'wa_service_url': 'http://127.0.0.1:3000',
        'send_delay_ms':  '1000',
        'app_name':       'WA Bulk Sender',
        'company_name':   '',
    }
    for key, val in defaults.items():
        if not Setting.query.filter_by(setting_key=key).first():
            db.session.add(Setting(setting_key=key, setting_value=val))
    db.session.commit()
