import re
from flask import request, jsonify
from app.blueprints.webhook import webhook_bp
from app.extensions import db, csrf
from app.models import Inbox, MessageLog, AutoreplyRule, Contact
from app.utils import normalise_phone, send_wa_message


@webhook_bp.route('/wa-callback', methods=['POST'])
@csrf.exempt
def wa_callback():
    # Localhost-only security
    if request.remote_addr not in ('127.0.0.1', '::1', '::ffff:127.0.0.1'):
        return jsonify({'error': 'Forbidden'}), 403

    data  = request.get_json(force=True, silent=True) or {}
    event = data.get('event', '')   # Node.js sends: "incoming" | "delivery"

    if event == 'incoming':
        raw_from = str(data.get('from', '') or '')

        # Skip WhatsApp Status / Story broadcasts — not real messages
        # raw_from may arrive as 'status@broadcast' or just 'status' depending on
        # how the Node.js service strips the JID suffix.
        if raw_from in ('status@broadcast', 'status') or raw_from.lower().startswith('status@'):
            return jsonify({'success': True})

        from_phone = normalise_phone(raw_from)
        body       = data.get('body', '')

        if from_phone:
            # Look up contact name from DB
            contact   = Contact.query.filter_by(phone=from_phone).first()
            from_name = contact.name if contact else (data.get('from_name') or '')

            inbox = Inbox(
                from_phone   = from_phone,
                from_name    = from_name,
                message_body = body,
                media_url    = data.get('mediaUrl') or None,
            )
            db.session.add(inbox)
            db.session.commit()
            # Trigger autoreply in same request (avoids extra event round-trip)
            _handle_autoreply(from_phone, body)

    elif event == 'delivery':
        message_id = data.get('message_id', '')
        status     = data.get('status', '')
        if message_id and status in ('sent', 'delivered', 'read', 'failed'):
            MessageLog.query.filter_by(message_sid=message_id).update(
                {'status': status}, synchronize_session=False)
            db.session.commit()

    return jsonify({'success': True})


def _handle_autoreply(phone: str, body: str):
    if not body:
        return
    rules = AutoreplyRule.query.filter_by(is_active=True).order_by(AutoreplyRule.id).all()
    for rule in rules:
        kw      = rule.keyword or ''
        mt      = rule.match_type
        matched = False

        if mt == 'exact':
            matched = body.strip().lower() == kw.lower()
        elif mt == 'contains':
            matched = kw.lower() in body.lower()
        elif mt == 'starts_with':
            matched = body.lower().startswith(kw.lower())
        elif mt == 'regex':
            try:
                matched = bool(re.search(kw, body, re.IGNORECASE))
            except re.error:
                matched = False

        if matched:
            result = send_wa_message(phone, rule.response_text, rule.media_url)
            rule.trigger_count = (rule.trigger_count or 0) + 1
            db.session.add(MessageLog(
                recipient_phone = phone,
                message_body    = rule.response_text,
                status          = 'sent' if result.get('success') else 'failed',
                campaign_name   = 'AutoReply',
                message_sid     = result.get('messageId'),
                error_message   = result.get('error'),
            ))
            db.session.commit()
            break
