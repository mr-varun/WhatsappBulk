# WhatsappBulk

A free, open-source **WhatsApp bulk messaging and auto-reply app** that runs on your own Windows PC.
Connect your WhatsApp by scanning a QR code, keep your customer or student contacts in groups, and
send personalised messages, photos and documents to all of them, with a safe delay between
messages, live progress, an inbox for replies and keyword auto-replies.

Made for a small computer-training institute and net café to message its own students and
customers, then shared as open source.

> **Your data stays on your PC.** The app only listens on `127.0.0.1`. Contacts, messages and the
> WhatsApp login are stored in the `data/` folder next to the app, never on someone else's server.

## Features

- **Connect WhatsApp** by scanning a QR code (like WhatsApp Web). Disconnect any time.
- **Contacts**: add by hand, **import CSV**, export CSV, keep them in **groups**, add custom fields,
  or **import members of one of your WhatsApp groups**.
- **Message templates** with variables such as `{{name}}`, filled in for each contact.
- **Bulk send / campaigns**: pick a group, a template and an optional photo, PDF or other file;
  **schedule** it for later; set the **delay between messages**; watch live progress;
  **pause, resume, cancel or retry** failed numbers.
- **Inbox** for incoming replies, and **auto-reply** rules by keyword.
- **History and reports**: every message with its status, CSV export, and sent / failed statistics.
- **Media library** for images and documents you send often.
- **Settings**: app name, company name, sending delay, WhatsApp service address.
- **Windows EXE** build (PyInstaller), so the shop PC does not need Python.

## How it works

```
Browser ──► Flask app (Python, 127.0.0.1:5000)  ──►  whatsapp-service (Node.js, 127.0.0.1:3000)
             contacts, templates, campaigns,          whatsapp-web.js: QR login, send,
             inbox, reports  (SQLite)                 groups, incoming messages ──► webhook back
```

`main.py` starts the Node.js service, starts the Flask app and opens the browser.

## Download (Windows 10 / 11)

1. Download **`WhatsappBulk-win-x64.zip`** from the
   [latest release](https://github.com/mr-varun/WhatsappBulk/releases/latest).
2. Unzip it to a folder, for example `C:\WhatsappBulk`, and run **`WhatsappBulk.exe`**.
   Nothing else to install: Node.js is included, and WhatsApp runs in the PC's own
   Microsoft Edge or Google Chrome. If Windows says *"Windows protected your PC"*, click
   **More info → Run anyway**.
3. The browser opens at `http://127.0.0.1:5000`. Log in with **`admin` / `admin123`** and
   **change the password** in Settings, then open **WhatsApp** and scan the QR code with your phone
   (WhatsApp → Linked devices → Link a device).

**Updating:** unzip the new version to a new folder and copy your old `data` folder into it.

## Install and run (from source)

Requirements: Windows 10/11, **Python 3.10+**, **Node.js 18+** (with Google Chrome or Edge installed).

```powershell
git clone https://github.com/mr-varun/WhatsappBulk.git
cd WhatsappBulk

python -m venv .venv
.venv\Scripts\activate
pip install -r requirements.txt

cd whatsapp-service
npm install
cd ..

python main.py
```

The browser opens at `http://127.0.0.1:5000`. Log in with **`admin` / `admin123`** and
**change the password straight away** in Settings. Then open **WhatsApp**, scan the QR code with
your phone (WhatsApp → Linked devices → Link a device), and you are ready.

## Build the Windows EXE

```powershell
build.cmd
```

The app is created in `dist\WhatsappBulk\`. Your data is kept in `dist\WhatsappBulk\data\`, so back
that folder up and keep it private.

**Publishing a release:** push a tag such as `v2.1.0`. The `release` workflow builds the EXE, adds
the WhatsApp service and a Node.js runtime, and publishes `WhatsappBulk-win-x64.zip` to GitHub
Releases.

## Contact CSV format

```csv
name,phone,email,group_name,custom1,custom2,custom3
Ravi Kumar,919845012345,ravi@example.com,DCA Batch,,,
```

Phone numbers need the country code (for India `91…`), with no `+` or spaces.

## Please use it responsibly

- Message only people who **know you and agreed** to receive messages: your students and
  customers. Do not use it for spam.
- WhatsApp does not officially support automation on personal accounts. Sending to many new numbers
  quickly can get a number **restricted or banned**. Keep a delay of a few seconds, start small,
  and use a number you can afford to lose.
- This project is not affiliated with WhatsApp or Meta. It uses
  [whatsapp-web.js](https://github.com/pedroslopez/whatsapp-web.js).

## Keep these private

Never share or upload `data/` or `instance/`. They contain your **WhatsApp login session**,
your database of contacts and messages, and the app's secret key. They are listed in
`.gitignore`.

## Project layout

| Path | What it is |
|---|---|
| `main.py` | Starts the Node service and the Flask app, opens the browser |
| `app/` | Flask app: blueprints (contacts, templates, send, campaigns, inbox, auto-reply, history, reports, media, WhatsApp, settings), models, campaign worker |
| `whatsapp-service/` | Node.js REST service around whatsapp-web.js (QR, send, groups, incoming webhook) |
| `pyinstaller.spec`, `build.cmd` | Windows EXE build |

## License

MIT, see [LICENSE](LICENSE).
