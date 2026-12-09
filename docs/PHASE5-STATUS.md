# Phase 5 — Enterprise and intelligence: status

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
