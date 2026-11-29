"""
Background thread that processes campaign queues.
"""
import threading
import time

_lock   = threading.Lock()
_thread = None


def start(app):
    global _thread
    if _thread and _thread.is_alive():
        return
    _thread = threading.Thread(target=_worker, args=(app,), daemon=True)
    _thread.start()


def _worker(app):
    with app.app_context():
        while True:
            try:
                _process_one_batch()
            except Exception as e:
                app.logger.error(f'Campaign worker error: {e}')
            time.sleep(1)


def _process_one_batch():
    from app.extensions import db
    from app.models import Campaign, CampaignQueue, MessageLog
    from app.utils import send_wa_message, get_setting, now_ist

    with _lock:
        now = now_ist()

        # Promote due scheduled campaigns → queued
        due = Campaign.query.filter(
            Campaign.status == 'scheduled',
            Campaign.scheduled_at <= now,
        ).all()
        for c in due:
            c.status = 'queued'
        if due:
            db.session.commit()

        # Pick oldest queued or running campaign
        campaign = Campaign.query.filter(
            Campaign.status.in_(['queued', 'running'])
        ).order_by(Campaign.created_at).first()

        if not campaign:
            return

        # Mark as running on first pick-up
        if campaign.status == 'queued':
            campaign.status     = 'running'
            campaign.started_at = now_ist()
            db.session.commit()

        # Get next batch of pending items
        batch = CampaignQueue.query.filter_by(
            campaign_id=campaign.id, status='pending'
        ).limit(5).all()

        if not batch:
            # No pending items → mark complete
            campaign.status       = 'completed'
            campaign.completed_at = now_ist()
            campaign.sent_count   = CampaignQueue.query.filter_by(
                campaign_id=campaign.id, status='sent').count()
            campaign.failed_count = CampaignQueue.query.filter_by(
                campaign_id=campaign.id, status='failed').count()
            db.session.commit()
            return

        delay_ms = max(500, int(get_setting('send_delay_ms', '1000')))

        for item in batch:
            result = send_wa_message(item.phone, item.message_body, item.media_url)

            if result.get('success'):
                item.status      = 'sent'
                item.message_sid = result.get('messageId')   # matches Node.js response
                item.sent_at     = now_ist()
                log_status       = 'sent'
                log_error        = None
            else:
                item.status        = 'failed'
                item.error_message = result.get('error', 'Unknown error')
                log_status         = 'failed'
                log_error          = item.error_message

            db.session.add(MessageLog(
                campaign_id     = campaign.id,
                campaign_name   = campaign.name,
                template_id     = campaign.template_id,
                recipient_name  = item.contact_name,
                recipient_phone = item.phone,
                message_body    = item.message_body,
                media_url       = item.media_url,
                status          = log_status,
                message_sid     = item.message_sid,
                error_message   = log_error,
            ))
            db.session.commit()

            # Update live counters on campaign
            campaign.sent_count   = CampaignQueue.query.filter_by(
                campaign_id=campaign.id, status='sent').count()
            campaign.failed_count = CampaignQueue.query.filter_by(
                campaign_id=campaign.id, status='failed').count()
            db.session.commit()

            time.sleep(delay_ms / 1000)
