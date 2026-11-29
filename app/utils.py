import re, math, threading, os, base64, mimetypes
from datetime import datetime
from flask import g
import requests as req
from app.extensions import db

# ── Timezone ──────────────────────────────────────────────────────────────────
try:
    from zoneinfo import ZoneInfo
    _IST = ZoneInfo('Asia/Kolkata')          # works when tzdata is installed
except Exception:
    from datetime import timezone, timedelta
    _IST = timezone(timedelta(hours=5, minutes=30))  # fixed UTC+5:30 (India has no DST)

def now_ist() -> datetime:
    """Return current naive datetime in IST (UTC+5:30)."""
    return datetime.now(_IST).replace(tzinfo=None)

# ── Settings cache ────────────────────────────────────────────────────────────
_settings_cache: dict = {}
_settings_lock = threading.Lock()


def get_setting(key: str, default: str = '') -> str:
    with _settings_lock:
        if key in _settings_cache:
            return _settings_cache[key]
    from app.models import Setting
    try:
        row = Setting.query.filter_by(setting_key=key).first()
    except Exception:
        return default
    val = row.setting_value if row else default
    with _settings_lock:
        _settings_cache[key] = val
    return val


def set_setting(key: str, value: str) -> None:
    from app.models import Setting
    with _settings_lock:
        _settings_cache.pop(key, None)
    row = Setting.query.filter_by(setting_key=key).first()
    if row:
        row.setting_value = value
    else:
        db.session.add(Setting(setting_key=key, setting_value=value))
    db.session.commit()
    with _settings_lock:
        _settings_cache[key] = value


def clear_settings_cache():
    with _settings_lock:
        _settings_cache.clear()


# ── WhatsApp Service ──────────────────────────────────────────────────────────
_wa_status_cache      = None
_wa_status_cache_lock = threading.Lock()


def call_wa_service(method: str, endpoint: str, data: dict = None) -> dict:
    base = get_setting('wa_service_url', 'http://127.0.0.1:3000').rstrip('/')
    url  = base + endpoint
    try:
        if method.upper() == 'POST':
            r = req.post(url, json=data or {}, timeout=120)
        else:
            r = req.get(url, timeout=5)
        r.raise_for_status()
        return r.json()
    except req.exceptions.ConnectionError:
        return {'success': False, 'status': 'unreachable', 'error': 'Service not running'}
    except req.exceptions.Timeout:
        return {'success': False, 'status': 'unreachable', 'error': 'Service timeout'}
    except Exception as e:
        return {'success': False, 'error': str(e)}


def get_wa_status() -> dict:
    global _wa_status_cache
    with _wa_status_cache_lock:
        if _wa_status_cache is None:
            _wa_status_cache = call_wa_service('GET', '/status')
        return _wa_status_cache


def clear_wa_status_cache():
    global _wa_status_cache
    with _wa_status_cache_lock:
        _wa_status_cache = None


def send_wa_message(phone: str, message: str, media_url: str = None) -> dict:
    payload = {'phone': phone, 'message': message}
    if media_url:
        # Extract filename from URL like http://127.0.0.1:5000/uploads/abc123.jpg
        # and read the file directly from disk — no HTTP round-trip needed.
        if '/uploads/' in media_url:
            from flask import current_app
            filename = media_url.split('/uploads/')[-1].split('?')[0]
            filepath = os.path.join(current_app.config['UPLOAD_FOLDER'], filename)
            if os.path.exists(filepath):
                mime = mimetypes.guess_type(filepath)[0] or 'application/octet-stream'
                with open(filepath, 'rb') as f:
                    b64 = base64.b64encode(f.read()).decode()
                payload['mediaBase64'] = b64
                payload['mediaMime']   = mime
                payload['mediaName']   = filename
            else:
                return {'success': False, 'error': f'Media file not found: {filename}'}
        else:
            return {'success': False, 'error': 'Unsupported media_url format (must be a local /uploads/ path)'}
    return call_wa_service('POST', '/send', payload)


# ── Phone normalisation ────────────────────────────────────────────────────────
def normalise_phone(phone: str) -> str:
    """
    Normalise a phone number to E.164 (+<digits>) format.
    Also strips WhatsApp JID suffixes (@c.us, @g.us, @s.whatsapp.net) in case
    they slip through from the Node.js service.
    """
    if not phone:
        return ''
    phone = phone.strip()
    # Safety net: strip WhatsApp multi-device ID suffix (e.g. "919800000000:3")
    phone = re.sub(r':\d+', '', phone)
    # Safety net: strip any leftover WhatsApp JID domain suffix (@c.us, @g.us, etc.)
    phone = re.sub(r'@[A-Za-z0-9._-]+$', '', phone)
    if phone.startswith('+'):
        return '+' + re.sub(r'[^0-9]', '', phone[1:])
    digits = re.sub(r'[^0-9]', '', phone)
    if len(digits) == 10:
        return '+91' + digits   # assume India if 10-digit bare number
    if len(digits) > 10:
        return '+' + digits
    return phone   # return as-is for short/unusual numbers


# ── Template variables ─────────────────────────────────────────────────────────
def extract_variables(content: str) -> list:
    """Return unique variable names found in {{varname}} placeholders."""
    return list(dict.fromkeys(re.findall(r'\{\{(\w+)\}\}', content or '')))


def resolve_message(template: str, contact: dict, var_mappings: dict) -> str:
    """
    Replace {{var}} placeholders using var_mappings config.
    var_mappings: {var_name: {'src': 'contact_name'|'contact_phone'|'custom', 'value': '...'}}
    """
    result = template
    for var, cfg in (var_mappings or {}).items():
        if isinstance(cfg, dict):
            src = cfg.get('src', 'custom')
            val = cfg.get('value', '')
        else:
            src, val = 'custom', str(cfg)

        if src == 'contact_name':
            val = contact.get('name', '') or ''
        elif src == 'contact_phone':
            val = contact.get('phone', '') or ''
        elif src == 'contact_email':
            val = contact.get('email', '') or ''
        # else: use val as-is

        result = result.replace('{{' + var + '}}', val)
    return result


# ── Inbox unread count (per-request cache via Flask g) ────────────────────────
def get_unread_count() -> int:
    if not hasattr(g, '_unread_count'):
        from app.models import Inbox
        try:
            g._unread_count = Inbox.query.filter(
                Inbox.is_read == False,
                ~Inbox.from_phone.in_(['status@broadcast', 'status']),
                ~Inbox.from_phone.ilike('status@%'),
            ).count()
        except Exception:
            g._unread_count = 0
    return g._unread_count


# ── Pagination ────────────────────────────────────────────────────────────────
def paginate(total: int, per_page: int, page: int) -> dict:
    total_pages = max(1, math.ceil(total / per_page))
    current     = max(1, min(page, total_pages))
    return {
        'total':       total,
        'per_page':    per_page,
        'current':     current,
        'total_pages': total_pages,
        'offset':      (current - 1) * per_page,
        'has_prev':    current > 1,
        'has_next':    current < total_pages,
    }


# ── Formatting ────────────────────────────────────────────────────────────────
def format_bytes(b: int) -> str:
    b = b or 0
    if b >= 1_073_741_824: return f'{b/1_073_741_824:.1f} GB'
    if b >= 1_048_576:     return f'{b/1_048_576:.1f} MB'
    if b >= 1_024:         return f'{b/1_024:.1f} KB'
    return f'{b} B'


def format_date(dt) -> str:
    if not dt:
        return '—'
    if isinstance(dt, str):
        try:
            dt = datetime.fromisoformat(dt)
        except Exception:
            return dt
    return dt.strftime('%d %b %Y, %I:%M %p IST')
