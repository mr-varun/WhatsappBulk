import json
from datetime import datetime
from flask import render_template, request, jsonify
from flask_login import login_required
from sqlalchemy import func
from app.blueprints.send import send_bp
from app.models import Template, Contact, Campaign, CampaignQueue
from app.extensions import db
from app.utils import resolve_message, normalise_phone, now_ist


@send_bp.route('/send')
@login_required
def index():
    templates = Template.query.filter_by(status='active').order_by(Template.name).all()
    contacts  = Contact.query.filter_by(status='active').order_by(Contact.name).all()

    group_stats = db.session.query(
        Contact.group_name,
        func.count(Contact.id).label('cnt')
    ).filter(
        Contact.group_name.isnot(None),
        Contact.status == 'active',
    ).group_by(Contact.group_name).order_by(Contact.group_name).all()
    groups = [r[0] for r in group_stats]

    preselect = int(request.args.get('template_id', 0))
    prefill   = request.args.get('prefill_phone', '')
    now_str   = now_ist().strftime('%Y-%m-%dT%H:%M')
    return render_template('send/index.html',
        active_page  = 'send',
        templates    = templates,
        groups       = groups,
        group_stats  = group_stats,
        contacts     = contacts,
        preselect    = preselect,
        prefill      = prefill,
        now          = now_str,
    )


@send_bp.route('/api/campaign/create', methods=['POST'])
@login_required
def campaign_create():
    template_id   = int(request.form.get('template_id', 0))
    campaign_name = request.form.get('campaign_name', '').strip()
    scheduled_str = request.form.get('scheduled_at', '').strip()

    try:
        contact_ids  = json.loads(request.form.get('contact_ids', '[]'))
        var_mappings = json.loads(request.form.get('var_mappings', '{}'))
    except (json.JSONDecodeError, ValueError):
        return jsonify({'success': False, 'error': 'Invalid JSON in request.'})

    media_url = request.form.get('media_url', '').strip() or None

    if not template_id or not contact_ids:
        return jsonify({'success': False, 'error': 'Template and contacts required.'})

    template = Template.query.filter_by(id=template_id, status='active').first()
    if not template:
        return jsonify({'success': False, 'error': 'Template not found.'})

    contacts = Contact.query.filter(
        Contact.id.in_([int(i) for i in contact_ids if str(i).isdigit()]),
        Contact.status == 'active',
    ).all()
    if not contacts:
        return jsonify({'success': False, 'error': 'No valid active contacts.'})

    scheduled_at = None
    status       = 'queued'
    if scheduled_str:
        try:
            scheduled_at = datetime.fromisoformat(scheduled_str)
            if scheduled_at > now_ist():
                status = 'scheduled'
            else:
                scheduled_at = None   # past date → send immediately
        except ValueError:
            pass

    campaign = Campaign(
        name           = campaign_name or f'Campaign {now_ist().strftime("%d %b %Y %H:%M")}',
        template_id    = template_id,
        status         = status,
        total_contacts = len(contacts),
        var_mappings   = var_mappings,
        media_url      = media_url,
        scheduled_at   = scheduled_at,
    )
    db.session.add(campaign)
    db.session.flush()   # get campaign.id before adding queue items

    for c in contacts:
        # Build contact dict including custom_data fields for variable resolution
        contact_dict = {
            'name':  c.name or '',
            'phone': c.phone,
            'email': c.email or '',
            'group': c.group_name or '',
        }
        if c.custom_data:
            contact_dict.update(c.custom_data)

        msg = resolve_message(template.content, contact_dict, var_mappings)
        db.session.add(CampaignQueue(
            campaign_id  = campaign.id,
            contact_id   = c.id,
            phone        = c.phone,
            contact_name = c.name,
            message_body = msg,
            media_url    = media_url or template.media_url,
        ))

    db.session.commit()
    return jsonify({
        'success':     True,
        'campaign_id': campaign.id,
        'status':      status,
        'total':       len(contacts),
    })


@send_bp.route('/api/campaign/<int:cid>/progress')
@login_required
def campaign_progress(cid):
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
