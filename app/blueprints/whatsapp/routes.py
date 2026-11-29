from flask import render_template, jsonify, request, current_app
from flask_login import login_required
from app.blueprints.whatsapp import whatsapp_bp
from app.utils import call_wa_service, clear_wa_status_cache


@whatsapp_bp.route('/whatsapp')
@login_required
def index():
    return render_template('whatsapp/index.html', active_page='whatsapp')


@whatsapp_bp.route('/api/wa/status')
@login_required
def status():
    clear_wa_status_cache()
    return jsonify(call_wa_service('GET', '/status'))


@whatsapp_bp.route('/api/wa/qr')
@login_required
def qr():
    return jsonify(call_wa_service('GET', '/qr'))


@whatsapp_bp.route('/api/wa/disconnect', methods=['POST'])
@login_required
def disconnect():
    result = call_wa_service('POST', '/logout')
    clear_wa_status_cache()
    return jsonify(result)


@whatsapp_bp.route('/api/wa/node/stop', methods=['POST'])
@login_required
def node_stop():
    fn = current_app.config.get('NODE_STOP')
    if fn:
        fn()
        clear_wa_status_cache()
        return jsonify({'success': True})
    return jsonify({'success': False, 'error': 'Not available — start via main.py'})


@whatsapp_bp.route('/api/wa/node/start', methods=['POST'])
@login_required
def node_start():
    fn = current_app.config.get('NODE_START')
    if fn:
        import threading
        threading.Thread(target=fn, daemon=True).start()
        clear_wa_status_cache()
        return jsonify({'success': True})
    return jsonify({'success': False, 'error': 'Not available — start via main.py'})
