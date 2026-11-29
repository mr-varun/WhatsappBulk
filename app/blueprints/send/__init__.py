from flask import Blueprint
send_bp = Blueprint('send', __name__)
from app.blueprints.send import routes  # noqa
