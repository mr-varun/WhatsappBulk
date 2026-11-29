from flask import Blueprint
autoreply_bp = Blueprint('autoreply', __name__)
from app.blueprints.autoreply import routes  # noqa
