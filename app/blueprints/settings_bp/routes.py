import bcrypt
from flask import render_template, request, redirect, url_for, flash, jsonify
from flask_login import login_required, current_user
from app.blueprints.settings_bp import settings_bp
from app.models import User
from app.extensions import db
from app.utils import get_setting, set_setting, call_wa_service, clear_settings_cache, clear_wa_status_cache


@settings_bp.route('/settings', methods=['GET', 'POST'])
@login_required
def index():
    if request.method == 'POST':
        action = request.form.get('action', 'save_settings')

        if action == 'save_settings':
            set_setting('wa_service_url', request.form.get('wa_service_url', 'http://127.0.0.1:3000').strip())
            set_setting('send_delay_ms',  request.form.get('send_delay_ms', '1000').strip())
            set_setting('app_name',       request.form.get('app_name', '').strip())
            set_setting('company_name',   request.form.get('company_name', '').strip())
            clear_wa_status_cache()
            flash('Settings saved.', 'success')

        elif action == 'change_username':
            new_username = request.form.get('new_username', '').strip()
            password     = request.form.get('current_password_u', '').encode()
            user         = User.query.get(current_user.id)

            if not new_username:
                flash('Username cannot be empty.', 'danger')
            elif len(new_username) < 3:
                flash('Username must be at least 3 characters.', 'danger')
            elif not new_username.replace('_', '').replace('-', '').replace('.', '').isalnum():
                flash('Username may only contain letters, numbers, -, _ and .', 'danger')
            elif new_username != user.username and User.query.filter_by(username=new_username).first():
                flash('That username is already taken.', 'danger')
            elif not bcrypt.checkpw(password, user.password.encode()):
                flash('Current password is incorrect.', 'danger')
            else:
                user.username = new_username
                db.session.commit()
                flash('Username updated successfully.', 'success')

        elif action == 'change_password':
            old_pw  = request.form.get('old_password', '').encode()
            new_pw  = request.form.get('new_password', '').encode()
            confirm = request.form.get('confirm_password', '').encode()
            user    = User.query.get(current_user.id)
            if not bcrypt.checkpw(old_pw, user.password.encode()):
                flash('Current password is incorrect.', 'danger')
            elif new_pw != confirm:
                flash('New passwords do not match.', 'danger')
            elif len(new_pw) < 6:
                flash('Password must be at least 6 characters.', 'danger')
            else:
                user.password = bcrypt.hashpw(new_pw, bcrypt.gensalt()).decode()
                db.session.commit()
                flash('Password changed successfully.', 'success')

        return redirect(url_for('settings_bp.index'))

    settings = {
        'wa_service_url': get_setting('wa_service_url', 'http://127.0.0.1:3000'),
        'send_delay_ms':  get_setting('send_delay_ms', '1000'),
        'app_name':       get_setting('app_name', 'WA Bulk Sender'),
        'company_name':   get_setting('company_name', ''),
    }
    return render_template('settings/index.html', active_page='settings', settings=settings)


@settings_bp.route('/api/wa/ping')
@login_required
def ping():
    result = call_wa_service('GET', '/status')
    return jsonify(result)
