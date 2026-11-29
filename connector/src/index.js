'use strict';
/**
 * WhatsappBulk Connector — runs on a Windows PC, keeps one or more WhatsApp
 * connections (each belongs to one website user) and syncs them with the website.
 * Local control page: http://127.0.0.1:47800 (this PC only).
 */
const http = require('http');
const os = require('os');
const { exec } = require('child_process');
const config = require('./config');
const { log, FILE: LOG_FILE } = require('./log');
const { Session } = require('./session');
const page = require('./page');

const sessions = new Map();
const sleep = ms => new Promise(r => setTimeout(r, ms));

function run(saved) {
    const s = new Session(saved);
    sessions.set(s.id, s);
    s.start();
    (async () => {
        await sleep(1500);
        while (!s.stopped) {
            let wait = 5;
            try { wait = await s.sync(); } catch (e) { log(s.label(), 'sync error', e); wait = 10; }
            if (s.removed) { sessions.delete(s.id); break; }
            await sleep(Math.max(1, wait) * 1000);
        }
    })();
    return s;
}

async function pair(code) {
    const r = await fetch(config.siteUrl('/api/wa/pair'), {
        method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify({ code, device: os.hostname() }),
    });
    const j = await r.json().catch(() => ({}));
    if (!r.ok || !j.ok) throw new Error(j.error || ('The website answered ' + r.status));
    const old = sessions.get(j.session_id);
    if (old) { old.stop(); old.clearAuth(); sessions.delete(j.session_id); }      // re-linked: start fresh
    const saved = { id: j.session_id, token: j.token, owner: j.owner, ownerType: j.owner_type };
    config.addSession(saved);
    log(`[#${saved.id} ${saved.owner}] linked — waiting for the QR scan on the website`);
    run(saved);
    return saved;
}

// ── Local control page ───────────────────────────────────────────
function send(res, code, body, type = 'application/json') {
    res.writeHead(code, { 'Content-Type': type + '; charset=utf-8', 'Cache-Control': 'no-store', 'X-Frame-Options': 'DENY' });
    res.end(typeof body === 'string' ? body : JSON.stringify(body));
}
function readBody(req) {
    return new Promise(ok => { let d = ''; req.on('data', c => { d += c; if (d.length > 1e5) req.destroy(); }); req.on('end', () => { try { ok(JSON.parse(d || '{}')); } catch (e) { ok({}); } }); });
}

const server = http.createServer(async (req, res) => {
    const url = new URL(req.url, 'http://127.0.0.1');
    if (req.method === 'GET' && url.pathname === '/') return send(res, 200, page.html(), 'text/html');
    if (req.method === 'GET' && url.pathname === '/state') {
        return send(res, 200, { version: config.VERSION, site: config.get().site, device: os.hostname(), log: LOG_FILE, sessions: [...sessions.values()].map(s => s.view()) });
    }
    // Every change needs our own header: other websites cannot send it (blocks drive-by requests)
    if (req.method === 'POST' && req.headers['x-wb'] !== '1') return send(res, 403, { ok: false, error: 'Forbidden' });
    const b = req.method === 'POST' ? await readBody(req) : {};
    try {
        if (req.method === 'POST' && url.pathname === '/add') {
            const code = String(b.code || '').replace(/\D/g, '');
            if (code.length !== 6) return send(res, 422, { ok: false, error: 'Type the 6-digit code from the website.' });
            const s = await pair(code);
            return send(res, 200, { ok: true, owner: s.owner });
        }
        if (req.method === 'POST' && url.pathname === '/remove') {
            const s = sessions.get(+b.id);
            if (s) { await s.logout().catch(() => {}); s.stop(); sessions.delete(s.id); }
            config.removeSession(+b.id);
            return send(res, 200, { ok: true });
        }
        if (req.method === 'POST' && url.pathname === '/site') {
            const site = String(b.site || '').trim().replace(/\/+$/, '');
            if (!/^https?:\/\/[^\s/]+/i.test(site)) return send(res, 422, { ok: false, error: 'Type a web address like https://shivadigitalacademy.in' });
            config.set({ site });
            return send(res, 200, { ok: true });
        }
    } catch (e) { return send(res, 400, { ok: false, error: e.message }); }
    send(res, 404, { ok: false, error: 'Not found' });
});

function openPage() {
    const u = `http://127.0.0.1:${config.get().port}`;
    exec(process.platform === 'win32' ? `start "" "${u}"` : `xdg-open ${u}`);
}

server.on('error', e => {
    if (e.code === 'EADDRINUSE') { log('Connector is already running — opening its page.'); if (process.argv.includes('--open')) openPage(); process.exit(0); }
    log('Local page error', e); process.exit(1);
});
server.listen(config.get().port, '127.0.0.1', () => {
    log(`WhatsappBulk Connector ${config.VERSION} started — http://127.0.0.1:${config.get().port} — website ${config.get().site}`);
    for (const saved of config.get().sessions) run(saved);
    if (process.argv.includes('--open')) openPage();
});

process.on('unhandledRejection', e => log('Unhandled', e));
process.on('uncaughtException', e => log('Uncaught', e));
for (const sig of ['SIGINT', 'SIGTERM']) process.on(sig, () => { for (const s of sessions.values()) s.stop(); process.exit(0); });
