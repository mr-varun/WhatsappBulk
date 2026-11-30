# WhatsappBulk

A Windows app for sending WhatsApp messages to your contacts: personalised campaigns, ready-made
templates, an inbox for replies and automatic answers. It runs on one PC, with your data kept on that PC.

Built for a computer-training institute and net café and shared as open source (MIT).

> **Version 4 is being built.** It replaces the older versions listed below. Done so far: linking
> WhatsApp, contacts and templates. Coming next: campaigns, inbox, auto-replies, reports, then the
> installer. Until then, build it from source.

## What it does

| | |
|---|---|
| **Link WhatsApp** | Scan a QR code, or link with the phone number and an 8-letter code. One WhatsApp account. |
| **Contacts** ✓ | Groups with colours, three custom fields (course, batch, amount due…), notes, search, opt-out. Import from Excel / CSV (columns detected for you), a pasted list of numbers, or the members of a WhatsApp group. Export to Excel / CSV. Check which numbers are on WhatsApp. |
| **Templates** ✓ | Ready messages with fields (`{name}`, `{first_name}`, `{custom1}`, `{date}` …), fallbacks (`{name\|friend}`), random variations (`{Hi\|Hello\|Namaste}`), WhatsApp formatting (`*bold*`, `_italic_`, `~strike~`), a photo or file, and a live WhatsApp-style preview. |
| **Campaigns** | Send to groups with random gaps, a daily limit, quiet hours, a schedule, STOP opt-out, live progress, pause / resume / retry. |
| **Inbox** | Read and answer chats, with photos and files. |
| **Auto-replies** | Answer messages containing chosen words automatically. |
| **History & reports** | Every message with its status (sent / delivered / read), export. |
| **Settings** | Limits, password lock, backup / restore, import data from WhatsappBulk 2. |

## How it works

The window is a native Windows app (C# .NET 10, WinUI 3). WhatsApp itself is handled by a small hidden
engine (Node.js + [Baileys](https://github.com/WhiskeySockets/Baileys)) that the app starts and stops;
they talk over standard input / output. There is no browser inside and no open network port.
Everything — contacts, messages, the WhatsApp login — is stored in
`%LocalAppData%\WhatsappBulk`, or in a `data` folder beside the app when a file named `portable.txt`
is there (to carry it on a USB drive).

```
src/WhatsappBulk.App    the Windows app (pages, dialogs)
src/WhatsappBulk.Core   database, contacts, templates, message text, CSV / Excel, engine client
engine/                 WhatsApp engine (Node.js + Baileys), JSON lines over stdin / stdout
tests/                  unit tests + a real engine test (reaches a WhatsApp QR code)
```

## Build from source

Needs Windows 10 / 11, the [.NET 10 SDK](https://dotnet.microsoft.com/download) and
[Node.js](https://nodejs.org) 20 or newer.

```powershell
cd engine; npm ci; cd ..
dotnet build WhatsappBulk.slnx
dotnet test tests/WhatsappBulk.Core.Tests          # set WB_SKIP_ENGINE=1 to skip the online engine test
dotnet run --project src/WhatsappBulk.App
```

## Earlier versions

- **v3** linked WhatsApp to a website: release [`v3.0.0`](https://github.com/mr-varun/WhatsappBulk/releases/tag/v3.0.0).
- **v2** was a Flask web app using whatsapp-web.js: branch [`legacy-v2`](https://github.com/mr-varun/WhatsappBulk/tree/legacy-v2),
  release [`v2.1.0`](https://github.com/mr-varun/WhatsappBulk/releases/tag/v2.1.0). WhatsApp Web no longer
  lets it link new phones.

## Please use it responsibly

Message only people who know you and want to hear from you. WhatsApp does not officially support
automation on personal accounts; sending to many unknown numbers quickly can get a number restricted.
Campaigns use random gaps and a daily limit to keep sending gentle. Not affiliated with WhatsApp or Meta.

## License

MIT, see [LICENSE](LICENSE).
