'use strict';
/**
 * WhatsappBulk engine — runs hidden, started by the WhatsappBulk Windows app.
 * Talks JSON lines over stdin / stdout (logs go to stderr):
 *
 *   app → engine  {"id":7,"cmd":"send","jid":"919…@s.whatsapp.net","text":"Hi"}
 *   engine → app  {"id":7,"ok":true,"result":{"waId":"3EB0…"}}
 *   engine → app  {"event":"state","status":"qr","qr":"2@…"}            (no id = event)
 *
 * Commands: start {authDir, mediaDir} · pairPhone {phone} · logout · send {jid, text, media?{path,mime,filename}}
 *           check {phones[]} · groups · groupMembers {jid} · stop
 * Events:   state {status: connecting|qr|connected|logged_out, qr?, phone?, name?, error?}
 *           message {jid, waId, fromMe, name, ts, mtype, text, mediaPath?, mime?, filename?}
 *           ack {waId, status: delivered|read|played}
 */
const fs = require('fs');
const path = require('path');
const readline = require('readline');
const pino = require('pino');
const {
    default: makeWASocket, useMultiFileAuthState, DisconnectReason, fetchLatestBaileysVersion,
    downloadMediaMessage, normalizeMessageContent, getContentType, Browsers, jidNormalizedUser,
} = require('@whiskeysockets/baileys');

const VERSION = require('../package.json').version;
const quiet = pino({ level: 'silent' });
const log = (...a) => process.stderr.write(new Date().toISOString().slice(11, 19) + ' ' + a.map(x => x instanceof Error ? x.stack || x.message : typeof x === 'string' ? x : JSON.stringify(x)).join(' ') + '\n');
const out = obj => process.stdout.write(JSON.stringify(obj) + '\n');
const sleep = ms => new Promise(r => setTimeout(r, ms));

let cfg = null, sock = null, waVersion = null, stopped = false, retry = 0;
let state = { status: 'connecting' };
const sentIds = new Set();

function setState(s) { state = { ...s }; out({ event: 'state', ...state }); }

// ── WhatsApp socket ─────────────────────────────────────────────
async function connect() {
    if (stopped) return;
    setState({ status: 'connecting' });
    try {
        fs.mkdirSync(cfg.authDir, { recursive: true });
        const { state: auth, saveCreds } = await useMultiFileAuthState(cfg.authDir);
        if (!waVersion) { try { waVersion = (await fetchLatestBaileysVersion()).version; } catch (e) { waVersion = undefined; } }
        const s = makeWASocket({
            version: waVersion, auth, logger: quiet, printQRInTerminal: false,
            browser: Browsers.windows('WhatsappBulk'), markOnlineOnConnect: false, syncFullHistory: false, generateHighQualityLinkPreview: false,
        });
        sock = s;
        s.ev.on('creds.update', saveCreds);
        s.ev.on('connection.update', u => onConnection(s, u));
        s.ev.on('messages.upsert', m => onMessages(s, m).catch(e => log('message error', e)));
        s.ev.on('messages.update', ups => {
            for (const u of ups) {
                if (!u.key?.fromMe || u.update?.status == null) continue;
                const st = { 3: 'delivered', 4: 'read', 5: 'played' }[u.update.status];
                if (st) out({ event: 'ack', waId: u.key.id, status: st });
            }
        });
    } catch (e) {
        log('start failed', e);
        setState({ status: 'connecting', error: e.message });
        later(10);
    }
}
function later(sec) { if (!stopped) setTimeout(connect, sec * 1000); }

function onConnection(s, { connection, lastDisconnect, qr }) {
    if (s !== sock) return;
    if (qr) setState({ status: 'qr', qr });
    if (connection === 'open') {
        retry = 0;
        setState({ status: 'connected', phone: (s.user?.id || '').split(':')[0].split('@')[0], name: s.user?.name || s.user?.verifiedName || null });
        log('connected as +' + state.phone);
    }
    if (connection === 'close') {
        const code = lastDisconnect?.error?.output?.statusCode;
        if (code === DisconnectReason.loggedOut) {
            log('logged out on the phone');
            clearAuth();
            setState({ status: 'logged_out' });
            later(2);                                   // show a new QR so the user can link again
            return;
        }
        if (stopped) return;
        retry++;
        const wait = code === DisconnectReason.restartRequired ? 1 : Math.min(60, 3 * retry);
        log(`connection closed (${code || 'no code'}), reconnecting in ${wait}s`);
        setState({ status: 'connecting', error: lastDisconnect?.error?.message || null });
        later(wait);
    }
}
function clearAuth() { try { fs.rmSync(cfg.authDir, { recursive: true, force: true }); } catch (e) { /* ignore */ } }

// ── Incoming messages (and messages typed on the phone) ────────
const TYPES = { conversation: 'text', extendedTextMessage: 'text', imageMessage: 'image', documentMessage: 'document', videoMessage: 'video',
    audioMessage: 'audio', stickerMessage: 'sticker', locationMessage: 'location', liveLocationMessage: 'location', contactMessage: 'contact', contactsArrayMessage: 'contact' };
async function onMessages(s, { messages, type }) {
    for (const msg of messages) {
        const jid = msg.key?.remoteJid;
        if (!jid || jid === 'status@broadcast' || jid.endsWith('@newsletter') || jid.endsWith('@broadcast')) continue;
        const fromMe = !!msg.key.fromMe;
        if (fromMe && sentIds.has(msg.key.id)) continue;              // our own send echoing back
        if (type !== 'notify' && !fromMe) continue;                    // old history on connect
        const content = normalizeMessageContent(msg.message);
        if (!content) continue;
        const ctype = getContentType(content);
        if (!ctype || ['protocolMessage', 'reactionMessage', 'senderKeyDistributionMessage', 'pollUpdateMessage', 'editedMessage'].includes(ctype)) continue;
        const body = content[ctype] || {};
        const ev = { event: 'message', jid: jidNormalizedUser(jid), waId: msg.key.id, fromMe, name: fromMe ? '' : (msg.pushName || ''),
            sender: msg.key.participant ? jidNormalizedUser(msg.key.participant) : null, ts: Number(msg.messageTimestamp) || Math.floor(Date.now() / 1000),
            mtype: TYPES[ctype] || 'other', text: typeof body === 'string' ? body : (body.text || body.caption || '') };
        if (ctype === 'locationMessage' && body.degreesLatitude) ev.text = `📍 https://maps.google.com/?q=${body.degreesLatitude},${body.degreesLongitude}`;
        if (ctype === 'contactMessage') ev.text = body.displayName || 'Contact';
        if (['image', 'document', 'video', 'audio'].includes(ev.mtype)) {
            try {
                const buf = await downloadMediaMessage(msg, 'buffer', {}, { logger: quiet, reuploadRequest: s.updateMediaMessage });
                const mime = body.mimetype || 'application/octet-stream';
                const ext = (path.extname(body.fileName || '') || '.' + (mime.split('/')[1] || 'bin').split(';')[0].replace('jpeg', 'jpg')).slice(0, 8);
                const dir = path.join(cfg.mediaDir, new Date().toISOString().slice(0, 7));
                fs.mkdirSync(dir, { recursive: true });
                const file = path.join(dir, msg.key.id.replace(/[^\w-]/g, '') + ext);
                fs.writeFileSync(file, buf);
                Object.assign(ev, { mediaPath: file, mime, filename: body.fileName || path.basename(file) });
            } catch (e) { log('media download failed', e); ev.text = ev.text || '(file could not be downloaded)'; }
        }
        out(ev);
    }
}

// ── Commands ────────────────────────────────────────────────────
const need = () => { if (!sock || state.status !== 'connected') throw new Error('WhatsApp is not connected'); return sock; };
const userJid = p => String(p).replace(/\D/g, '') + '@s.whatsapp.net';

async function mediaContent(m, caption) {
    const buf = fs.readFileSync(m.path);
    const mime = m.mime || 'application/octet-stream';
    if (/^image\/(jpeg|png|webp)$/.test(mime)) return { image: buf, caption, mimetype: mime };
    if (/^video\/mp4$/.test(mime)) return { video: buf, caption, mimetype: mime };
    if (/^audio\//.test(mime)) return { audio: buf, mimetype: mime, ptt: /ogg|opus/.test(mime) };
    return { document: buf, mimetype: mime, fileName: m.filename || path.basename(m.path), caption };
}

const commands = {
    async start(a) {
        cfg = { authDir: a.authDir, mediaDir: a.mediaDir };
        fs.mkdirSync(cfg.mediaDir, { recursive: true });
        connect();
        return { version: VERSION };
    },
    /** Link with phone number instead of QR: returns the 8-character code to type in WhatsApp. */
    async pairPhone(a) {
        if (!sock) throw new Error('Not started');
        if (state.status === 'connected') throw new Error('Already connected');
        const phone = String(a.phone || '').replace(/\D/g, '');
        if (phone.length < 11) throw new Error('Type the number with country code, e.g. 919845012345');
        for (let i = 0; i < 20 && state.status !== 'qr'; i++) await sleep(500);   // socket must be ready
        const code = await sock.requestPairingCode(phone);
        return { code: code.length === 8 ? code.slice(0, 4) + '-' + code.slice(4) : code };
    },
    async logout() {
        try { await sock?.logout(); } catch (e) { /* already closed */ }
        clearAuth();
        setState({ status: 'logged_out' });
        later(1);
        return {};
    },
    async send(a) {
        const s = need();
        const jid = a.jid || userJid(a.phone);
        if (jid.endsWith('@s.whatsapp.net')) {
            const [found] = await s.onWhatsApp(jid);
            if (!found?.exists) throw new Error('This number is not on WhatsApp');
        }
        const res = await s.sendMessage(jid, a.media ? await mediaContent(a.media, a.text || undefined) : { text: a.text || '' });
        sentIds.add(res.key.id);
        if (sentIds.size > 5000) { const keep = [...sentIds].slice(-2000); sentIds.clear(); keep.forEach(k => sentIds.add(k)); }
        return { waId: res.key.id, jid };
    },
    /** Which numbers are on WhatsApp. */
    async check(a) {
        const s = need();
        const list = (a.phones || []).map(p => String(p).replace(/\D/g, '')).filter(p => p.length >= 11);
        const outList = [];
        for (let i = 0; i < list.length; i += 50) {
            const part = list.slice(i, i + 50);
            const res = await s.onWhatsApp(...part.map(userJid));
            const ok = new Set(res.filter(r => r.exists).map(r => r.jid.split('@')[0]));
            part.forEach(p => outList.push({ phone: p, exists: ok.has(p) }));
            await sleep(400);
        }
        return { results: outList };
    },
    async groups() {
        const s = need();
        const all = await s.groupFetchAllParticipating();
        return { groups: Object.values(all).map(g => ({ jid: g.id, subject: g.subject, size: (g.participants || []).length })).sort((x, y) => x.subject.localeCompare(y.subject)) };
    },
    async groupMembers(a) {
        const s = need();
        const meta = await s.groupMetadata(a.jid);
        const members = [], hidden = [];
        for (const p of meta.participants || []) {
            const num = (p.phoneNumber || p.id || '').split('@')[0].split(':')[0];
            (/@s\.whatsapp\.net$/.test(p.phoneNumber || p.id || '') && /^\d{8,15}$/.test(num)) ? members.push({ phone: num, admin: !!p.admin }) : hidden.push(p.id);
        }
        return { subject: meta.subject, members, hidden: hidden.length };
    },
    async stop() { stopped = true; try { sock?.end(undefined); } catch (e) { /* ignore */ } setTimeout(() => process.exit(0), 200); return {}; },
    async ping() { return { version: VERSION, status: state.status }; },
};

readline.createInterface({ input: process.stdin }).on('line', async line => {
    let msg;
    try { msg = JSON.parse(line); } catch (e) { return log('bad command line', line.slice(0, 100)); }
    const fn = commands[msg.cmd];
    if (!fn) return out({ id: msg.id, ok: false, error: 'Unknown command ' + msg.cmd });
    try { out({ id: msg.id, ok: true, result: await fn(msg) }); }
    catch (e) { out({ id: msg.id, ok: false, error: (e.message || String(e)).slice(0, 300) }); }
}).on('close', () => { stopped = true; try { sock?.end(undefined); } catch (e) { /* ignore */ } process.exit(0); });

process.on('unhandledRejection', e => log('unhandled', e));
process.on('uncaughtException', e => log('uncaught', e));
log('WhatsappBulk engine ' + VERSION + ' ready');
