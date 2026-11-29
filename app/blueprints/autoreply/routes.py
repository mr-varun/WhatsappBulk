from flask import render_template, request, redirect, url_for, flash, jsonify
from flask_login import login_required
from app.blueprints.autoreply import autoreply_bp
from app.models import AutoreplyRule
from app.extensions import db


@autoreply_bp.route('/autoreply', methods=['GET', 'POST'])
@login_required
def index():
    if request.method == 'POST':
        action = request.form.get('action')

        if action == 'save':
            keyword   = request.form.get('keyword', '').strip()
            match_type = request.form.get('match_type', 'contains')
            response  = request.form.get('response_text', '').strip()
            media_url = request.form.get('media_url', '').strip()
            rid       = int(request.form.get('rule_id', 0))

            if not keyword or not response:
                flash('Keyword and response are required.', 'danger')
            else:
                if rid:
                    r = AutoreplyRule.query.get(rid)
                    if r:
                        r.keyword, r.match_type = keyword, match_type
                        r.response_text, r.media_url = response, media_url or None
                else:
                    db.session.add(AutoreplyRule(
                        keyword=keyword, match_type=match_type,
                        response_text=response, media_url=media_url or None,
                    ))
                db.session.commit()
                flash('Rule saved.', 'success')
            return redirect(url_for('autoreply.index'))

        if action == 'toggle':
            rid = int(request.form.get('id', 0))
            r = AutoreplyRule.query.get(rid)
            if r:
                r.is_active = not r.is_active
                db.session.commit()
            if request.headers.get('X-Requested-With') == 'XMLHttpRequest':
                return jsonify({'success': True})
            return redirect(url_for('autoreply.index'))

        if action == 'delete':
            rid = int(request.form.get('id', 0))
            r = AutoreplyRule.query.get(rid)
            if r:
                db.session.delete(r)
                db.session.commit()
            if request.headers.get('X-Requested-With') == 'XMLHttpRequest':
                return jsonify({'success': True})
            return redirect(url_for('autoreply.index'))

    rules = AutoreplyRule.query.order_by(AutoreplyRule.is_active.desc(), AutoreplyRule.id).all()
    return render_template('autoreply/index.html', active_page='autoreply', rules=rules)
