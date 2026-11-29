from flask import Blueprint
templates_bp = Blueprint('templates_bp', __name__)
from app.blueprints.templates_bp import routes  # noqa
