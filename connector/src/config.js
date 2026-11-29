'use strict';
/* Settings and saved connections — kept in data/ beside the app (never shared). */
const fs = require('fs');
const path = require('path');

const ROOT = path.resolve(__dirname, '..', '..');                    // WhatsappBulk folder
const DATA = process.env.WB_DATA_DIR || path.join(ROOT, 'data', 'connector');
const FILE = path.join(DATA, 'config.json');
fs.mkdirSync(DATA, { recursive: true });

const DEFAULTS = { site: 'https://shivadigitalacademy.in', port: 47800, sessions: [] };

function load() {
    try { return { ...DEFAULTS, ...JSON.parse(fs.readFileSync(FILE, 'utf8')) }; }
    catch (e) { return { ...DEFAULTS }; }
}
let cfg = load();

function save() {
    const tmp = FILE + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify(cfg, null, 2));
    fs.renameSync(tmp, FILE);
}

module.exports = {
    DATA,
    VERSION: require('../package.json').version,
    get: () => cfg,
    set(patch) { cfg = { ...cfg, ...patch }; save(); },
    addSession(s) { cfg.sessions = cfg.sessions.filter(x => x.id !== s.id).concat([s]); save(); },
    removeSession(id) { cfg.sessions = cfg.sessions.filter(x => x.id !== id); save(); },
    authDir: id => path.join(DATA, 'auth', String(id)),
    siteUrl: p => cfg.site.replace(/\/+$/, '') + p,
};
