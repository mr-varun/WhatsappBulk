from flask import render_template, request
from flask_login import login_required
from datetime import timedelta
from app.blueprints.reports import reports_bp
from app.models import MessageLog, Inbox, Campaign
from app.extensions import db
from app.utils import now_ist


@reports_bp.route('/reports')
@login_required
def index():
    days      = max(7, min(90, int(request.args.get('days', 30))))
    date_from = now_ist() - timedelta(days=days)

    # Daily volume
    daily_rows = db.session.execute(db.text(
        "SELECT date(sent_at) as day, COUNT(*) as total,"
        " SUM(CASE WHEN status IN ('sent','delivered','read') THEN 1 ELSE 0 END) as success,"
        " SUM(CASE WHEN status='failed' THEN 1 ELSE 0 END) as failed"
        " FROM message_logs WHERE date(sent_at) >= :d"
        " GROUP BY date(sent_at) ORDER BY day"
    ), {'d': date_from.date().isoformat()}).fetchall()

    # Status breakdown
    status_rows = db.session.execute(db.text(
        "SELECT status, COUNT(*) FROM message_logs WHERE date(sent_at) >= :d GROUP BY status"
    ), {'d': date_from.date().isoformat()}).fetchall()
    status_breakdown = {r[0]: r[1] for r in status_rows}

    # Hourly
    hourly_rows = db.session.execute(db.text(
        "SELECT strftime('%H', sent_at) as hr, COUNT(*) FROM message_logs"
        " WHERE date(sent_at) >= :d GROUP BY hr"
    ), {'d': date_from.date().isoformat()}).fetchall()
    hourly = {int(r[0]): r[1] for r in hourly_rows}

    # Top contacts
    top_contacts = db.session.execute(db.text(
        "SELECT recipient_phone, recipient_name, COUNT(*) as total,"
        " SUM(CASE WHEN status IN ('sent','delivered','read') THEN 1 ELSE 0 END) as success"
        " FROM message_logs WHERE date(sent_at) >= :d"
        " GROUP BY recipient_phone, recipient_name ORDER BY total DESC LIMIT 10"
    ), {'d': date_from.date().isoformat()}).fetchall()

    # Recent campaigns
    camp_rows = Campaign.query.filter(
        Campaign.created_at >= date_from
    ).order_by(Campaign.created_at.desc()).limit(10).all()

    # Totals
    totals = {
        'total':   sum(r[1] for r in daily_rows),
        'success': sum(r[2] or 0 for r in daily_rows),
        'failed':  sum(r[3] or 0 for r in daily_rows),
    }
    totals['rate'] = round(totals['success'] / totals['total'] * 100, 1) if totals['total'] else 0

    inbox_count = Inbox.query.filter(Inbox.received_at >= date_from).count()
    reply_count = MessageLog.query.filter(
        MessageLog.campaign_name == 'Reply',
        MessageLog.sent_at >= date_from,
    ).count()

    return render_template('reports/index.html',
        active_page      = 'reports',
        days             = days,
        daily_rows       = daily_rows,
        status_breakdown = status_breakdown,
        hourly           = hourly,
        top_contacts     = top_contacts,
        camp_rows        = camp_rows,
        totals           = totals,
        inbox_count      = inbox_count,
        reply_count      = reply_count,
    )
