"""
main.py — Entry point for the WhatsApp Bot Flask application.
Handles:
  - Resolving data directory (beside EXE when packaged, beside main.py in dev)
  - Starting the Node.js whatsapp-service as a subprocess
  - Opening the browser
  - Running the Flask dev server (or waitress in production)
"""

import os
import sys
import time
import signal
import socket
import threading
import subprocess
import webbrowser

# ── Path helpers ─────────────────────────────────────────────────────────────

def is_packaged() -> bool:
    """True when running as a PyInstaller frozen EXE."""
    return getattr(sys, 'frozen', False)

def app_dir() -> str:
    """Directory that contains the EXE (or main.py in dev mode)."""
    if is_packaged():
        return os.path.dirname(sys.executable)
    return os.path.dirname(os.path.abspath(__file__))

def resource_dir() -> str:
    """
    Directory containing bundled read-only resources (templates, static, etc.).
    In packaged mode this is sys._MEIPASS (the temp extraction folder).
    In dev mode it's the project root.
    """
    if is_packaged():
        return sys._MEIPASS  # noqa: F821 — only defined when frozen
    return os.path.dirname(os.path.abspath(__file__))

def data_dir() -> str:
    """
    Persistent data directory: app.db, uploads, secret.key, logs.
    Always lives beside the EXE / beside main.py so it survives re-installs.
    """
    d = os.path.join(app_dir(), 'data')
    os.makedirs(d, exist_ok=True)
    return d

def node_service_dir() -> str:
    """whatsapp-service/ folder — beside EXE in packaged mode."""
    return os.path.join(app_dir(), 'whatsapp-service')

# ── Port availability ─────────────────────────────────────────────────────────

def port_free(port: int) -> bool:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
        try:
            s.bind(('127.0.0.1', port))
            return True
        except OSError:
            return False

def wait_for_port(port: int, timeout: float = 30.0) -> bool:
    deadline = time.time() + timeout
    while time.time() < deadline:
        with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
            s.settimeout(0.5)
            try:
                s.connect(('127.0.0.1', port))
                return True
            except (ConnectionRefusedError, socket.timeout, OSError):
                pass
        time.sleep(0.5)
    return False

# ── Node.js whatsapp-service ─────────────────────────────────────────────────

_node_proc: subprocess.Popen | None = None

def start_node_service(flask_port: int = 5000) -> bool:
    """
    Starts the Node.js whatsapp-service on port 3000.
    Returns True if successfully started (or already running).
    flask_port: the port Flask is listening on, forwarded to Node so it can
                send webhook callbacks to the correct URL.
    """
    global _node_proc

    svc_dir = node_service_dir()
    server_js = os.path.join(svc_dir, 'server.js')

    if not os.path.isfile(server_js):
        print(f'[WhatsApp Service] server.js not found at {server_js}', flush=True)
        print('[WhatsApp Service] Skipping — connect manually via Settings.', flush=True)
        return False

    if not port_free(3000):
        print('[WhatsApp Service] Port 3000 already in use — assuming service is running.', flush=True)
        return True

    # Resolve node executable: the copy bundled in the release ZIP (node\node.exe
    # beside the app) first, so shop PCs do not need Node.js installed.
    node_exe = 'node'
    bundled = os.path.join(app_dir(), 'node', 'node.exe')
    if os.path.isfile(bundled):
        node_exe = bundled
    elif sys.platform == 'win32':
        import shutil
        node_exe = shutil.which('node') or 'node'

    env = os.environ.copy()
    env['WA_SESSION_DIR'] = os.path.join(data_dir(), 'wa_session')
    env['WA_FLASK_PORT']  = str(flask_port)   # so Node knows where to POST webhook events
    os.makedirs(env['WA_SESSION_DIR'], exist_ok=True)

    log_path = os.path.join(data_dir(), 'whatsapp-service.log')
    log_file = open(log_path, 'a', encoding='utf-8')

    try:
        _node_proc = subprocess.Popen(
            [node_exe, server_js],
            cwd=svc_dir,
            env=env,
            stdout=log_file,
            stderr=log_file,
            creationflags=subprocess.CREATE_NO_WINDOW if sys.platform == 'win32' else 0,
        )
        print(f'[WhatsApp Service] Started (PID {_node_proc.pid}). Log: {log_path}', flush=True)
    except FileNotFoundError:
        print('[WhatsApp Service] node not found in PATH. Install Node.js v16+.', flush=True)
        return False

    # Wait up to 10s for it to listen
    if wait_for_port(3000, timeout=10):
        print('[WhatsApp Service] Ready on http://127.0.0.1:3000', flush=True)
        return True
    else:
        print('[WhatsApp Service] Did not start within 10 seconds — check log.', flush=True)
        return False


def stop_node_service():
    global _node_proc
    if _node_proc and _node_proc.poll() is None:
        print('[WhatsApp Service] Stopping…', flush=True)
        _node_proc.terminate()
        try:
            _node_proc.wait(timeout=5)
        except subprocess.TimeoutExpired:
            _node_proc.kill()
        _node_proc = None

# ── Flask app ─────────────────────────────────────────────────────────────────

def open_browser(port: int):
    def _open():
        time.sleep(1.5)
        webbrowser.open(f'http://127.0.0.1:{port}')
    threading.Thread(target=_open, daemon=True).start()


def run():
    flask_port = 5000

    # If port 5000 is busy try 5001, 5002, …
    for p in range(5000, 5010):
        if port_free(p):
            flask_port = p
            break

    print(f'[App] Data dir : {data_dir()}', flush=True)
    print(f'[App] Resources: {resource_dir()}', flush=True)

    # Start Node service (non-fatal if missing) — pass the actual Flask port
    start_node_service(flask_port=flask_port)

    # Create Flask app
    from app import create_app
    flask_app = create_app(data_dir=data_dir(), resource_dir=resource_dir())
    # Expose node service controls to Flask routes
    flask_app.config['NODE_STOP']  = stop_node_service
    flask_app.config['NODE_START'] = start_node_service

    # Open browser once Flask is up
    open_browser(flask_port)

    print(f'[App] Flask running on http://127.0.0.1:{flask_port}', flush=True)
    print('[App] Press Ctrl+C to quit.', flush=True)

    # Graceful shutdown
    def _shutdown(signum, frame):
        stop_node_service()
        sys.exit(0)

    signal.signal(signal.SIGINT,  _shutdown)
    signal.signal(signal.SIGTERM, _shutdown)

    try:
        if is_packaged():
            # Use waitress (a pure-Python WSGI server) in packaged mode
            try:
                from waitress import serve
                serve(flask_app, host='127.0.0.1', port=flask_port, threads=4)
            except ImportError:
                # Fallback to Flask dev server (not ideal, but works)
                flask_app.run(host='127.0.0.1', port=flask_port, debug=False, use_reloader=False)
        else:
            flask_app.run(host='127.0.0.1', port=flask_port, debug=True, use_reloader=False)
    finally:
        stop_node_service()


if __name__ == '__main__':
    run()
