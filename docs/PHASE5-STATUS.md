# Phase 5 — Enterprise and intelligence: status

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
