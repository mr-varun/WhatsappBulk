import csv, io
from flask import render_template, request, Response
from flask_login import login_required
from app.blueprints.history import history_bp
from app.models import MessageLog, Template, Campaign
from app.extensions import db
from app.utils import paginate


@history_bp.route('/history')
@login_required
def index():
    search    = request.args.get('q', '').strip()
    status    = request.args.get('status', '').strip()
    campaign  = request.args.get('campaign', '').strip()
    date_from = request.args.get('date_from', '').strip()
    date_to   = request.args.get('date_to', '').strip()
    page      = max(1, int(request.args.get('page', 1)))
    per_page  = 25

    query = MessageLog.query
    if search:
        query = query.filter(db.or_(
            MessageLog.recipient_name.ilike(f'%{search}%'),
            MessageLog.recipient_phone.ilike(f'%{search}%'),
        ))
    if status:
        query = query.filter_by(status=status)
    if campaign:
        query = query.filter(MessageLog.campaign_id == int(campaign))
    if date_from:
        query = query.filter(db.func.date(MessageLog.sent_at) >= date_from)
    if date_to:
        query = query.filter(db.func.date(MessageLog.sent_at) <= date_to)

    total = query.count()
    pg    = paginate(total, per_page, page)
    logs  = query.order_by(MessageLog.sent_at.desc()).offset(pg['offset']).limit(per_page).all()

    # Stats
    stats = {r[0]: r[1] for r in db.session.query(MessageLog.status, db.func.count()).group_by(MessageLog.status).all()}

    # Campaign filter list
    campaigns = db.session.query(
        MessageLog.campaign_id, MessageLog.campaign_name, db.func.count()
    ).filter(MessageLog.campaign_id.isnot(None)).group_by(
        MessageLog.campaign_id, MessageLog.campaign_name
    ).order_by(db.func.max(MessageLog.sent_at).desc()).limit(30).all()

    return render_template('history/index.html',
        active_page = 'history',
        logs        = logs,
        stats       = stats,
        campaigns   = campaigns,
        total       = total,
        pg          = pg,
        search      = search,
        status      = status,
        campaign    = campaign,
        date_from   = date_from,
        date_to     = date_to,
    )


@history_bp.route('/history/export')
@login_required
def export():
    logs = MessageLog.query.order_by(MessageLog.sent_at.desc()).all()
    out  = io.StringIO()
    w    = csv.writer(out)
    w.writerow(['campaign', 'recipient_name', 'phone', 'message', 'status', 'message_id', 'error', 'sent_at'])
    for log in logs:
        w.writerow([
            log.campaign_name or '', log.recipient_name or '', log.recipient_phone,
            log.message_body or '', log.status, log.message_sid or '',
            log.error_message or '', log.sent_at,
        ])
    return Response(out.getvalue(), mimetype='text/csv',
        headers={'Content-Disposition': f'attachment; filename=history.csv'})
