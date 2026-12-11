# Deploying Osampim — four ways

The system is one server program (API + web app + PostgreSQL database). Every device — browser, phone, tablet,
desktop till — opens that server. The four options below differ only in **where the server runs**. The client
can start with one and move to another later: the data moves with a backup and restore.

| | 1. On-site PC | 2. On-site + remote access | 3. Free cloud (trial) | 4. Cloud server (Hetzner/VPS) |
|---|---|---|---|---|
| Running cost | none (PC + power) | none | none | small monthly VPS fee (+ domain, optional) |
| Works when the internet is down | **yes** (whole hotel keeps selling) | yes inside the hotel | no | no (tills queue sales offline up to 72 h, then sync) |
| Reach from outside the hotel | no | yes, private (Tailscale) | yes | yes |
| Phones install it as an app (needs https) | no — browser use only | **yes** | yes | yes |
| Several branches on one system | no | no | demo only | **yes** |
| Who looks after the machine | the hotel (UPS, backups to USB) | the hotel | the providers | you / the provider |
| Speed | fastest (local network) | fast | sleeps when idle | good (depends on the hotel's internet) |
| Best for | single hotel, unreliable internet, tight budget | single hotel whose owner checks reports from home | demos, training, trials | groups, owners who want no hardware on site |

### Which one for which client

| The client says | Set up | What you do |
|---|---|---|
| "One hotel, the internet is not reliable" | Option 1 | Run `Osampim-Setup.exe` on the server PC. |
| "Same, but I want to see reports from home / staff phones should install the app" | Option 2 | Option 1, then Start menu → Osampim → **Turn on remote access** on the server PC. |
| "No server PC on site, everything online" or "several branches" | Option 4 | Rent a small cloud server, run `setup.sh`, open the address and enter the set-up code. |
| "Let me try it first" | Option 3 | Free trial on Render + Neon. |

Whichever is chosen, **Settings → System → Opening Osampim from outside** shows the addresses that work for that
server and, for an on-site PC, whether remote access is on.

**Recommendation for most Ghanaian single properties:** option 1, adding option 2 once anyone needs remote
access or phone installs. **For groups or hotels with dependable fibre:** option 4.

---

## Option 1 — On-site Windows PC

What you need: a Windows 10/11 PC (or server) that stays on, 8 GB RAM, SSD, on a UPS; the hotel Wi-Fi/LAN.

1. Download **Osampim-Setup-<version>.exe** (GitHub → Releases, or the **osampim-setup-windows** artifact of the
   latest green CI run) and run it on the PC. Next, Next, Finish. It brings its own database (PostgreSQL 16, as the
   Windows service **OsampimDb** on port 5433 or the next free one, data in `C:\Osampim\Data`), installs the
   **OsampimPos** service (starts with the PC, restarts itself after a crash), opens the firewall to the private
   network (TCP 5000, UDP 5001 for discovery) and turns on nightly backups (`C:\Osampim\Backups`).
2. At the end it opens `http://localhost:5000`: the **set-up wizard** asks for the business name and creates the
   owner account with the password you choose. There is no default password. From another device the wizard asks
   for the set-up code in `C:\Osampim\Server\setup-code.txt` (removed when set-up is done).
3. **Tills** (desktop app): on first start it looks for the server on the network and lists it; pick it, name the
   till and tap **Ask to join**. **Phones and tablets**: in Settings → Terminals → **Connect a device**, scan the QR
   code, name the device and ask to join. Either way the device shows a four-letter code; a manager sees the same
   code in Settings → Terminals (and in the bell) and taps **Approve** — a new till numbered T01, T02… or a
   replacement for an existing till. No keys to type.
4. A fixed IP for the server PC is no longer required for tills: if the router gives it a new address, the desktop
   app finds it again on its next start. Phones opened from the QR code use the address at that time, so a
   **fixed IP (DHCP reservation)** is still worth setting for them.
5. Off-site copy of backups: set `Backups.Offsite` in `C:\Osampim\Server\appsettings.Production.json` (see
   "Cloud management and off-site backups" below). The off-site passphrase is in the same file
   (`Backups.EncryptionPassphrase`): copy it somewhere safe off this PC. `backup.ps1 -Destination E:\OsampimBackups`
   in `C:\Osampim\Setup` still works for a USB disk.

**Updates.** Settings → System → **Updates** shows when a newer version is out (the server checks daily and tells
the owner in the bell). **Update now** downloads the new setup program, checks its SHA-256 against the release
feed, backs up the database and runs the setup silently; the server restarts in a minute or two and tills
reconnect by themselves (they keep selling offline meanwhile). If the backup fails nothing is installed. Running a
newer Osampim-Setup.exe by hand does the same. Permission `system.update` (Owner). The release feed is
`https://github.com/<owner>/<repo>/releases/latest/download/update.json`, set at build time; another feed can be
set with `Updates:FeedUrl` (https only, on `Updates:AllowedHosts`, GitHub by default). **The releases must be
downloadable without signing in**: if the repository is private, publish releases from a public repository (or
another https host listed in `Updates:AllowedHosts`) and point `Updates:FeedUrl` at it. To release: tag the commit
`v0.24.0` and push the tag; CI builds the installer, installs it on a clean Windows machine to test it, and
publishes it with `update.json`.

**Uninstall** (Windows Settings → Apps) removes the program and the services but keeps the data
(`C:\Osampim\Data`, `C:\Osampim\Backups`, `C:\Osampim\Server\appsettings.Production.json`); installing again
picks them up.

**Existing installs** (the zip package with PostgreSQL installed separately) upgrade with the same setup program:
it keeps the settings and the existing database, and leaves the separate PostgreSQL in use. The zip package
(**osampim-server-windows** artifact, `install-server.ps1 -PostgresPassword …`) remains for anyone who prefers it.

Limits: browsers only allow installing the app and its offline mode on `https` addresses, so on plain
`http://<ip>:5000` phones use it in the browser. The desktop app is not affected. Option 2 removes the limit.

## Option 2 — On-site PC with private remote access (Tailscale)

On top of option 1. Free for small teams, and nothing is opened to the public internet: only devices signed in to
the owner's Tailscale network can open the address.

1. On the server PC open **Start → Osampim → Turn on remote access** (manual package: run
   `powershell -ExecutionPolicy Bypass -File .\enable-remote-access.ps1`). It installs Tailscale if it is missing,
   opens the sign-in page (use the owner's account) and then shows an address like
   `https://osampim-server.tail1234.ts.net`.
2. The first time, Tailscale may ask for a one-time setting: in the Tailscale admin console → DNS, turn on
   **MagicDNS** and **HTTPS Certificates**, then run step 1 again. The script opens that page for you.
3. Owner and managers install Tailscale on their phone or laptop and sign in with the same account (or are invited
   from the Tailscale admin console → Users). They open the https address from anywhere; phones can install the app
   from it.
4. Check it in Osampim: **Settings → System → Opening Osampim from outside** shows "Remote access on" and the address.

Inside the hotel nothing changes: tills keep using the local address, so the hotel still works when the internet
is down. To stop remote access: **Start → Osampim → Turn off remote access**.

## Option 3 — Free cloud trial (Render + Neon)

See `deploy/free-cloud/README.md`. Free web services sleep when nobody uses them and free plans change, so use
this for demos and training, not for a live hotel.

## Option 4 — Cloud server (Hetzner Cloud or any Ubuntu VPS)

What you need: an Ubuntu 24.04 server with 2 vCPU / 4 GB RAM (e.g. Hetzner CX22 class), its public IP, and
optionally a domain. Hetzner's nearest data centres to Ghana are in Germany/Finland; expect roughly 100–150 ms
latency, which is fine for this app.

1. Create the server (Ubuntu 24.04, add your SSH key). Optionally add a Hetzner firewall allowing 22, 80, 443.
2. SSH in and get the code. The repository is private, so use a read-only deploy key or a fine-grained GitHub
   token with read access:
   ```
   git clone https://<token>@github.com/<owner>/Osampim-POS.git /opt/osampim
   cd /opt/osampim/deploy/cloud-vps
   bash setup.sh                 # no domain yet: you get https://<ip-with-dashes>.sslip.io
   bash setup.sh pos.myhotel.com # with a domain whose DNS A record points to the server
   ```
   It installs Docker and the firewall (SSH, HTTP, HTTPS only), writes `.env` with new random passwords, builds and
   starts PostgreSQL (not reachable from the internet), the app, and Caddy, which gets and renews the HTTPS
   certificate by itself. At the end it prints the address and a **set-up code**.
   Open the address in any browser, enter the code, name the business and create the owner account with your own
   username and password. There is no default password, and the code stops working once the owner account exists.
   (Servers installed before 0.24.3 keep their existing admin account; nothing changes for them.)
   Devices: phones, tablets and PCs just open the address in a browser (phones can install it as an app); the desktop
   till app asks for the address the first time. Each device asks to join and is approved under Settings → Terminals.
3. Backups run every night at 02:30 into `deploy/cloud-vps/backups` (30 days kept). Set the `OFFSITE_*` lines in
   `.env` and `docker compose up -d` to also send each one, encrypted, to S3-compatible storage (below).
4. Updates: `bash update.sh` (takes a backup, pulls, rebuilds, restarts; migrations run on start).
   Restore: `bash restore.sh backups/<file>.dump` (or an off-site `<file>.dump.osenc` copied into `backups/`).
5. Switching from the free sslip.io address to your own domain later: point the domain's A record at the server,
   then run `bash setup.sh pos.myhotel.com` again (keeps passwords and data). Users then open the new address.

---

## For every option

- There is no default password: the first visit opens the set-up wizard, which creates the owner account (cloud
  installs that set `Seed__AdminPassword` get an `admin` account instead, which must change its password at first
  login). Create named users for staff; do not share the owner login.
- Keep the generated keys (`appsettings.Production.json` on Windows, `.env` on the cloud server) private and
  backed up with the data: without the database password a backup cannot be restored onto the same install.
- Test a restore once before going live.

---

## Time clocks, room keys and till hardware — Sprint 5.3

**Time clocks (ZKTeco and compatible, push/ADMS firmware).** On the clock: Menu → Comm. → Cloud Server Setting → server address = this server's address on the
property network, port = the port Osampim listens on, HTTPS off unless the server has a certificate the clock trusts. The clock appears under Settings → Devices as
"waiting"; check its serial number and accept it, then press "Send staff to clocks" and enrol fingers or faces on the clock against each person's clock number.
* Keep `/iclock` reachable from the clocks only: on a cloud or internet-facing server, allow it from the property's address (reverse proxy or firewall) and turn on
  "Only accept it from its current address" for each clock (give the clocks fixed addresses first). Clocks send in plain HTTP; never route them over the open internet.
* Clocks keep punches while the server is unreachable and send them later; punches older than a day before a clock was accepted are kept but not counted.
* Settings: `Devices:Worker=false` stops the offline check; `RateLimits:Clocks` (default 240 calls a minute per address).

**Room keys.** Osampim does not write lock cards itself: each lock brand's encoder writes its own secret format. On the front-desk PC that has the encoder, install the
desktop app and create `lock-encoder.json` in the app's configuration folder (on Windows `%APPDATA%\com.osampim.pos\`):

```json
{
  "program": "C:\\LockSystem\\encoder.exe",
  "issue": ["/issue", "/room={room}", "/from={from:yyyyMMddHHmm}", "/to={until:yyyyMMddHHmm}", "/name={guest}"],
  "erase": ["/erase"],
  "read": ["/read"],
  "cardPrefix": "CARD=",
  "timeoutSeconds": 60
}
```

Use the command-line options your lock vendor documents for its encoder program (ask them for the "PMS interface" or command-line encoder). Placeholders: `{room}`,
`{guest}`, `{count}`, `{card}`, `{from:FORMAT}`, `{until:FORMAT}` (yyyy yy MM dd HH mm). `cardPrefix` picks the card number out of the program's output. The program
runs directly (no shell) with checked values; the web app cannot choose the program or its options. Then switch on "Room-lock encoder" for that till under Settings → Terminals.
Without it, staff cut keys on the vendor's program and record them under Front desk → Room keys.

**Scales, label printers, pole displays, customer screens** are set per till under Settings → Terminals → Other hardware:
* Scales on a serial or USB-serial port (COM3, /dev/ttyUSB0): set the speed and whether the scale streams its weight or answers W/ENQ. Mark products "Sold by weight"
  (price per kg). In a browser without the desktop app, Chrome and Edge can reach the scale through Web Serial (the browser asks for the port once).
* Label printers: like the receipt printer (`TCP:address` or the Windows printer name), language TSPL (TSC, Xprinter and most others) or ZPL (Zebra), label size in mm.
* Pole displays (2 × 20, Epson DM-D command set) on a serial port.
* Customer screen: a second monitor; the till's screen button opens the display there (full screen in the desktop app).

The desktop app must be rebuilt and reinstalled (version 0.2.0) for serial devices, the encoder and the customer window.

**Rules and the inbox.** Rules use the same e-mail/SMS/WhatsApp settings as guest messages (`Messaging:*`). `Automation:Worker=false` stops the overdue-task check.

## Insights and the AI service — Sprint 5.2

Insights (forecasts, room price suggestions, till flags, the morning brief and the assistant) work on the server alone; no outside service is needed.
An AI service is optional (Settings → AI): Anthropic (Claude) or OpenAI, or an OpenAI-compatible service at another https address. With one:
the assistant and the brief are phrased by the service, and photos or scanned PDFs of invoices can be read. Without one, the assistant answers from
the reports and invoice PDFs made by a computer are read from their own text.

* **What is sent:** for a question or a brief, the figures behind it (totals by day, outlet and payment method — no guest names, no staff names unless
  "Send staff names" is switched on); for a scan, the invoice file. Nothing else. The service's own terms apply to what it receives; tell owners before switching it on.
* **The key** is stored encrypted with a key derived from the server's `Jwt:Key`; it is never shown again. If `Jwt:Key` changes, enter the AI key again.
* The server must reach `api.anthropic.com` or `api.openai.com` (or your service) over https. Offline sites keep everything else working.
* **Room prices:** suggestions change nothing until a manager with `frontdesk.rates.manage` applies them; applying sets a one-night rate on the rack plan (seen in Front desk → Rates as a season named "Suggested: …"). Suggestions are measured from the usual rate, so they do not compound. The largest change is set under Settings → AI (default 20%).
* **Till flags** compare each person's day with colleagues; they are for a manager to look into, not proof of anything.
* Settings: `Intelligence:Worker=false` stops the morning run (the hour is set under Settings → AI); `Intelligence:AllowLocalAi=true` allows an http AI address on this machine (testing only).

## Licences, white label, public API and webhooks — Sprint 5.1

**Licences.** Every installation runs a 30-day trial with everything from the first start of version 0.20 (existing installs included). Osampim then sends a licence: a line starting `OSL1.`, signed with Osampim's private key and checked on the server with the public key built into it, so it works without internet. Install it under Settings → Licence (permission `system.licence.manage`, Owner). Plans: Starter (1 branch, 10 users, 3 tills; POS, stock and reports), Hotel (1 branch, 50 users, 15 tills; front desk, accounting, purchasing, HR, maintenance, events, CRM, online, payments), Group (10 branches, 300 users, 80 tills; + vendors, memberships, cloud hub, public API, insights), Enterprise (no limits, everything, white label); a licence can name its own limits and modules.

* After the end date: the grace days in the licence (normally 14) with everything, then only the Starter modules. Nothing is deleted and every screen stays readable; only changes in other modules are refused (402). Selling, stock, reports and guests' check-out and payments always work.
* Limits are checked only when adding a branch, activating a user or adding a till — being over a limit after a downgrade stops nothing that already runs.
* `Licensing:Enforce=false` turns enforcement off (test servers).
* The server remembers the latest day it has seen; setting the computer's clock back does not extend a trial or licence.
* **If the private key leaks:** make a new key pair, put the new public key in `LicenceMath.VendorPublicKey`, release a build, and re-issue every customer's licence (licences signed with the old key stop working on the new build).
* **Issuing (Osampim only):** `dotnet Osampim.Api.dll issue-licence osampim-vendor-private.pem licence.json [licence.txt]`, with `licence.json` like `{"id":"L-2027-0042","customer":"Ama Lodge Ltd","plan":"hotel","issued":"2027-01-01","expires":"2027-12-31","graceDays":14,"limits":{"branches":1,"users":50,"terminals":15},"features":["frontdesk","accounting","procurement","hr","maintenance","events","crm","online","payments"]}` (limits 0 = no limit). The command refuses a key that does not match the public key in the build. **The private key never goes into the repository or onto customers' servers**; keep it offline with a backup. Replacing the key pair means a new build (`LicenceMath.VendorPublicKey`) and re-issuing every licence.

**White label** (Settings → Branding, `system.branding.manage`): logo (PNG/JPEG/WebP, ≤256 KB), brand colour, support phone/e-mail/website — any licence. Product name, short name and hiding "Powered by Osampim" need the `whiteLabel` feature. The browser title, sign-in page, menu, printouts and the foot of receipts follow it.

**Public API and webhooks** (Settings → API & webhooks, `system.api.manage`; feature `publicApi`): keys `osp_…` with scopes, shown once; `/api/v1` is described in API.md. Put the server behind HTTPS before giving keys to outside systems (Option 2/4). Webhook addresses must be https on the public internet (private and local addresses are refused, also after DNS lookups); `Platform:AllowLocalWebhooks=true` allows http and this network for testing only. `RateLimits:Api` (300 per minute per key). `Platform:Worker=false` stops background sending (CI).

**Memberships**: renewal reminders use the SMS/e-mail settings of Guests → Messaging; with a payment gateway that makes links, the SMS carries a payment link. Settings keys `memberships.grace_days` (7) and `memberships.remind_days` (7). `Memberships:Worker=false` stops the hourly run.

## Cloud management and off-site backups — Sprint 4.5

**The owners' hub.** One server runs with `Deployment:Mode = Cloud` (the cloud server of Option 4 does by default):
owners sign in there and see every property under **All properties** — today's takings, outlet sales, rooms sold,
ADR/RevPAR, till variances, 14-day trends, each property's backups and live state, and alerts (server not heard from
for 30 minutes, backups failed or stale, off-site copies failing, tills short, heavy voids, till operations failing to
sync, gateway money not recorded). The hub can be a property's own server too.

**Linking a property.** On the hub: All properties → Properties → Add property; it shows a key once. On that
property's server: Settings → Cloud, enter the hub's address (https) and the key. The server then reports every
5 minutes (`Cloud:PushMinutes`): a heartbeat and its figures for today and yesterday, and works back through the
last 30 days once. Only figures and health go up; no guest or staff details, and nothing comes down. The server
needs outbound https to the hub only. A leaked key: Properties → New key (the old one stops at once), then enter the
new key on the property. Hub settings: `cloud.offline_minutes` (30), `cloud.alert_cash_short` (50), `cloud.alert_backlog` (500).
Owners and General Managers get `cloud.view`/`cloud.manage` on new installs; on existing ones add them in Settings → Roles.

**Encrypted off-site backups.** After each nightly `pg_dump` the server encrypts the dump (AES-256-GCM, key from
`Backups:EncryptionPassphrase` via PBKDF2) and copies it off the property, then deletes off-site copies older than
`Backups:Offsite:KeepDays` (90; the newest 3 are always kept). Nothing is sent unencrypted: without a passphrase of
16+ characters the copy is refused and reported. The passphrase is not stored in the database (the database is
what is being backed up) — keep it in the owner's password manager.

```json
"Backups": {
  "EncryptionPassphrase": "<32 random characters>",
  "Offsite": { "Provider": "S3", "Endpoint": "https://s3.eu-central-003.backblazeb2.com", "Region": "eu-central-003",
               "Bucket": "myhotel-backups", "AccessKey": "…", "SecretKey": "…", "Prefix": "ada", "KeepDays": 90 }
}
```

`Provider`: `None`, `Folder` (`Path`: a NAS share, USB disk or synced OneDrive/Google Drive folder) or `S3` (Backblaze
B2, Cloudflare R2, Wasabi, AWS S3, MinIO). Give the storage key access to that bucket only; with B2/S3 turn on object
lock or versioning so a compromised server cannot delete old copies. Settings → System → Test writes, lists and
deletes an encrypted test file. Restoring: download the `.osenc` file, then
`Osampim.Api.exe decrypt-backup <file>.dump.osenc <file>.dump` (Windows, in the install folder, with the passphrase)
or `bash restore.sh backups/<file>.dump.osenc` on the cloud server, and `pg_restore` as usual.

## Payment gateways and GRA E-VAT — Sprint 4.3

Mobile money (MTN MoMo, Telecel Cash, AT Money) and cards are taken through **one** gateway set in the server configuration (never in the database or the browser):

```json
"Payments": {
  "Provider": "Paystack",                      // Paystack, Hubtel, Simulated (training: no money moves), or "" (off)
  "Paystack": { "SecretKey": "sk_live_..." },
  "Hubtel":   { "ApiId": "...", "ApiKey": "...", "MerchantAccount": "POS sales ID" },
  "Gra":      { "StagingUrl": "https://...", "LiveUrl": "https://...", "SecurityKey": "..." }
}
```

On Windows use environment variables (`Payments__Provider`, `Payments__Paystack__SecretKey`, …) or `appsettings.Production.json` readable only by the service account.

- **How a payment is verified.** The till or desk sends a prompt to the payer's phone (or shows a QR for the provider's card page). The payment is marked paid only when the provider's own API says so — Paystack `GET /transaction/verify/{reference}`, Hubtel's transaction-status API — checked every few seconds while the cashier waits and in the background (every 15 s for two minutes, then every minute; prompts lapse after `payments.charge_minutes`, default 10, but late approvals within 30 minutes still count). The payer's SMS or screenshot is never accepted as proof. Each verified charge can be recorded once, on its own bill/deposit/folio, for its exact amount.
- **Callbacks.** Point the provider's webhook at `https://<public address>/api/public/payments/paystack` (or `/hubtel`) and expose that path like the booking site. A callback only makes the server ask the provider; Paystack callbacks with a wrong `x-paystack-signature` are ignored. Payments → Callback log shows what arrived.
- **Refunds.** Paystack refunds go back to the payer's wallet or card from the bill, deposit or folio. Hubtel has no refund API: the refund is listed under Payments → Refunds to send from the Hubtel dashboard, then marked done with its reference.
- **Ledger.** Gateway payments post to **1050 Payment gateway clearing** (`pay.Gateway`). When the provider pays out, record it under Payments → Payouts: Dr bank (what arrived), Dr **6170 Payment processing fees** (`gateway_fees`), Cr 1050. Money paid but never recorded on a bill is listed (Payments → Gateway payments → Paid, not recorded) to record or send back.
- **Requiring the gateway.** `payments.require_gateway_momo` = true makes the prompt the only way to take mobile money; supervisors with `payments.manual_verify` can still record a payment by hand (noted "Verified by hand").
- **GRA E-VAT.** `gra.evat.mode`: `off` (default), `simulate` (training stamp, nothing sent), `staging`, `live`. Set `gra.evat.tin`, and check `gra.evat.levy_map` (which GRA levy slot A–E each tax code fills; default `NHIL=A,GETF=B,COVID=C,CST=D,TL=E,TOURISM=E`) and `gra.evat.vat_codes` against GRA's current integration guide. Every closed bill and refund is sent as JSON with the `security_key` header to the configured URL; the SDC id, receipt number, signature and QR code GRA returns are printed on the receipt. A tax code with no levy slot stops signing with a message rather than under-reporting. If GRA cannot be reached the receipt prints "E-VAT signature pending" and the invoice is retried (1, 5, 15 minutes, then hourly; Payments → GRA E-VAT shows each request and answer, with "send again"). **Run against GRA's staging server and have GRA confirm the invoices before switching to live**: field names in GRA's API differ between versions and the parser only accepts answers that carry a signature or QR.
- **Events and company invoices** can take the same prompt or payment QR (Events → payment → account "Mobile money prompt"; Front desk → Company invoices → Payment).

## Booking site, QR menus and channel managers — Sprint 4.2

Guests reach these from the internet, so the server needs a public https address (Option 2's tunnel, Option 4, or a reverse proxy) and that address in Settings → System → `crm.messaging.public_url` (e.g. `https://book.yourhotel.com`). Booking messages, the guest's link, the QR codes and the in-house guest's stay page link (Sprint 4.4) all use it. Set `frontdesk.stay_link_on_checkin` = true to send that link by SMS/e-mail at check-in; the desk can also show it as a QR code or send it from the folio (Guest link).

Only these paths need to be public; keep everything else (staff app, `/api/*` for staff, `/hubs`) on the hotel network or behind the VPN:

```
/book  /book/*  /m/*  /stay/*  /guest.html  /assets/*  /favicon.svg
/api/public/*                (includes the payment gateway callbacks, Sprint 4.3)
/api/channel/v1/*            (only if a channel manager connects)
```

With nginx in front: `location ~ ^/(book|m/|stay/|guest\.html|assets/|favicon\.svg|api/public/|api/channel/v1/) { proxy_pass http://127.0.0.1:5000; proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for; proxy_set_header X-Forwarded-Proto $scheme; }` and `location / { return 404; }` on the public name, with `Proxy:Enabled=true` so rate limits see the guest's address. The guests' pages are a separate small page (`guest.html`), so a phone scanning a table loads about 0.5 MB and none of the staff app.

Limits per address (appsettings `RateLimits`): `Auth` 20 sign-ins, `Public` 120, `PublicWrite` 15 (bookings, enquiries, table orders), `PublicAssets` 600 (pictures), `Channel` 300 requests a minute. Background work (releasing unpaid holds, closing unanswered table requests after 3 hours, sending channel webhooks) runs every 30 seconds; `Portal:Worker=false` switches it off (Online → Channel manager → Activity → Send waiting now runs it by hand).

Set-up order: Front desk → Room types (photos, descriptions) and Rate plans (Sell online) → Online → Booking site (texts, cover, payment instructions, switch booking on) → QR codes (make, print, put on tables) → Channel manager (connect, give the key to the provider, map their codes).

## Guest messages (SMS, WhatsApp, e-mail) — Sprint 4.1

Campaigns and birthday greetings only go to guests who agreed to the channel. The providers are set in the server configuration (`appsettings.Production.json` on Windows, `.env` on the cloud server — use `__` instead of `:` in environment variables), never in the database:

```json
"Messaging": {
  "Smtp": { "Host": "smtp.gmail.com", "Port": 587, "User": "hotel@example.com", "Password": "app-password", "From": "Osampim Lodge <hotel@example.com>", "EnableSsl": true },
  "Sms": { "Url": "https://sms.arkesel.com/api/v2/sms/send", "ApiKey": "…", "AuthHeader": "api-key", "Sender": "OSAMPIM" },
  "WhatsApp": { "Url": "https://your-gateway.example/whatsapp/send", "ApiKey": "…", "AuthHeader": "Authorization", "Body": "{\"to\":\"{to}\",\"message\":\"{message}\"}" }
}
```

`Body` is the JSON the gateway expects, with `{to}` (international form, e.g. 233244…), `{message}` and `{sender}`; the SMS default suits Arkesel v2. Under Settings → System set `crm.messaging.sender_name` (the hotel's name in messages) and `crm.messaging.public_url` (this server's public address, for the unsubscribe link). `crm.messaging.mode` = `simulate` marks messages sent without sending (for training), `off` holds them.

