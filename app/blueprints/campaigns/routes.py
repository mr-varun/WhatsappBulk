from flask import render_template, request, jsonify, redirect, url_for
from flask_login import login_required
from app.blueprints.campaigns import campaigns_bp
from app.models import Campaign, CampaignQueue
from app.extensions import db


@campaigns_bp.route('/campaigns')
@login_required
def index():
    status_filter = request.args.get('status', '')
    query = Campaign.query
    if status_filter:
        query = query.filter_by(status=status_filter)
    campaigns = query.order_by(Campaign.created_at.desc()).all()
    return render_template('campaigns/index.html',
        active_page   = 'campaigns',
        campaigns     = campaigns,
        status_filter = status_filter,
    )


@campaigns_bp.route('/api/campaigns/<int:cid>/action', methods=['POST'])
@login_required
def action(cid):
    json_body = request.get_json(silent=True) or {}
    act       = request.form.get('action') or json_body.get('action', '')
    campaign  = Campaign.query.get_or_404(cid)

    if act == 'pause' and campaign.status == 'running':
        campaign.status = 'paused'
    elif act == 'resume' and campaign.status in ('paused', 'cancelled'):
        campaign.status = 'queued'
    elif act == 'cancel':
        campaign.status = 'cancelled'
        CampaignQueue.query.filter_by(
            campaign_id=cid, status='pending'
        ).update({'status': 'cancelled'}, synchronize_session=False)
    elif act == 'delete':
        # cascade delete removes queue items via relationship
        db.session.delete(campaign)
        db.session.commit()
        return jsonify({'success': True})
    elif act == 'retry':
        # Re-queue failed items for retry
        CampaignQueue.query.filter_by(
            campaign_id=cid, status='failed'
        ).update({'status': 'pending', 'error_message': None}, synchronize_session=False)
        failed = CampaignQueue.query.filter_by(campaign_id=cid, status='pending').count()
        if failed:
            campaign.status        = 'queued'
            campaign.failed_count  = 0
            campaign.total_contacts = CampaignQueue.query.filter_by(campaign_id=cid).count()
    else:
        return jsonify({'success': False, 'error': f'Invalid action: {act}'}), 400

    db.session.commit()
    return jsonify({'success': True, 'status': campaign.status})


@campaigns_bp.route('/api/campaigns/<int:cid>/progress')
@login_required
def progress(cid):
    campaign = Campaign.query.get_or_404(cid)
    pending  = CampaignQueue.query.filter_by(campaign_id=cid, status='pending').count()
    return jsonify({
        'success':   True,
        'status':    campaign.status,
        'total':     campaign.total_contacts,
        'sent':      campaign.sent_count,
        'failed':    campaign.failed_count,
        'remaining': pending,
        'done':      campaign.status in ('completed', 'cancelled', 'failed'),
    })
