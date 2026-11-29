'use strict';
/**
 * One WhatsApp connection (one website user). Holds the Baileys socket and
 * syncs with the website: reports status / QR / incoming messages / ticks,
 * sends only what the website queued (a person pressed Send there).
 */
const fs = require('fs');
const pino = require('pino');
const {
    default: makeWASocket, useMultiFileAuthState, DisconnectReason, fetchLatestBaileysVersion,
    downloadMediaMessage, normalizeMessageContent, getContentType, Browsers, jidNormalizedUser,
} = require('@whiskeysockets/baileys');
const config = require('./config');
const { log } = require('./log');

const quiet = pino({ level: 'silent' });
const sleep = ms => new Promise(r => setTimeout(r, ms));
let waVersion = null;

class Session {
    constructor(saved) {
        this.id = saved.id;
        this.token = saved.token;
        this.owner = saved.owner || 'Connection ' + saved.id;
        this.status = 'connecting';   // connecting | qr | connected | logged_out
        this.qr = null;
        this.phone = null;
        this.name = null;
        this.error = null;
        this.events = [];             // waiting to be sent to the website
        this.sentIds = new Set();     // ids of messages we sent (skip their echo)
        this.lastSync = null;
        this.syncError = null;
        this.stopped = false;
        this.removed = false;
        this.sock = null;
        this.retry = 0;
    }

    label() { return `[#${this.id} ${this.owner}]`; }

    // ── WhatsApp socket ─────────────────────────────────────────
    async start() {
        if (this.stopped) return;
        this.status = 'connecting'; this.qr = null;
        try {
            const dir = config.authDir(this.id);
            fs.mkdirSync(dir, { recursive: true });
            const { state, saveCreds } = await useMultiFileAuthState(dir);
            if (!waVersion) { try { waVersion = (await fetchLatestBaileysVersion()).version; } catch (e) { waVersion = undefined; } }
            const sock = makeWASocket({
                version: waVersion, auth: state, logger: quiet, printQRInTerminal: false,
                browser: Browsers.windows('WhatsappBulk'), markOnlineOnConnect: false, syncFullHistory: false,
                generateHighQualityLinkPreview: false,
            });
            this.sock = sock;
            sock.ev.on('creds.update', saveCreds);
            sock.ev.on('connection.update', u => this.onConnection(sock, u));
            sock.ev.on('messages.upsert', m => this.onMessages(m).catch(e => log(this.label(), 'message error', e)));
            sock.ev.on('messages.update', ups => this.onUpdates(ups));
        } catch (e) {
            this.error = e.message; log(this.label(), 'start failed', e);
            this.later(10);
        }
    }

    later(sec) { if (!this.stopped) setTimeout(() => this.start(), sec * 1000); }

    onConnection(sock, { connection, lastDisconnect, qr }) {
        if (sock !== this.sock) return;
        if (qr) { this.status = 'qr'; this.qr = qr; this.error = null; }
        if (connection === 'open') {
            this.status = 'connected'; this.qr = null; this.error = null; this.retry = 0;
            this.phone = (sock.user?.id || '').split(':')[0].split('@')[0];
            this.name = sock.user?.name || sock.user?.verifiedName || null;
            log(this.label(), 'connected as +' + this.phone);
        }
        if (connection === 'close') {
            const code = lastDisconnect?.error?.output?.statusCode;
            if (code === DisconnectReason.loggedOut) {
                log(this.label(), 'logged out on the phone');
                this.status = 'logged_out'; this.qr = null; this.phone = null;
                this.clearAuth();
                return;                          // the website decides: new QR or forget
            }
            if (this.stopped) return;
            this.retry++;
            const wait = code === DisconnectReason.restartRequired ? 1 : Math.min(60, 3 * this.retry);
            this.status = 'connecting';
            this.error = lastDisconnect?.error?.message || null;
            log(this.label(), `connection closed (${code || 'no code'}), reconnecting in ${wait}s`);
            this.later(wait);
        }
    }

    clearAuth() { try { fs.rmSync(config.authDir(this.id), { recursive: true, force: true }); } catch (e) { /* ignore */ } }

    // ── Incoming / own-phone messages ───────────────────────────
    async onMessages({ messages, type }) {
        for (const msg of messages) {
            const jid = msg.key?.remoteJid;
            if (!jid || jid === 'status@broadcast' || jid.endsWith('@newsletter') || jid.endsWith('@broadcast')) continue;
            const fromMe = !!msg.key.fromMe;
            if (fromMe && this.sentIds.has(msg.key.id)) continue;           // our own send echoing back
            if (type !== 'notify' && !fromMe) continue;                       // old history on connect
            const content = normalizeMessageContent(msg.message);
            if (!content) continue;
            const ctype = getContentType(content);
            if (!ctype || ['protocolMessage', 'reactionMessage', 'senderKeyDistributionMessage', 'pollUpdateMessage', 'editedMessage'].includes(ctype)) continue;
            const body = content[ctype] || {};
            const ev = {
                type: fromMe ? 'out_phone' : 'in', jid: jidNormalizedUser(jid), wa_id: msg.key.id,
                name: fromMe ? '' : (msg.pushName || ''), ts: Number(msg.messageTimestamp) || Math.floor(Date.now() / 1000),
                mtype: 'other', text: '',
            };
            const map = { conversation: 'text', extendedTextMessage: 'text', imageMessage: 'image', documentMessage: 'document', videoMessage: 'video',
                audioMessage: 'audio', stickerMessage: 'sticker', locationMessage: 'location', liveLocationMessage: 'location', contactMessage: 'contact', contactsArrayMessage: 'contact' };
            ev.mtype = map[ctype] || 'other';
            ev.text = typeof body === 'string' ? body : (body.text || body.caption || '');
            if (ctype === 'locationMessage' && body.degreesLatitude) ev.text = `📍 https://maps.google.com/?q=${body.degreesLatitude},${body.degreesLongitude}`;
            if (ctype === 'contactMessage') ev.text = body.displayName || 'Contact';
            if (['image', 'document', 'video', 'audio'].includes(ev.mtype)) {
                try {
                    const buf = await downloadMediaMessage(msg, 'buffer', {}, { logger: quiet, reuploadRequest: this.sock.updateMediaMessage });
                    const mime = body.mimetype || 'application/octet-stream';
                    const ext = (mime.split('/')[1] || 'bin').split(';')[0].replace('jpeg', 'jpg').replace('vnd.openxmlformats-officedocument.wordprocessingml.document', 'docx').replace('msword', 'doc').replace('ogg', 'ogg');
                    const filename = body.fileName || `${ev.mtype}-${msg.key.id}.${ext}`;
                    const up = await this.upload(buf, mime, filename);
                    if (up) Object.assign(ev, { media: up, mime, filename });
                } catch (e) { log(this.label(), 'media download failed', e); ev.text = ev.text || '(file could not be downloaded)'; }
            }
            this.events.push(ev);
            if (this.events.length > 2000) this.events.splice(0, this.events.length - 2000);
        }
    }

    onUpdates(ups) {
        for (const u of ups) {
            if (!u.key?.fromMe || u.update?.status == null) continue;
            const st = { 3: 'delivered', 4: 'read', 5: 'played' }[u.update.status];
            if (st) this.events.push({ type: 'ack', wa_id: u.key.id, status: st });
        }
    }

    async upload(buf, mime, filename) {
        const fd = new FormData();
        fd.append('session_id', String(this.id)); fd.append('token', this.token);
        fd.append('mime', mime); fd.append('filename', filename);
        fd.append('file', new Blob([buf], { type: mime }), filename);
        const r = await fetch(config.siteUrl('/api/wa/media'), { method: 'POST', body: fd, headers: { Accept: 'application/json' } });
        const j = await r.json().catch(() => ({}));
        if (!r.ok || !j.ok) { log(this.label(), 'upload refused', j.error || r.status); return null; }
        return j.media;
    }

    // ── Website sync ────────────────────────────────────────────
    async sync() {
        const events = this.events.splice(0, 200);
        const body = { session_id: this.id, token: this.token, status: this.status, qr: this.status === 'qr' ? this.qr : null,
            phone: this.phone, name: this.name, version: config.VERSION, error: this.error, events };
        let r, j;
        try {
            r = await fetch(config.siteUrl('/api/wa/sync'), { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
            j = await r.json().catch(() => ({}));
        } catch (e) {
            this.events.unshift(...events); this.syncError = 'Website not reachable (' + e.message + ')';
            return 10;
        }
        if (r.status === 401) { this.events.unshift(...events); this.syncError = j.error || 'Removed on the website'; return this.removedOnSite(); }
        if (!r.ok || !j.ok) { this.events.unshift(...events); this.syncError = j.error || ('HTTP ' + r.status); return 15; }
        this.lastSync = new Date(); this.syncError = null;

        if (j.command === 'logout') await this.logout();
        if (j.command === 'forget') { this.removedOnSite(true); return 0; }
        if (this.status === 'logged_out' && !j.command && !this.stopped) { this.status = 'connecting'; this.start(); }  // re-link: show a new QR
        for (const m of j.outbox || []) await this.send(m);
        return j.poll || 3;
    }

    /** Send one queued message (typed by a person on the website). */
    async send(m) {
        if (this.status !== 'connected' || !this.sock) { this.events.push({ type: 'result', id: m.id, ok: false, error: 'WhatsApp is not connected' }); return; }
        try {
            if (m.jid.endsWith('@s.whatsapp.net')) {
                const [found] = await this.sock.onWhatsApp(m.jid);
                if (!found?.exists) { this.events.push({ type: 'result', id: m.id, ok: false, error: 'This number is not on WhatsApp' }); return; }
            }
            const res = await this.sock.sendMessage(m.jid, { text: m.text });
            this.sentIds.add(res.key.id);
            if (this.sentIds.size > 5000) this.sentIds = new Set([...this.sentIds].slice(-2000));
            this.events.push({ type: 'result', id: m.id, ok: true, wa_id: res.key.id });
        } catch (e) {
            this.events.push({ type: 'result', id: m.id, ok: false, error: (e.message || 'Send failed').slice(0, 200) });
        }
        await sleep(1200 + Math.random() * 1800);   // a human-like gap between messages
    }

    async logout() {
        log(this.label(), 'logging out (asked by the website)');
        try { await this.sock?.logout(); } catch (e) { /* already closed */ }
        this.status = 'logged_out'; this.phone = null; this.qr = null;
        this.clearAuth();
    }

    removedOnSite(cleanly) {
        log(this.label(), cleanly ? 'disconnected on the website — removed from this PC' : 'not known to the website any more — removed from this PC');
        this.stop(); this.clearAuth(); this.removed = true;
        config.removeSession(this.id);
        return 0;
    }

    stop() { this.stopped = true; try { this.sock?.end(undefined); } catch (e) { /* ignore */ } }

    view() {
        return { id: this.id, owner: this.owner, status: this.status, phone: this.phone, name: this.name, error: this.error,
            lastSync: this.lastSync, syncError: this.syncError, waiting: this.events.length };
    }
}

module.exports = { Session };
