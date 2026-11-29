from flask import Blueprint
campaigns_bp = Blueprint('campaigns', __name__)
from app.blueprints.campaigns import routes  # noqa
