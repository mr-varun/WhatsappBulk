from flask import render_template, request, jsonify
from flask_login import login_required
from app.blueprints.inbox import inbox_bp
from app.models import Inbox, MessageLog, Contact
from app.extensions import db
from app.utils import normalise_phone, send_wa_message, paginate, now_ist


@inbox_bp.route('/inbox')
@login_required
def index():
    search  = request.args.get('q', '').strip()
    filter_ = request.args.get('filter', '')
    page    = max(1, int(request.args.get('page', 1)))
    per_page = 30

    # Exclude WhatsApp Status broadcasts however they were stored
    # ('status@broadcast' = old format, 'status' = after JID-suffix stripping)
    query = Inbox.query.filter(
        ~Inbox.from_phone.in_(['status@broadcast', 'status']),
        ~Inbox.from_phone.ilike('status@%'),
    )
    if search:
        query = query.filter(db.or_(
            Inbox.from_phone.ilike(f'%{search}%'),
            Inbox.from_name.ilike(f'%{search}%'),
            Inbox.message_body.ilike(f'%{search}%'),
        ))
    if filter_ == 'unread':
        query = query.filter_by(is_read=False)
    elif filter_ == 'replied':
        query = query.filter(Inbox.replied_at.isnot(None))

    total    = query.count()
    pg       = paginate(total, per_page, page)
    messages = query.order_by(Inbox.received_at.desc()).offset(pg['offset']).limit(per_page).all()
    unread   = Inbox.query.filter(
        Inbox.is_read == False,
        ~Inbox.from_phone.in_(['status@broadcast', 'status']),
        ~Inbox.from_phone.ilike('status@%'),
    ).count()

    # Auto mark as read when no filters
    if messages and not search and not filter_:
        ids = [m.id for m in messages]
        Inbox.query.filter(Inbox.id.in_(ids)).update({'is_read': True}, synchronize_session=False)
        db.session.commit()

    # Build contact name map: phone → name (for messages with no stored name)
    phones = list({m.from_phone for m in messages if m.from_phone})
    contact_map = {}
    if phones:
        for c in Contact.query.filter(Contact.phone.in_(phones)).all():
            if c.name:
                contact_map[c.phone] = c.name

    return render_template('inbox/index.html',
        active_page = 'inbox',
        messages    = messages,
        contact_map = contact_map,
        unread      = unread,
        total       = total,
        pg          = pg,
        search      = search,
        filter_     = filter_,
    )


@inbox_bp.route('/api/inbox/action', methods=['POST'])
@login_required
def action():
    act = request.form.get('action')

    if act == 'reply':
        inbox_id = int(request.form.get('inbox_id', 0))
        text     = request.form.get('message', '').strip()
        msg      = Inbox.query.get_or_404(inbox_id)
        if not text:
            return jsonify({'success': False, 'error': 'Message required.'})

        result = send_wa_message(normalise_phone(msg.from_phone), text)
        if result.get('success'):
            msg.replied_at = now_ist()
            db.session.add(MessageLog(
                recipient_phone = normalise_phone(msg.from_phone),
                recipient_name  = msg.from_name,
                message_body    = text,
                status          = 'sent',
                campaign_id     = None,
                campaign_name   = 'Reply',
                message_sid     = result.get('sid'),
            ))
            db.session.commit()
            return jsonify({'success': True})
        return jsonify({'success': False, 'error': result.get('error', 'Send failed.')})

    if act == 'mark_all_read':
        Inbox.query.filter_by(is_read=False).update({'is_read': True}, synchronize_session=False)
        db.session.commit()
        return jsonify({'success': True})

    if act == 'delete':
        mid = int(request.form.get('id', 0))
        msg = Inbox.query.get(mid)
        if msg:
            db.session.delete(msg)
            db.session.commit()
        return jsonify({'success': True})

    return jsonify({'success': False, 'error': 'Unknown action.'})
