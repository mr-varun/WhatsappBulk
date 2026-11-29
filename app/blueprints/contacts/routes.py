import csv, io, requests as rq
from flask import render_template, request, redirect, url_for, flash, jsonify, Response
from flask_login import login_required
from sqlalchemy import func
from app.blueprints.contacts import contacts_bp
from app.models import Contact
from app.extensions import db
from app.utils import normalise_phone, paginate, call_wa_service, get_setting


@contacts_bp.route('/contacts', methods=['GET', 'POST'])
@login_required
def index():
    if request.method == 'POST':
        action = request.form.get('action')

        if action == 'save':
            name       = request.form.get('name', '').strip()
            phone      = normalise_phone(request.form.get('phone', ''))
            email      = request.form.get('email', '').strip()
            group_name = request.form.get('group_name', 'General').strip()
            custom_data = {
                'custom1': request.form.get('custom1', '').strip(),
                'custom2': request.form.get('custom2', '').strip(),
                'custom3': request.form.get('custom3', '').strip(),
            }
            opted_out = bool(request.form.get('opted_out'))
            cid = int(request.form.get('contact_id', 0))
            if not phone:
                flash('Phone number is required.', 'danger')
            else:
                if cid:
                    c = Contact.query.get(cid)
                    if c:
                        c.name        = name or None
                        c.phone       = phone
                        c.email       = email or None
                        c.group_name  = group_name
                        c.custom_data = custom_data
                        c.status      = 'optout' if opted_out else 'active'
                        db.session.commit()
                        flash('Contact updated.', 'success')
                    else:
                        flash('Contact not found.', 'danger')
                else:
                    existing = Contact.query.filter_by(phone=phone).first()
                    if existing:
                        flash(f'Phone {phone} already exists.', 'warning')
                    else:
                        db.session.add(Contact(
                            name=name or None, phone=phone, email=email or None,
                            group_name=group_name, custom_data=custom_data,
                            status='optout' if opted_out else 'active',
                        ))
                        db.session.commit()
                        flash('Contact added.', 'success')
            return redirect(url_for('contacts.index'))

        if action == 'delete':
            cid = int(request.form.get('contact_id', 0))
            c = Contact.query.get(cid)
            if c:
                db.session.delete(c)
                db.session.commit()
            if request.headers.get('X-Requested-With') == 'XMLHttpRequest':
                return jsonify({'success': True})
            return redirect(url_for('contacts.index'))

        if action == 'bulk_delete':
            ids = request.form.getlist('ids[]')
            Contact.query.filter(Contact.id.in_([int(i) for i in ids if i.isdigit()])).delete(synchronize_session=False)
            db.session.commit()
            return jsonify({'success': True, 'deleted': len(ids)})

        if action == 'bulk_optout':
            ids = request.form.getlist('ids[]')
            Contact.query.filter(Contact.id.in_([int(i) for i in ids if i.isdigit()])).update(
                {'status': 'optout'}, synchronize_session=False)
            db.session.commit()
            return jsonify({'success': True})

        if action == 'import':
            return _import_csv()

    # Filters
    search   = request.args.get('q', '').strip()
    group    = request.args.get('group', '').strip()
    opt      = request.args.get('opt', '').strip()   # 'active' | 'optout' | ''
    page     = max(1, int(request.args.get('page', 1)))
    per_page = 25

    query = Contact.query
    if search:
        query = query.filter(
            db.or_(
                Contact.name.ilike(f'%{search}%'),
                Contact.phone.ilike(f'%{search}%'),
                Contact.email.ilike(f'%{search}%'),
            )
        )
    if group:
        query = query.filter_by(group_name=group)
    if opt == 'active':
        query = query.filter_by(status='active')
    elif opt == 'optout':
        query = query.filter_by(status='optout')

    total    = query.count()
    pg       = paginate(total, per_page, page)
    contacts = query.order_by(Contact.name).offset(pg['offset']).limit(per_page).all()

    group_stats = db.session.query(
        Contact.group_name,
        func.count(Contact.id).label('cnt')
    ).filter(Contact.group_name.isnot(None)).group_by(
        Contact.group_name).order_by(Contact.group_name).all()
    groups = [r[0] for r in group_stats]

    return render_template('contacts/index.html',
        active_page  = 'contacts',
        contacts     = contacts,
        groups       = groups,
        group_stats  = group_stats,
        total        = total,
        pg           = pg,
        search       = search,
        group        = group,
        opt          = opt,
    )


@contacts_bp.route('/contacts/export')
@login_required
def export():
    contacts = Contact.query.order_by(Contact.name).all()
    output   = io.StringIO()
    writer   = csv.writer(output)
    writer.writerow(['name', 'phone', 'email', 'group_name', 'custom1', 'custom2', 'custom3', 'status'])
    for c in contacts:
        cd = c.custom_data or {}
        writer.writerow([c.name or '', c.phone, c.email or '', c.group_name or '',
                         cd.get('custom1', ''), cd.get('custom2', ''), cd.get('custom3', ''), c.status])
    return Response(output.getvalue(), mimetype='text/csv',
        headers={'Content-Disposition': 'attachment; filename=contacts.csv'})


def _import_csv():
    f = request.files.get('csv_file')
    if not f:
        flash('No file selected.', 'danger')
        return redirect(url_for('contacts.index'))
    skip_dupes = bool(request.form.get('skip_duplicates'))
    stream  = io.StringIO(f.stream.read().decode('utf-8-sig'))
    reader  = csv.DictReader(stream)
    added   = skipped = 0
    for row in reader:
        phone = normalise_phone(row.get('phone', row.get('Phone', '')))
        if not phone:
            skipped += 1
            continue
        if skip_dupes and Contact.query.filter_by(phone=phone).first():
            skipped += 1
            continue
        cd = {
            'custom1': (row.get('custom1') or '').strip(),
            'custom2': (row.get('custom2') or '').strip(),
            'custom3': (row.get('custom3') or '').strip(),
        }
        db.session.add(Contact(
            name        = (row.get('name') or row.get('Name') or '').strip() or None,
            phone       = phone,
            email       = (row.get('email') or row.get('Email') or '').strip() or None,
            group_name  = (row.get('group_name') or row.get('group') or 'General').strip(),
            custom_data = cd,
        ))
        added += 1
    db.session.commit()
    flash(f'Imported {added} contacts, skipped {skipped}.', 'success')
    return redirect(url_for('contacts.index'))


# ── WhatsApp group import ─────────────────────────────────────────────────────

@contacts_bp.route('/api/wa-groups')
@login_required
def api_wa_groups():
    return jsonify(call_wa_service('GET', '/groups'))


@contacts_bp.route('/api/wa-group-participants')
@login_required
def api_wa_group_participants():
    group_id = request.args.get('id', '').strip()
    if not group_id:
        return jsonify({'success': False, 'error': 'id required'})
    base = get_setting('wa_service_url', 'http://127.0.0.1:3000').rstrip('/')
    try:
        r = rq.get(f'{base}/group-participants', params={'id': group_id}, timeout=60)
        r.raise_for_status()
        return jsonify(r.json())
    except Exception as e:
        return jsonify({'success': False, 'error': str(e)})


@contacts_bp.route('/contacts/import-wa-group', methods=['POST'])
@login_required
def import_wa_group():
    group_id     = request.form.get('group_id', '').strip()
    assign_group = request.form.get('assign_group', 'General').strip() or 'General'
    skip_dupes   = request.form.get('skip_duplicates', '1') == '1'

    if not group_id:
        flash('No group selected.', 'danger')
        return redirect(url_for('contacts.index'))

    base = get_setting('wa_service_url', 'http://127.0.0.1:3000').rstrip('/')
    try:
        r = rq.get(f'{base}/group-participants', params={'id': group_id}, timeout=60)
        r.raise_for_status()
        result = r.json()
    except Exception as e:
        flash(f'Failed to fetch group: {e}', 'danger')
        return redirect(url_for('contacts.index'))

    if not result.get('success'):
        flash(f'Error: {result.get("error", "Unknown")}', 'danger')
        return redirect(url_for('contacts.index'))

    participants = result.get('participants', [])
    added = skipped = 0
    for p in participants:
        phone = normalise_phone(p.get('phone', ''))
        if not phone:
            skipped += 1
            continue
        if skip_dupes and Contact.query.filter_by(phone=phone).first():
            skipped += 1
            continue
        db.session.add(Contact(
            name       = p.get('name') or None,
            phone      = phone,
            group_name = assign_group,
        ))
        added += 1
    db.session.commit()
    flash(
        f'Imported {added} contacts from "{result.get("groupName","")}", skipped {skipped}.',
        'success'
    )
    return redirect(url_for('contacts.index'))
