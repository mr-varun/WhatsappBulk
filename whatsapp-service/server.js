'use strict';

const { Client, LocalAuth, MessageMedia } = require('whatsapp-web.js');
const qrcode  = require('qrcode');
const express = require('express');

const PORT       = parseInt(process.env.WA_PORT || '3000', 10);
const SESSION_DIR = process.env.WA_SESSION_DIR || './wa_session';

const app = express();
app.use(express.json({ limit: '50mb' }));

// ── State ────────────────────────────────────────────────────────────────────
let state = {
  status:  'initializing',   // initializing | qr | ready | disconnected
  qrDataUrl: null,
  message: 'Starting up…',
};
let _reinitPending = false;  // guard against double initialize() calls

// ── Browser: use the PC's own Chrome or Edge (Edge ships with Windows 10/11),
// so the release does not need to download a separate Chromium. Set
// WA_BROWSER to force a path; if nothing is found, puppeteer's own is used.
const fs   = require('fs');
const path = require('path');
function findBrowser() {
  const env = process.env;
  const candidates = [
    env.WA_BROWSER,
    env.PUPPETEER_EXECUTABLE_PATH,
    env.PROGRAMFILES && path.join(env.PROGRAMFILES, 'Google', 'Chrome', 'Application', 'chrome.exe'),
    env['PROGRAMFILES(X86)'] && path.join(env['PROGRAMFILES(X86)'], 'Google', 'Chrome', 'Application', 'chrome.exe'),
    env.LOCALAPPDATA && path.join(env.LOCALAPPDATA, 'Google', 'Chrome', 'Application', 'chrome.exe'),
    env['PROGRAMFILES(X86)'] && path.join(env['PROGRAMFILES(X86)'], 'Microsoft', 'Edge', 'Application', 'msedge.exe'),
    env.PROGRAMFILES && path.join(env.PROGRAMFILES, 'Microsoft', 'Edge', 'Application', 'msedge.exe'),
    '/usr/bin/google-chrome', '/usr/bin/chromium', '/usr/bin/chromium-browser',
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  ].filter(Boolean);
  return candidates.find(p => { try { return fs.statSync(p).isFile(); } catch (e) { return false; } });
}
const BROWSER = findBrowser();
console.log('[WA] Browser:', BROWSER || "puppeteer's bundled Chromium");

// ── WhatsApp client ───────────────────────────────────────────────────────────
const client = new Client({
  authStrategy: new LocalAuth({ dataPath: SESSION_DIR }),
  puppeteer: {
    headless: true,
    ...(BROWSER ? { executablePath: BROWSER } : {}),
    args: [
      '--no-sandbox',
      '--disable-setuid-sandbox',
      '--disable-dev-shm-usage',
      '--disable-gpu',
    ],
  },
});

client.on('qr', async (qr) => {
  console.log('[WA] QR code received');
  state.qrDataUrl = await qrcode.toDataURL(qr);
  state.status    = 'qr';
  state.message   = 'Scan the QR code with WhatsApp';
});

client.on('authenticated', () => {
  console.log('[WA] Authenticated');
  state.status  = 'initializing';
  state.message = 'Authenticated — loading session…';
});

client.on('ready', () => {
  console.log('[WA] Ready');
  state.status    = 'ready';
  state.qrDataUrl = null;
  state.message   = 'Connected';
});

client.on('disconnected', (reason) => {
  console.log('[WA] Disconnected:', reason);
  state.status    = 'initializing';
  state.qrDataUrl = null;
  state.message   = 'Starting new session…';
  // Single restart path (also used by the logout endpoint via this event)
  scheduleStart(3);
});

const FLASK_PORT = parseInt(process.env.WA_FLASK_PORT || '5000', 10);

client.on('message', async (msg) => {
  // Skip WhatsApp Status / Story broadcasts — not real messages
  if (msg.from === 'status@broadcast' || msg.type === 'e2e_notification') return;

  // Forward incoming messages to Flask webhook
  try {
    const http = require('http');

    // For GROUP messages: msg.from is the group JID (e.g. 120363xxx@g.us),
    // while msg.author holds the actual sender's JID (e.g. 919800000001@c.us).
    // For DIRECT messages: msg.from is the sender's JID, msg.author is undefined.
    const senderJid = msg.author || msg.from || '';

    // Strip WhatsApp JID suffixes and multi-device device ID
    // Multi-device JIDs look like: 919800000000:3@s.whatsapp.net
    // Step 1: remove device ID suffix (e.g. :3, :10)
    // Step 2: remove domain suffix (@c.us, @g.us, @s.whatsapp.net)
    const fromPhone = senderJid
      .replace(/:\d+/g, '')           // strip device ID (multi-device)
      .replace(/@[a-z0-9._-]+$/i, ''); // strip JID domain

    // Sender's display name (push name they set in WhatsApp)
    const fromName  = msg.notifyName || (msg._data && msg._data.notifyName) || '';

    const body = JSON.stringify({
      event:     'incoming',
      from:      fromPhone,
      from_name: fromName,
      body:      msg.body,
      type:      msg.type,
      hasMedia:  msg.hasMedia,
    });
    const req = http.request({
      hostname: '127.0.0.1',
      port:     FLASK_PORT,
      path:     '/wa-callback',
      method:   'POST',
      headers:  { 'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(body) },
    });
    req.on('error', () => {});  // silently ignore if Flask isn't up
    req.write(body);
    req.end();
  } catch (_) {}
});

client.on('message_ack', (msg, ack) => {
  // ack: 1=sent, 2=delivered, 3=read
  const statusMap = { 1: 'sent', 2: 'delivered', 3: 'read' };
  const status = statusMap[ack];
  if (!status || !msg.id._serialized) return;
  try {
    const http = require('http');
    const body = JSON.stringify({
      event:      'delivery',
      message_id: msg.id._serialized,
      status,
    });
    const req = http.request({
      hostname: '127.0.0.1',
      port: FLASK_PORT,
      path: '/wa-callback',
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(body) },
    });
    req.on('error', () => {});
    req.write(body);
    req.end();
  } catch (_) {}
});

// Start (and keep trying to start) the WhatsApp client. WhatsApp Web sometimes
// reloads while whatsapp-web.js is injecting ("Execution context was
// destroyed…"); before, that error crashed the whole service.
// whatsapp-web.js 1.34.x often bounces a not-yet-linked session through
// WhatsApp Web's ?post_logout page on the first start; a clean retry fixes it.
// Every (re)start goes through scheduleStart(), so only ONE browser ever runs.
let _startTry = 0, _starting = false, _startTimer = null;
function scheduleStart(seconds) {
  clearTimeout(_startTimer);
  _startTimer = setTimeout(async () => {
    if (_starting) return scheduleStart(2);          // a start is still running — wait for it
    try { await client.destroy(); } catch (_) {}      // close the old browser first
    startClient();
  }, seconds * 1000);
}
async function startClient() {
  if (_starting) return;
  _starting = true;
  try {
    state.status = 'initializing';
    state.message = _startTry ? `Starting WhatsApp again (try ${_startTry + 1})…` : 'Starting up…';
    await client.initialize();
    _startTry = 0;
  } catch (err) {
    _startTry++;
    const wait = Math.min(30, 3 * _startTry);
    console.error(`[WA] Start failed (${err.message}). Retrying in ${wait}s…`);
    state.status = 'initializing';
    state.message = `WhatsApp did not start — retrying in ${wait} seconds…`;
    scheduleStart(wait);
  } finally {
    _starting = false;
  }
}
process.on('unhandledRejection', (err) => console.error('[WA] Unhandled:', err && err.message ? err.message : err));

startClient();

// ── REST API ──────────────────────────────────────────────────────────────────

// GET /status
app.get('/status', (req, res) => {
  res.json({
    status:  state.status,
    message: state.message,
  });
});

// GET /qr — returns QR as base64 data URL (or null)
app.get('/qr', (req, res) => {
  res.json({ qr: state.qrDataUrl });
});

// POST /send
// Body: { phone: "919876543210", message: "Hello",
//         mediaBase64: "<base64>", mediaMime: "image/jpeg", mediaName: "photo.jpg" }
app.post('/send', async (req, res) => {
  if (state.status !== 'ready') {
    return res.status(503).json({ success: false, error: 'WhatsApp not connected', status: state.status });
  }

  const { phone, message, mediaBase64, mediaMime, mediaName } = req.body;
  if (!phone) {
    return res.status(400).json({ success: false, error: 'phone is required' });
  }

  const chatId = phone.replace(/[^0-9]/g, '') + '@c.us';

  try {
    let sentMsg;
    if (mediaBase64 && mediaMime) {
      const media = new MessageMedia(mediaMime, mediaBase64, mediaName || 'media');
      sentMsg = await client.sendMessage(chatId, media, { caption: message || '' });
    } else {
      sentMsg = await client.sendMessage(chatId, message || '');
    }
    res.json({ success: true, messageId: sentMsg.id._serialized });
  } catch (err) {
    console.error('[WA] Send error:', err.message);
    res.status(500).json({ success: false, error: err.message });
  }
});

// POST /logout
app.post('/logout', async (req, res) => {
  state.status    = 'initializing';
  state.qrDataUrl = null;
  state.message   = 'Starting new session…';
  res.json({ success: true });
  // client.logout() fires the 'disconnected' event which handles reinitialization
  try { await client.logout(); } catch (_) {}
});

// GET /groups — list all WhatsApp groups the account is in
app.get('/groups', async (req, res) => {
  if (state.status !== 'ready') {
    return res.status(503).json({ success: false, error: 'WhatsApp not connected' });
  }
  try {
    const chats  = await client.getChats();
    const groups = chats
      .filter(c => c.isGroup)
      .map(c => ({ id: c.id._serialized, name: c.name, count: c.participants.length }))
      .sort((a, b) => a.name.localeCompare(b.name));
    res.json({ success: true, groups });
  } catch (err) {
    res.status(500).json({ success: false, error: err.message });
  }
});

// GET /group-participants?id=<groupId> — participants of a group
app.get('/group-participants', async (req, res) => {
  const groupId = req.query.id;
  if (!groupId) return res.status(400).json({ success: false, error: 'id is required' });
  if (state.status !== 'ready') {
    return res.status(503).json({ success: false, error: 'WhatsApp not connected' });
  }
  try {
    const chat = await client.getChatById(groupId);
    const participants = await Promise.all(
      chat.participants.map(async p => {
        let name = '';
        try {
          const contact = await client.getContactById(p.id._serialized);
          name = contact.pushname || contact.name || '';
        } catch (_) {}
        return { phone: p.id.user, name, isAdmin: p.isAdmin };
      })
    );
    res.json({ success: true, groupName: chat.name, participants });
  } catch (err) {
    res.status(500).json({ success: false, error: err.message });
  }
});

// ── Start ─────────────────────────────────────────────────────────────────────
app.listen(PORT, '127.0.0.1', () => {
  console.log(`[WA Service] Listening on http://127.0.0.1:${PORT}`);
});
