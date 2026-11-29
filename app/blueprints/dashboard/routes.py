from flask import render_template
from flask_login import login_required
from app.blueprints.dashboard import dashboard_bp
from app.models import MessageLog, Campaign, Contact, Inbox, Template
from app.extensions import db


@dashboard_bp.route('/')
@login_required
def index():
    # Core stats
    total_sent    = MessageLog.query.count()
    total_success = MessageLog.query.filter(
        MessageLog.status.in_(['sent', 'delivered', 'read'])
    ).count()
    total_failed  = MessageLog.query.filter_by(status='failed').count()
    success_rate  = round(total_success / total_sent * 100, 1) if total_sent else 0

    # Extra stats
    total_contacts   = Contact.query.filter_by(status='active').count()
    active_campaigns = Campaign.query.filter(
        Campaign.status.in_(['running', 'queued', 'scheduled'])
    ).count()
    unread_inbox    = Inbox.query.filter_by(is_read=False).count()
    total_templates = Template.query.filter_by(status='active').count()

    # Recent data
    recent_logs      = MessageLog.query.order_by(MessageLog.sent_at.desc()).limit(10).all()
    recent_campaigns = Campaign.query.order_by(Campaign.created_at.desc()).limit(6).all()

    return render_template('dashboard.html',
        active_page      = 'dashboard',
        total_sent       = total_sent,
        total_success    = total_success,
        total_failed     = total_failed,
        success_rate     = success_rate,
        total_contacts   = total_contacts,
        active_campaigns = active_campaigns,
        unread_inbox     = unread_inbox,
        total_templates  = total_templates,
        recent_logs      = recent_logs,
        recent_campaigns = recent_campaigns,
    )
