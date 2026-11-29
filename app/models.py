from datetime import datetime
from flask_login import UserMixin
from app.extensions import db
from app.utils import now_ist


class User(UserMixin, db.Model):
    __tablename__ = 'users'
    id         = db.Column(db.Integer, primary_key=True)
    username   = db.Column(db.String(50), unique=True, nullable=False)
    password   = db.Column(db.String(255), nullable=False)
    email      = db.Column(db.String(100))
    created_at = db.Column(db.DateTime, default=now_ist)


class Setting(db.Model):
    __tablename__ = 'settings'
    id            = db.Column(db.Integer, primary_key=True)
    setting_key   = db.Column(db.String(100), unique=True, nullable=False)
    setting_value = db.Column(db.Text)
    updated_at    = db.Column(db.DateTime, default=now_ist, onupdate=now_ist)


class Template(db.Model):
    __tablename__ = 'templates'
    id         = db.Column(db.Integer, primary_key=True)
    name       = db.Column(db.String(100), nullable=False)
    content    = db.Column(db.Text, nullable=False)
    variables  = db.Column(db.JSON)
    media_url  = db.Column(db.String(500))
    category   = db.Column(db.String(50), default='general')
    status     = db.Column(db.String(20), default='active')
    created_at = db.Column(db.DateTime, default=now_ist)
    updated_at = db.Column(db.DateTime, default=now_ist, onupdate=now_ist)


class Contact(db.Model):
    __tablename__ = 'contacts'
    id          = db.Column(db.Integer, primary_key=True)
    name        = db.Column(db.String(100))
    phone       = db.Column(db.String(25), nullable=False, unique=True)
    email       = db.Column(db.String(100))
    group_name  = db.Column(db.String(50), default='General')
    custom_data = db.Column(db.JSON)
    status      = db.Column(db.String(20), default='active')
    created_at  = db.Column(db.DateTime, default=now_ist)
    updated_at  = db.Column(db.DateTime, default=now_ist, onupdate=now_ist)


class Campaign(db.Model):
    __tablename__ = 'campaigns'
    id              = db.Column(db.Integer, primary_key=True)
    name            = db.Column(db.String(255), nullable=False)
    template_id     = db.Column(db.Integer, db.ForeignKey('templates.id'))
    status          = db.Column(db.String(30), default='queued')
    total_contacts  = db.Column(db.Integer, default=0)
    sent_count      = db.Column(db.Integer, default=0)
    delivered_count = db.Column(db.Integer, default=0)
    failed_count    = db.Column(db.Integer, default=0)
    var_mappings    = db.Column(db.JSON)
    media_url       = db.Column(db.String(500))
    scheduled_at    = db.Column(db.DateTime)
    started_at      = db.Column(db.DateTime)
    completed_at    = db.Column(db.DateTime)
    created_at      = db.Column(db.DateTime, default=now_ist)
    updated_at      = db.Column(db.DateTime, default=now_ist, onupdate=now_ist)
    template        = db.relationship('Template', backref='campaigns')
    queue_items     = db.relationship('CampaignQueue', backref='campaign',
                                      cascade='all, delete-orphan')


class CampaignQueue(db.Model):
    __tablename__ = 'campaign_queue'
    id            = db.Column(db.Integer, primary_key=True)
    campaign_id   = db.Column(db.Integer, db.ForeignKey('campaigns.id'), nullable=False)
    contact_id    = db.Column(db.Integer)
    phone         = db.Column(db.String(30), nullable=False)
    contact_name  = db.Column(db.String(255))
    message_body  = db.Column(db.Text, nullable=False)
    media_url     = db.Column(db.String(500))
    status        = db.Column(db.String(20), default='pending')
    message_sid   = db.Column(db.String(100))
    error_message = db.Column(db.Text)
    sent_at       = db.Column(db.DateTime)
    created_at    = db.Column(db.DateTime, default=now_ist)


class MessageLog(db.Model):
    __tablename__ = 'message_logs'
    id              = db.Column(db.Integer, primary_key=True)
    campaign_id     = db.Column(db.Integer)
    campaign_name   = db.Column(db.String(100))
    template_id     = db.Column(db.Integer)
    recipient_name  = db.Column(db.String(100))
    recipient_phone = db.Column(db.String(25), nullable=False)
    message_body    = db.Column(db.Text)
    media_url       = db.Column(db.String(500))
    status          = db.Column(db.String(20), default='pending')
    message_sid     = db.Column(db.String(100))
    error_message   = db.Column(db.Text)
    sent_at         = db.Column(db.DateTime, default=now_ist)


class MediaFile(db.Model):
    __tablename__ = 'media_files'
    id            = db.Column(db.Integer, primary_key=True)
    filename      = db.Column(db.String(255), nullable=False)
    original_name = db.Column(db.String(255))
    mime_type     = db.Column(db.String(100))
    file_size     = db.Column(db.Integer, default=0)
    media_type    = db.Column(db.String(20), default='image')
    url           = db.Column(db.String(500), nullable=False)
    uploaded_at   = db.Column(db.DateTime, default=now_ist)


class Inbox(db.Model):
    __tablename__ = 'inbox'
    id           = db.Column(db.Integer, primary_key=True)
    from_phone   = db.Column(db.String(30), nullable=False)
    from_name    = db.Column(db.String(255))
    message_body = db.Column(db.Text, nullable=False)
    media_url    = db.Column(db.String(500))
    is_read      = db.Column(db.Boolean, default=False)
    replied_at   = db.Column(db.DateTime)
    received_at  = db.Column(db.DateTime, default=now_ist)


class AutoreplyRule(db.Model):
    __tablename__ = 'autoreply_rules'
    id            = db.Column(db.Integer, primary_key=True)
    keyword       = db.Column(db.String(255), nullable=False)
    match_type    = db.Column(db.String(20), default='contains')
    response_text = db.Column(db.Text, nullable=False)
    media_url     = db.Column(db.String(500))
    is_active     = db.Column(db.Boolean, default=True)
    trigger_count = db.Column(db.Integer, default=0)
    created_at    = db.Column(db.DateTime, default=now_ist)
