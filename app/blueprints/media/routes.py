import os, uuid, mimetypes
from flask import render_template, request, jsonify, current_app, url_for, send_from_directory
from flask_login import login_required
from werkzeug.utils import secure_filename
from app.blueprints.media import media_bp
from app.models import MediaFile
from app.extensions import db
from app.utils import format_bytes

ALLOWED_EXTENSIONS = {'jpg','jpeg','png','gif','webp','mp4','mp3','ogg','aac','pdf','doc','docx'}

def _allowed(filename):
    return '.' in filename and filename.rsplit('.', 1)[1].lower() in ALLOWED_EXTENSIONS

def _media_type(ext):
    if ext in {'jpg','jpeg','png','gif','webp'}: return 'image'
    if ext in {'mp4'}: return 'video'
    if ext in {'mp3','ogg','aac'}: return 'audio'
    return 'document'


@media_bp.route('/media', methods=['GET'])
@login_required
def index():
    filter_type = request.args.get('type', '')
    query = MediaFile.query
    if filter_type:
        query = query.filter_by(media_type=filter_type)
    files = query.order_by(MediaFile.uploaded_at.desc()).all()
    return render_template('media/index.html',
        active_page = 'media',
        files       = files,
        filter_type = filter_type,
        format_bytes = format_bytes,
    )


@media_bp.route('/media/upload', methods=['POST'])
@login_required
def upload():
    f = request.files.get('file')
    if not f or not _allowed(f.filename):
        return jsonify({'success': False, 'error': 'Invalid file type.'})

    ext      = f.filename.rsplit('.', 1)[1].lower()
    filename = f'{uuid.uuid4().hex}.{ext}'
    dest     = os.path.join(current_app.config['UPLOAD_FOLDER'], filename)
    f.save(dest)
    size     = os.path.getsize(dest)
    mime     = mimetypes.guess_type(dest)[0] or 'application/octet-stream'
    file_url = url_for('media.serve', filename=filename, _external=True)

    mf = MediaFile(
        filename      = filename,
        original_name = secure_filename(f.filename),
        mime_type     = mime,
        file_size     = size,
        media_type    = _media_type(ext),
        url           = file_url,
    )
    db.session.add(mf)
    db.session.commit()
    return jsonify({'success': True, 'url': file_url, 'id': mf.id, 'name': mf.original_name})


@media_bp.route('/media/delete', methods=['POST'])
@login_required
def delete():
    mid = int(request.form.get('file_id') or request.form.get('id') or 0)
    mf  = MediaFile.query.get(mid)
    if mf:
        path = os.path.join(current_app.config['UPLOAD_FOLDER'], mf.filename)
        if os.path.exists(path):
            os.remove(path)
        db.session.delete(mf)
        db.session.commit()
    return jsonify({'success': True})


@media_bp.route('/uploads/<path:filename>')
@login_required
def serve(filename):
    return send_from_directory(current_app.config['UPLOAD_FOLDER'], filename)


@media_bp.route('/api/media-list')
@login_required
def api_list():
    files = MediaFile.query.order_by(MediaFile.uploaded_at.desc()).all()
    return jsonify([{
        'id': f.id, 'url': f.url, 'name': f.original_name,
        'type': f.media_type, 'size': f.file_size,
    } for f in files])
