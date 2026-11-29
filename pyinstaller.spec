# pyinstaller.spec
# Run: pyinstaller pyinstaller.spec
#
# Output: dist/WhatAppBot/WhatAppBot.exe
# The dist/WhatAppBot/ folder is self-contained — copy it anywhere.
# Place the whatsapp-service/ folder beside WhatAppBot.exe before distribution.

import os
import sys
from PyInstaller.utils.hooks import collect_data_files, collect_submodules

block_cipher = None

# ── Collect package data ──────────────────────────────────────────────────────
datas = []
datas += collect_data_files('flask')
datas += collect_data_files('jinja2')
datas += collect_data_files('werkzeug')
datas += collect_data_files('flask_wtf')
datas += collect_data_files('wtforms')
datas += collect_data_files('tzdata')          # timezone database (Asia/Kolkata etc.)

# Our own app templates + static
datas += [
    ('app/templates', 'app/templates'),
    ('app/static',    'app/static'),
]

# ── Hidden imports ────────────────────────────────────────────────────────────
hiddenimports = [
    'app',
    'app.extensions',
    'app.models',
    'app.utils',
    'app.campaign_worker',
    # Blueprints
    'app.blueprints.auth.routes',
    'app.blueprints.dashboard.routes',
    'app.blueprints.templates_bp.routes',
    'app.blueprints.contacts.routes',
    'app.blueprints.send.routes',
    'app.blueprints.campaigns.routes',
    'app.blueprints.inbox.routes',
    'app.blueprints.autoreply.routes',
    'app.blueprints.history.routes',
    'app.blueprints.reports.routes',
    'app.blueprints.media.routes',
    'app.blueprints.whatsapp.routes',
    'app.blueprints.settings_bp.routes',
    'app.blueprints.webhook.routes',
    # SQLAlchemy dialects
    'sqlalchemy.dialects.sqlite',
    # bcrypt
    'bcrypt',
    # waitress (optional WSGI server)
    'waitress',
    # email-validator used by wtforms
    'email_validator',
    # timezone data
    'tzdata',
    'zoneinfo',
]
hiddenimports += collect_submodules('flask_login')
hiddenimports += collect_submodules('flask_wtf')
hiddenimports += collect_submodules('flask_sqlalchemy')

# ── Analysis ──────────────────────────────────────────────────────────────────
a = Analysis(
    ['main.py'],
    pathex=[],
    binaries=[],
    datas=datas,
    hiddenimports=hiddenimports,
    hookspath=[],
    hooksconfig={},
    runtime_hooks=[],
    excludes=[
        'tkinter', 'unittest', 'test', 'xmlrpc',
        'distutils', 'lib2to3', 'pydoc',
    ],
    win_no_prefer_redirects=False,
    win_private_assemblies=False,
    cipher=block_cipher,
    noarchive=False,
)

pyz = PYZ(a.pure, a.zipped_data, cipher=block_cipher)

exe = EXE(
    pyz,
    a.scripts,
    [],
    exclude_binaries=True,
    name='WhatsappBulk',
    debug=False,
    bootloader_ignore_signals=False,
    strip=False,
    upx=True,
    console=False,     # set False to hide the console window in production
    disable_windowed_traceback=False,
    target_arch=None,
    codesign_identity=None,
    entitlements_file=None,
    icon=os.path.join('app', 'static', 'favicon.ico'),

)

coll = COLLECT(
    exe,
    a.binaries,
    a.zipfiles,
    a.datas,
    strip=False,
    upx=True,
    upx_exclude=[],
    name='WhatsappBulk',
)
