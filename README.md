# WhatsappBulk Connector

Links **WhatsApp** to a website, so a team can chat with customers and students from the website,
each person through **their own WhatsApp connection**. The connector runs quietly on a Windows PC;
everything people see and use is on the website.

Built for a computer-training institute and net café, shared as open source (MIT).

```
Customer's WhatsApp ──► Connector on a PC ──(HTTPS, outgoing only)──► Website
                        holds the WhatsApp link       chats, inbox, contacts, admin overview
                        (Baileys, no browser)  ◄──    messages people typed and pressed Send
```

- **No browser inside, no open ports.** The connector talks to WhatsApp directly with
  [Baileys](https://github.com/WhiskeySockets/Baileys) and only makes outgoing HTTPS calls to the website.
- **Several connections on one PC.** Each website user (admin, each staff member) links separately;
  the same WhatsApp number may be linked in several places (WhatsApp allows 4 linked devices per number).
- **Sends only what the website queued.** A person types the message on the website and presses Send.
- **Incoming photos, PDFs and voice notes** are uploaded to the website's private storage.
- **Private by design.** WhatsApp login data stays in the connector's `data` folder on that PC.

## Install (Windows 10 / 11)

1. Download **`WhatsappBulk-Connector-win-x64.zip`** from the
   [latest release](https://github.com/mr-varun/WhatsappBulk/releases/latest) and unzip it, for example to
   `C:\WhatsappBulk-Connector`.
2. Double-click **`Install.cmd`**. The connector starts, starts again with Windows from now on, and opens
   its page at **http://127.0.0.1:47800**. Node.js is included.
3. On the website open **Staff Tools → WhatsApp → Connect my WhatsApp**. You get a 6-digit code.
4. Type the code in the connector page under **Add connection**.
5. A QR code appears **on the website**. On the phone: WhatsApp → **Linked devices** → **Link a device** → scan it.

`Uninstall.cmd` stops it and removes it from start-up. To disconnect a WhatsApp, press **Disconnect** on the
website (the connector then logs that device out and forgets it).

## For developers

```powershell
cd connector
npm install
node src/index.js --open        # page on http://127.0.0.1:47800
```

Settings and linked connections are saved in `data/connector/config.json` (`site` = the website address,
`port` = local page port). `WB_DATA_DIR` overrides the data folder.

### Website API (implemented by the website)

| Call | Body | Answer |
|---|---|---|
| `POST /api/wa/pair` | `{code, device}` | `{session_id, token, owner}` |
| `POST /api/wa/sync` | `{session_id, token, status, qr, phone, name, version, error, events[]}` | `{outbox[], command, poll}` |
| `POST /api/wa/media` | multipart `session_id, token, file, mime, filename` | `{media}` |

`status`: `connecting` · `qr` · `connected` · `logged_out`. Events: `in` (incoming), `out_phone`
(typed on the phone), `ack` (delivered / read), `result` (outcome of an outbox message). Commands:
`logout` (log this device out), `forget` (remove it from the PC).

**Release:** push a tag such as `v3.0.0`; the `release` workflow builds the ZIP with Node.js and publishes it.

## Earlier version

Version 2 was a stand-alone Flask app using whatsapp-web.js. It is kept on the
[`legacy-v2`](https://github.com/mr-varun/WhatsappBulk/tree/legacy-v2) branch and release
[`v2.1.0`](https://github.com/mr-varun/WhatsappBulk/releases/tag/v2.1.0).

## Please use it responsibly

Message only people who know you and want to hear from you. WhatsApp does not officially support
automation on personal accounts; sending to many unknown numbers quickly can get a number restricted.
Not affiliated with WhatsApp or Meta.

## License

MIT, see [LICENSE](LICENSE).
