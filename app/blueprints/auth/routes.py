import bcrypt
from datetime import datetime, timedelta
from flask import render_template, request, redirect, url_for, session
from flask_login import login_user, logout_user, login_required, current_user
from app.blueprints.auth import auth_bp
from app.models import User

_MAX_ATTEMPTS    = 5
_LOCKOUT_SECONDS = 15 * 60   # 15 minutes


def _get_lockout_state():
    """Return (is_locked, remaining_minutes) from session."""
    attempts   = session.get('login_attempts', 0)
    last_fail  = session.get('login_last_fail')
    if attempts >= _MAX_ATTEMPTS and last_fail:
        elapsed   = (datetime.utcnow() - datetime.fromisoformat(last_fail)).total_seconds()
        remaining = _LOCKOUT_SECONDS - elapsed
        if remaining > 0:
            return True, max(1, int(remaining // 60))
        # Lock expired — reset counters
        session.pop('login_attempts', None)
        session.pop('login_last_fail', None)
    return False, 0


@auth_bp.route('/login', methods=['GET', 'POST'])
def login():
    if current_user.is_authenticated:
        return redirect(url_for('dashboard.index'))

    locked, locked_minutes = _get_lockout_state()

    error = None
    if request.method == 'POST':
        if locked:
            return render_template('login.html',
                                   error=None,
                                   locked=True,
                                   locked_minutes=locked_minutes)

        username = request.form.get('username', '').strip()
        password = request.form.get('password', '').encode()
        user     = User.query.filter_by(username=username).first()

        if user and bcrypt.checkpw(password, user.password.encode()):
            # Successful login — clear any lockout state
            session.pop('login_attempts', None)
            session.pop('login_last_fail', None)
            login_user(user, remember=True)
            return redirect(request.args.get('next') or url_for('dashboard.index'))

        # Failed login
        attempts = session.get('login_attempts', 0) + 1
        session['login_attempts']  = attempts
        session['login_last_fail'] = datetime.utcnow().isoformat()
        remaining = _MAX_ATTEMPTS - attempts

        if remaining <= 0:
            locked         = True
            locked_minutes = _LOCKOUT_SECONDS // 60
            error          = None   # show locked banner instead
        elif remaining <= 2:
            error = f'Invalid credentials. {remaining} attempt{"s" if remaining > 1 else ""} left before lockout.'
        else:
            error = 'Invalid username or password.'

    return render_template('login.html',
                           error=error,
                           locked=locked,
                           locked_minutes=locked_minutes)


@auth_bp.route('/logout')
@login_required
def logout():
    logout_user()
    return redirect(url_for('auth.login'))
