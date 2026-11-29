import os, uuid, mimetypes
from flask import render_template, request, redirect, url_for, flash, jsonify, current_app
from flask_login import login_required
from werkzeug.utils import secure_filename
from app.blueprints.templates_bp import templates_bp
from app.models import Template, MediaFile
from app.extensions import db
from app.utils import extract_variables

ALLOWED = {'jpg', 'jpeg', 'png', 'gif', 'webp', 'mp4', 'mp3', 'ogg', 'pdf', 'doc', 'docx'}

def _media_type(ext):
    if ext in {'jpg','jpeg','png','gif','webp'}: return 'image'
    if ext in {'mp4'}:                           return 'video'
    if ext in {'mp3','ogg'}:                     return 'audio'
    return 'document'

def _save_uploaded_file(file_obj) -> str | None:
    """Save uploaded file to uploads dir, register in MediaFile, return public URL."""
    if not file_obj or not file_obj.filename:
        return None
    ext = file_obj.filename.rsplit('.', 1)[-1].lower() if '.' in file_obj.filename else ''
    if ext not in ALLOWED:
        return None

    filename = f'{uuid.uuid4().hex}.{ext}'
    dest     = os.path.join(current_app.config['UPLOAD_FOLDER'], filename)
    file_obj.save(dest)
    size     = os.path.getsize(dest)
    mime     = mimetypes.guess_type(dest)[0] or 'application/octet-stream'
    from flask import url_for as _url_for
    file_url = _url_for('media.serve', filename=filename, _external=True)

    db.session.add(MediaFile(
        filename      = filename,
        original_name = secure_filename(file_obj.filename),
        mime_type     = mime,
        file_size     = size,
        media_type    = _media_type(ext),
        url           = file_url,
    ))
    return file_url


@templates_bp.route('/templates', methods=['GET', 'POST'])
@login_required
def index():
    if request.method == 'POST':
        action = request.form.get('action')

        if action == 'save':
            name     = request.form.get('name', '').strip()
            content  = request.form.get('content', '').strip()
            category = request.form.get('category', 'general').strip()
            tid      = int(request.form.get('template_id', 0))

            # Media: uploaded file takes priority over typed URL
            uploaded_url = _save_uploaded_file(request.files.get('media_file'))
            media_url    = uploaded_url or request.form.get('media_url', '').strip() or None

            if not name or not content:
                flash('Name and message body are required.', 'danger')
                return redirect(url_for('templates_bp.index'))

            variables = extract_variables(content)
            if tid:
                t = Template.query.get(tid)
                if t:
                    t.name, t.content, t.variables = name, content, variables
                    t.category  = category
                    # Only update media_url if something new was provided
                    if media_url is not None:
                        t.media_url = media_url
                    elif request.form.get('clear_media'):
                        t.media_url = None
                    db.session.commit()
                    flash('Template updated.', 'success')
                else:
                    flash('Template not found.', 'danger')
            else:
                db.session.add(Template(
                    name=name, content=content, variables=variables,
                    category=category, media_url=media_url,
                ))
                db.session.commit()
                flash('Template created.', 'success')
            return redirect(url_for('templates_bp.index'))

        if action == 'delete':
            tid = int(request.form.get('template_id', 0))
            t = Template.query.get(tid)
            if t:
                db.session.delete(t)
                db.session.commit()
            if request.headers.get('X-Requested-With') == 'XMLHttpRequest':
                return jsonify({'success': True})
            return redirect(url_for('templates_bp.index'))

        if action == 'toggle':
            tid = int(request.form.get('template_id', 0))
            t   = Template.query.get(tid)
            if t:
                t.status = 'inactive' if t.status == 'active' else 'active'
                db.session.commit()
            if request.headers.get('X-Requested-With') == 'XMLHttpRequest':
                return jsonify({'success': True, 'status': t.status if t else ''})
            return redirect(url_for('templates_bp.index'))

    templates = Template.query.order_by(Template.name).all()
    return render_template('templates/index.html',
        active_page='templates',
        templates=templates,
    )


@templates_bp.route('/api/templates')
@login_required
def api_list():
    templates = Template.query.filter_by(status='active').order_by(Template.name).all()
    return jsonify([{
        'id':        t.id,
        'name':      t.name,
        'content':   t.content,
        'variables': t.variables or [],
        'media_url': t.media_url or '',
        'category':  t.category,
    } for t in templates])
