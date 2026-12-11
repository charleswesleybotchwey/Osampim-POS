# Phase 5 — Enterprise and intelligence: status

## Drafts, set-up links and the two remote set-ups — version 0.24.3 (added 11 Dec 2026)

- **Drafts.** What is typed into a set-up form (products, categories, rooms and room types, rate plans, corporate accounts, guests,
  outlets, terminals, taxes, stock items and locations, suppliers, budgets, employees, vendors and contracts, assets, venues,
  packages, facilities, plans, members, returnables, day-use packages, ledger accounts, supplier bills) is kept on the device until
  Save is pressed. Closing the dialog, refreshing or going to another page loses nothing; reopening the form puts the draft back
  with a "Discard draft" link. Kept per signed-in user, only on that device, for 14 days; a draft goes back only into the form it
  came from (the blank "new" form, or the same record unchanged). Forms with a password field and money-taking forms (payments,
  day-use start, voids) are left out on purpose. `apps/web/src/lib/drafts.ts`; a form takes part with `data-draft`.
- **Set-up links.** Where a form depends on something set up elsewhere, the field carries a link to that place: product → categories
  and modifier groups; room and bulk rooms → room types; rate plan → room types and corporate accounts; terminal → outlets; stock
  location → outlets; member → plans; plan → facilities; day use → rooms and room types. With nothing to choose from yet the link
  becomes a button ("Add a category first"). The draft keeps the half-filled form for the way back. `components/SetupLink.tsx`.
- **On-site with Tailscale.** `enable-remote-access.ps1` now installs Tailscale when missing, opens sign-in, turns the https address
  on and explains the one-time admin setting; it ships in the installer with Start-menu entries (Turn on / Turn off remote access).
  `GET /api/system/remote-access` (terminals permission) reports the addresses and Tailscale's state, read-only; Settings → System
  shows it. The server never changes Tailscale's settings itself.
- **Online server.** `setup.sh` no longer makes an admin account: it prints a set-up code (`Setup:Code`, random, kept in the
  private `.env`) and the owner creates their own account in the wizard. Same for the Render trial. Older installs are unchanged.
- Not run here: Tailscale itself and the cloud script (no Tailscale or Docker in the build sandbox). The status parsing is unit
  tested; the script paths need one real run each.

## Codes made by the system — version 0.24.2 (added 11 Dec 2026)

Set-up needs only names. Wherever a code, SKU or number used to be typed it may now be left blank and the server makes one:
- a short code from the name ("Deluxe King Suite" → `DELUKS`), with a number added when it is taken (`DELUKS2`): room types, rate plans,
  company accounts, branches, outlets, taxes, products (SKU), stock items (SKU), stores, suppliers, cost centres, venues, pay items, shifts,
  leave types, assets, facilities, membership plans, tenants and returnables;
- the next in a run: terminals (`T02`), rooms by floor (`101`, `102`… on floor 1; `G01`… on the ground floor) and ledger accounts
  (ten after the highest under the same heading, or of the same type).
A typed code is still accepted and kept. The forms show "Automatic" in the field. Shared helper: `Osampim.Shared.Codes`; tests `CodesTests` (3).

## Sprint 5.6 — Day use, crates and the tax worksheet — version 0.24.0 (added 9 Dec 2026)

- **Day use** (Front desk → Day use): rooms sold by the hour from packages ("Short rest (3 hours)" at one price, taxes included, for any room
  or one room type). The guest pays on the way in (cash, mobile money, card, transfer); the room is occupied with a countdown until
  "Guest has left", then it is dirty and on the cleaning list. Extensions add time from the end of the paid time (or from now when overdue).
  A sale can be cancelled while its business day is open. No booking or folio is made: the money joins the day's front-office ledger at the
  night audit (room revenue with the tax inside, and the payment by method) and the cashier report ("Day use"). Rooms that are dirty, out of
  order or given to a booking arriving today are not offered. Permissions: `frontdesk.checkin` sells and extends, `frontdesk.checkout` ends,
  `frontdesk.folio.adjust` cancels, `frontdesk.rates.manage` sets up packages. Occupancy and ADR are for overnight stays and do not count day use.
- **Crates and empties** (Inventory → Crates & empties): returnables a supplier lends against a deposit (crates, kegs, cylinders). Record what
  came in full, what went back empty and what was broken or lost, with the deposit paid or refunded each time. Per supplier: how many are here,
  the deposit sitting with the supplier, and whether that matches the deposit on what is here. A register beside the stock ledger: it posts no
  journals (deposits are entered in Accounts as usual). `inventory.receive` records, `inventory.manage` sets up and takes entries back.
- **Tax return** (Accounts → Tax return): for a month, each tax account's opening balance, what was charged, what was paid over or reversed
  and the closing balance; input taxes to claim; the month's income; Excel, CSV and print. Payroll's SSNIT and PAYE schedules were already
  exported from People → Payroll.
- **GRA receipt layout** (0.24.1): whenever E-VAT is on (`gra.evat.mode` not `off`) bills print in the layout GRA expects: items in columns
  (item, quantity, rate, amount), each tax with its rate and the total tax, the total, then "EVAT RECEIPT INFORMATION" (SDC ID, receipt no,
  internal data, signature, MRC, GRA's date and time, line item count) with the QR code, then paid by / tendered / change. The same on thermal
  printers. The extra fields are read from GRA's stored answer; the cashier's name is on the receipt. With E-VAT off the receipt is unchanged and says nothing about GRA.
  A receipt GRA has not signed yet also says nothing, unless `gra.evat.show_pending` (Settings → System → Business rules) is Yes.
- Database: `inventory.returnable_containers`, `inventory.container_movements`, `frontdesk.day_use_packages`, `frontdesk.day_use_stays`,
  `frontdesk.day_use_charges`. Tests: `ShortStayTests` (6); smoke: `scripts/smoke-shortstay.py` (runs after onboarding).

## Security audit — version 0.23.1 (added 9 Dec 2026)

Fixed:
- **Set-up wizard claimable from a web page** on the server PC (it trusts the PC itself, and the API accepts any origin): posts whose
  `Origin` is another site, or that a browser marks `Sec-Fetch-Site: cross-site`, are refused; a request relayed by a proxy on the PC
  no longer counts as "on the server itself".
- **Local privilege escalation through `C:\Osampim`**: folders under C:\ let every signed-in user change them, and the server, the
  database and updates run as services from there. The installer now sets Administrators/SYSTEM full control, Users read and run;
  `Data`, `Backups`, `Server\logs` and `Server\updates` are Administrators/SYSTEM only (NETWORK SERVICE keeps the database folder).
- **T01's device key was written to the log**: no longer logged; devices join through Settings → Terminals.
- **Refresh tokens**: an exchanged token used again more than 60 s later ends every session of that account (stolen-token
  detection); a session on a till that was switched off or removed, or a locked account, can no longer be refreshed. The web app
  shares the newest token across tabs so this never fires by accident.
- **Sign-in told strangers which accounts exist** ("disabled", "locked" before the password, and quicker answers for unknown names):
  "disabled" only after the right password, a neutral "too many tries", and the same hashing time for unknown names.
- **Uploads**: maintenance photos and vendor documents take their type from the file itself (JPEG/PNG/GIF/WebP; PDF; otherwise a
  plain download), so an SVG or HTML file cannot run scripts when opened.
- **Live updates**: a user could subscribe to any outlet's events; now only outlets in their own branch (or company).
- **Delete any item**: refused without a company, and across branches for staff tied to one branch.
- Custom field values are also filtered by company; `/terminals/bootstrap` and `/auth/terminal-users` are rate limited;
  Swagger is off unless switched on; discovery answers only private, link-local and loopback addresses; every response sends
  `X-Content-Type-Options: nosniff`, `Referrer-Policy: same-origin` and, outside the guest pages, `X-Frame-Options: SAMEORIGIN`.
- Tests: `SecurityTests` (5); the onboarding smoke checks the cross-site refusal and the headers.

Checked and sound: portal and stay tokens (128-bit, expire), payment callbacks verified with the provider (Paystack HMAC),
webhooks only to public addresses, parameterised SQL, device keys (128-bit, stored hashed), idempotency keys bound to user and
route, printouts escape names, permission checks on every staff endpoint, update downloads checked against their SHA-256.

Left as they are (noted): ZKTeco clocks are known by serial number only (keep them on the property network); the update manifest
is trusted over https from GitHub (no separate signature); the desktop app has no content security policy; the API allows any
origin on the LAN (sign-in uses bearer tokens, not cookies, so other sites cannot act as a user).

## Sprint 5.5 — Facilities and clean-up (added 9 Dec 2026)

Asked for by the owner: memberships are often for one facility (people who only use the gym, and are not hotel guests), and the sample
data a new install starts with must be removable.

### Memberships by facility
- `Facility` (gym, pool, spa…): code, name, day pass on/off and price, open/closed, staff who work there (`FacilityStaff`).
- `MembershipPlan.FacilityIds`: the facilities a plan covers; none listed = all (so existing plans keep working).
- Check-in names the facility (`facilityId`); a plan that does not cover it is refused ("The Gym monthly plan does not include the
  Swimming pool (only Gym)."). Visits record `FacilityId`. When facilities exist the desk must say which one.
- `DayPass`: one visit to one facility on one day for a non-member, paid at the desk (Dr money account, Cr membership fees 4080), printed
  with a QR code and scanned at the door like a card; used once; a manager can cancel an unused one (reversed in the books).
- Facility staff: someone put at facilities checks people in and sells passes only there. New system role **Facility Attendant**
  (`memberships.checkin`, new `memberships.daypass`, self-service); they land on the facility desk and see nothing else.
- Web: Memberships → Facilities; the plan editor's "Covers"; the Check-in page is now the **Facility desk** (facility choice, member or pass
  result, Sell a day pass, today's passes).
- Migrations `20261221090000_FacilityAccess`, `20261221090100_FacilitiesDayPasses` (memberships schema).

### Deleting set-up
- `DELETE /api/items/{kind}/{id}` for product, category, room type, room, outlet, till, table, dining area, membership plan, facility.
  Uses are found by column name in every module's tables; anything used (sold, booked, stocked, visited) is switched off instead and the
  answer says where. The item's own settings (prices, modifier links, recipes, rate prices, room blocks, QR codes, staff lists) go with
  it; a linked stock item or stock location stays, unlinked. Deleted items are kept hidden for the audit trail with their code freed, so
  the same code can be used again.
- Delete buttons in the edit dialogs: products, categories, room types, rooms, outlets, terminals, membership plans, facilities.
- Permission strings may list alternatives (`a|b`) in the web app.

### Fixes
- EF warnings "row limiting operator without OrderBy" and "First without OrderBy and filter": background jobs (overdue tasks, gateway
  refunds, stale guest requests), guest matching, membership-number search and the single-row company/licence reads now order their rows.

## Sprint 5.4 — Simpler set-up (added 9 Dec 2026)

Asked for by the owner after 5.3: fewer steps to install the server and connect tills, no default password, updates from inside the app.

### Backend
- `Osampim.Infrastructure.Onboarding`: `SetupGate` (the wizard is open on the server PC itself; from elsewhere it needs the set-up code
  written to `setup-code.txt` and the log), `SetupRules`, `JoinRequestStore` (requests in memory for 30 minutes; the device makes its own
  key and only its hash is kept), `Discovery` (UDP 5001 probe and answer), `UpdateMath` (versions, feed checks: https on allowed hosts,
  SHA-256).
- No built-in admin: `Seed:AdminPassword` is empty by default (development, CI and scripted cloud installs still set it). `/api/setup`
  names the business and property and creates the Super Administrator.
- `/api/terminals/join` (anonymous, own rate limit), `/join/{id}/status`, `/join-requests` with approve (new till numbered T01, T02…, or
  replacing an existing till's device) and decline (`org.terminals.manage`); managers are told in the inbox.
- `DiscoveryResponder` answers the desktop app's broadcast (business name, server id, web port, version); off in cloud mode.
- `UpdateService`: daily check of the release feed (`update.json`, set at build time with `-p:UpdateFeed=…`, or `Updates:FeedUrl`),
  owners told once per version; install = download, checksum, backup, then the setup program run silently as a one-off Windows task.
  `/api/system/update`, `/update/check`, `/update/install` (`system.update`); `/api/system/addresses` for the QR code.
- `Osampim.Api.exe migrate` updates the database and exits (the installer runs it before starting the service); a Windows service now
  works from its own folder (logs beside the program). Server version 0.23.0 (was a fixed 0.1.0).

### Installer
- `deploy/windows-installer/osampim.iss` (Inno Setup) with PostgreSQL 16 binaries: services `OsampimDb` (own port, from 5433) and
  `OsampimPos`, firewall TCP 5000 and UDP 5001, nightly backups, then opens the wizard. Upgrades keep settings and data; uninstall keeps the
  data. `install-server.ps1` gained `-SkipCopy -BundledPostgres -LogFile`; the zip package and external PostgreSQL still work.
- CI job "Windows installer": builds it, installs it on a clean Windows runner, runs the wizard, signs in, checks discovery, upgrades over
  itself; on a `v*` tag publishes the GitHub release with `update.json`.

### Frontend
- `/setup` wizard; sign-in sends a new server there.
- "Connect this device": the desktop app lists the servers it finds; the device asks to join and shows a four-letter code until approved.
  "I have a device key" keeps the old way. Desktop tills find the server again after it changes address.
- Settings → Terminals: "Waiting to join" with Approve/Decline, and "Connect a device" (QR code of this server's address).
- Settings → System → Updates. Desktop app 0.3.0 (`discover_servers`), web 0.23.0.

### Notes
- Releases must be downloadable without signing in for the Update button: with a private repository, publish releases from a public one
  (or another https host in `Updates:AllowedHosts`).
- Existing installs keep their accounts (the wizard never opens) and their external PostgreSQL; the Hotel Owner role on existing installs
  needs `system.update` added under Settings → Roles (Super Administrator has it).

## Sprint 5.3 — Hardware and integrations (added 9 Dec 2026)

Decisions: room locks through the lock vendor's own encoder program, run by the desktop app (keys tracked and voided at check-out); ZKTeco network push for time clocks (file import stays); rules are built by managers in the app (when–if–then, covering notification rules); UPS monitoring not needed (dropped).

### Backend
- New **Devices** module (schema `devices`, migration `20261217100000_Initial`): ZKTeco ADMS push on `/iclock` (handshake, punch logs, commands, results) — new clocks wait to be accepted, may be locked to their address, at most 20 waiting, rate-limited; punches kept once and matched by clock number; staff get clock numbers (the digits of their staff number when free) and are sent to the clocks of their branch, leavers removed; offline clocks reported once per outage. **Room keys** per stay: recorded from the encoder or by hand (at most 8 working, no card in two rooms), returned / lost / voided, expired at check-out and room move, flagged when an extension outruns them.
- New **Automation** module (schema `automation`, migration `20261217110000_Initial`): the **inbox** (`IInbox` in Shared; pushed live), managers' **rules** on 12 triggers (sales, tills, bookings, check-outs, guest issues, online payments, coupons, clocks offline, lost keys) with conditions, quiet time and actions — inbox notice, SMS/e-mail/WhatsApp (through the guest-messaging services), follow-up task (overdue flagged once); a try-it check that sends nothing; run history; each event acts once. **Custom fields** on guests, staff, products, suppliers, rooms and members (text, number, date, choice, yes/no), values under the record's own permissions.
- HR: `IStaffClock` — clock punches become clock-ins and clock-outs at the clock's time with the usual lateness and overtime. FrontDesk: `IStayKeys`, event `StayRoomReleased`. Identity: roles and active users for rules. Organisation: till hardware settings (migration `20261217130000_TerminalHardware`). Catalogue: products sold by weight (migration `20261217120000_SoldByWeight`).
- Permissions `devices.manage` (HR Manager, who now also gets `org.view` to reach Settings), `devices.keys` (Receptionist), `automation.manage`; licence features `devices` (Hotel plan up) and `automation` (Group plan up). The CI licence was re-signed with both.
- Desktop app 0.2.0: serial ports for scales and pole displays, the lock-encoder bridge (configured on the PC only; checked values; no shell), the customer display window.
- Tests: the clock protocol (punch lines, options, commands, results, clock numbers, offline reports), keys, till hardware settings, rule conditions, templates, event keys, rule checks, custom field values, licence — 203 passing; encoder argument filling tested in Rust. CI smoke `scripts/smoke-hardware.py` (after the insights smoke) plays a time clock end to end, cuts and closes keys through a check-out, and checks a rule's notice and task.

### Frontend
- Settings → **Devices** (clocks to accept and name, staff clock numbers, sending staff to the clocks, the day's punches), **Rules** (builder with conditions, people and roles, message wording with the event's values, quiet time, try it, history), **Custom fields**; Settings → Terminals → **Other hardware** (label printer, scale, pole display, customer screen, lock encoder; lists the PC's serial ports).
- Front desk → **Room keys** (in-house rooms, cut keys through the encoder or record them, handed back / lost, the key log).
- The **inbox bell** at the top with live notices, and `/inbox` with tasks and notices; **"Other details"** on guests, staff, products, suppliers, rooms and members.
- Sell: products **sold by weight** open a weighing dialog (scale or typed weight); the **customer screen** (`/display`) and the pole display follow the order and show the change. Catalogue → **Labels** (name, price, barcode; ZPL or TSPL).

### Notes
- CI: `ci-workflow.yml` adds `DevicesDbContext` and `AutomationDbContext`; copy it to `.github/workflows/ci.yml`. Their workers stay on in CI.
- Rebuild and reinstall the desktop app on tills that use scales, pole displays, customer screens or the lock encoder.

## Sprint 5.2 — Insights (added 9 Dec 2026)

Decisions: the AI service is optional for both the assistant and invoice scanning (built-in answers without it); room price suggestions are applied by a manager, never automatically.

### Backend
- New **Intelligence** module (schema `intelligence`, migration `20261216100000_Initial`) and permissions `intelligence.view`, `intelligence.flags`, `intelligence.manage` (GM and Owner all; Accountant and Restaurant Manager view and flags). Licence feature `intelligence` (Group and Enterprise plans).
- New contracts: FrontDesk `IRateOutlook` (rooms sold, blocked and the nightly rack rate per room type, past or future; the usual rate without applied suggestions; setting a one-night rate), Sales `IStaffActivitySource`, Inventory `IStockOutlook`, Procurement `IOpenOrders`.
- **Forecasts:** takings and outlet sales for 14 days (same-weekday average of 8 weeks × the recent trend, with a range); room occupancy for 30 nights (what is booked plus part of the gap to the usual level for that weekday, more of it the further out); what to reorder (stock that will not last the 3-day delivery or is below its reorder level, up to the maximum level or two weeks' use, counting orders on the way).
- **Room prices:** +5/10/15/20% as nights reach 70/80/90/95% expected, −10%/−5% close in when quiet, capped (default 20%) and rounded; measured from the usual rate, so applied suggestions do not compound and "back to normal" is suggested when demand returns. Applying sets a one-night rate (and tells the channels).
- **Till flags:** each person's day against colleagues with 5+ bills: voids, discounts and comps well above them, repeated refunds, short tills, mobile money recorded by hand; reviewed with a note (cleared or needs action).
- **Morning brief** per branch after the configured hour, e-mailed to the listed addresses; **assistant** reads the period and subjects from the question (yesterday, today, this/last week or month, the last N days; sales, outlets by name, rooms, events, memberships, refunds, voids, tills, staff) and answers from the figures, comparing with the period before.
- **AI service (optional):** Anthropic or OpenAI(-compatible), key sealed with AES-GCM from `Jwt:Key`, figures only (no guest names; staff names only if allowed), https only, 90 s timeout, falls back to the built-in answer.
- **Invoice scanning:** PDF/JPEG/PNG/WebP up to 8 MB checked by their bytes; read by the AI service, or from a PDF's own text (Flate streams, Tj/TJ) when there is none; supplier matched by name; a bill is made only from the checked draft with the accounts the person chose (or a new supplier), idempotently.
- Tests: forecast, occupancy, pricing tiers and caps, non-compounding targets, reorder, flags (with and without colleagues), question parsing, invoice text, PDF text plain and compressed, AI drafts, file types, key sealing, AI address rules, brief and answer wording — 188 passing. CI smoke `scripts/smoke-intelligence.py` (after the platform smoke) uses a stand-in AI service on the CI machine; the CI licence now includes insights.

### Frontend
- **Insights:** Assistant (ask in plain words, sample questions, answers marked AI or built-in, the morning brief and earlier ones), Forecasts (takings and outlet-sales charts with the next 14 days and their range, a table, 30 nights of rooms, what to reorder), Room prices (apply, other rate, dismiss; decided list), Till flags (review with a note), Scan invoices (upload or photograph; check the draft beside the invoice, choose accounts, make the bill).
- Settings → **AI**: service, model, key (shown as its last 4 characters), address, staff names, the brief and its e-mails and hour, the largest price change; test.

### Notes
- CI: `ci-workflow.yml` adds `IntelligenceDbContext` and `Intelligence__Worker=false`, `Intelligence__AllowLocalAi=true`; copy it to `.github/workflows/ci.yml`.

## Sprint 5.1 — Multi-branch, memberships, licences and the public API (added 9 Dec 2026)

Decisions: one group (company) per server, with any number of branches; separate companies use separate servers linked to one owners' hub (4.5). "Subscriptions" means both: Osampim licences sold to hotels, and memberships hotels sell to their guests.

### Backend
- **Group report**: `GET /api/reports/group` sums every branch's day figures (the same `ISiteMetricsSource` figures the cloud hub uses) for up to 92 days, with occupancy, ADR, RevPAR and takings worked out from the sums, per-day takings by branch, breakdowns and CSV; past days are cached for 10 minutes. Branch users see only their branch.
- **Stock between branches**: a transfer can go to another branch's store (`transfers.to_branch_id`, migration `20261214100000_BranchTransfers`, back-filled). The sending branch approves and issues (`BranchOut`), the receiving branch books it in (`BranchIn`); both sides see it. Accounting posts both through the new account **1240 Goods in transit between branches**, so stock in a van is on the balance sheet and nets to zero once received.
- **Licences** (new Platform module, schema `platform`, migration `20261214110000_Initial`): ECDSA P-256 signed licences checked offline; plans with branch/user/till limits and modules; 30-day trial; grace days then the Starter modules. `LicenceGate` answers 402 to changes in modules outside the licence (reads, selling, stock, reports and guests' check-out and payments are never blocked); limits are checked when adding branches, users and tills. `issue-licence` command for Osampim.
- **White label**: product name, short name, logo (PNG/JPEG/WebP, magic-byte checked, ≤256 KB), brand colour, support contacts, "Powered by"; public `GET /api/branding` and logo.
- **Public API v1** (`/api/v1`): keys `osp_…` (SHA-256 kept, prefix lookup, fixed-time compare, expiry, revoke, last used) with scopes; me, outlets and menus, room types, availability, booking and viewing reservations, member standing, daily figures; rate limit per key.
- **Webhooks**: reservation changed, bill paid/refunded, online payment received, membership changed/paid; queued deliveries signed `t=…,v1=HMAC-SHA256`, retried 1 min → 6 h, switched off after 20 failures in a row; addresses must be public https (resolved addresses checked at connect time).
- **Memberships** (new module, schema `memberships`, migration `20261214120000_Initial`): plans (1/3/6/12 months, joining fee, visits per period, benefits), members linked to the shared guest record with an 8-character card code, period invoices, payments at the desk (Dr cash/bank/MoMo, Cr **4080 Membership fees**) or through the gateway (purpose `Membership`, recorded by itself once confirmed), the door (card or number; pending/lapsed/cancelled/no visits left refused; repeat scans within 2 minutes are one visit), hourly renewals (invoice and one SMS/e-mail reminder with a payment link before the period ends; past due, then lapsed after the grace days), webhooks and figures for the group report.
- Permissions: `memberships.view/manage/checkin` (Receptionist all three, Accountant view), `system.licence.manage`, `system.branding.manage`, `system.api.manage` (Owner).
- Tests: licence signing, tampering, foreign keys, trial/active/grace/expired, limits, feature routes, plans; API keys, webhook signatures, back-off, address rules; logo checks; transit account; membership periods, standing, renewals, the door, card codes — 172 passing. CI smoke `scripts/smoke-platform.py` runs after the cloud smoke.

### Frontend
- Reports → **All branches**: takings, outlet sales, rooms, events and memberships per branch with totals, daily takings by branch, outlets, CSV/Excel/print.
- Inventory → Transfers: within this branch / from another branch / to another branch, other branches' stores by branch name, "Between branches" badge.
- **Memberships**: members (figures, search, status filter, sign-up), member page (invoices with take payment by hand, MoMo prompt or payment QR; payments; visits; print card with QR; renew/rejoin; edit; cancel), check-in screen for a card scanner, plans.
- Settings → **Licence** (status, limits against use, modules, install), **Branding** (name, colour, logo, support, Powered by), **API & webhooks** (keys shown once, scopes, revoke; webhooks with events, test, deliveries and retry). Licence banner during the last 14 trial days, the last 30 licence days, grace and after.
- Branding drives the browser title, favicon, sign-in page, menu, printouts' footer and "Powered by" on receipts.

### Notes
- CI: `ci-workflow.yml` adds `PlatformDbContext` and `MembershipsDbContext` and runs with `Platform__AllowLocalWebhooks=true`, `Platform__Worker=false`, `Memberships__Worker=false`; copy it to `.github/workflows/ci.yml`. The smoke installs a CI licence signed with the vendor key (group plan, 1 branch, no memberships) at the end to check 402s.
- The vendor private key is kept outside the repository.
