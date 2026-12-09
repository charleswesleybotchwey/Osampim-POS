# Phase 4 — Digital expansion: status

## Sprint 4.5 — Cloud management (added 9 Dec 2026)

### Backend
- New `Cloud` module (schema `cloud`, migration `20261213100000_Initial`): on the hub (`Deployment:Mode = Cloud`) properties (`sites`, key hash only), daily snapshots, alerts; on a property, its link to the hub (`hub_links`).
- `ISiteMetricsSource` (Shared) implemented by Sales, FrontDesk, Payments, Maintenance, HR, Events, Organisation (terminals) and Portal: each reports its own figures for a business day and live "now" figures, filtering by company and branch itself (no user).
- Property side: link with the hub's address and site key (checked with the hub; https only except this machine), then every 5 minutes a heartbeat (version, backups, live figures, background backlog) and today's and yesterday's figures, plus the last 30 days once, 7 at a time. Errors are kept on the link and shown in Settings → Cloud.
- Hub side: site keys (`osk_…`, SHA-256 stored, fixed-time compare), ingest with limits, owners' overview and property pages (occupancy, ADR, RevPAR, average bill and total takings worked out from sums), alerts opened, updated and cleared automatically (offline, backups failed/stale, no or failing off-site copy, sync failures, background backlog, unrecorded gateway money, overdue maintenance, short tills, heavy voids), acknowledging, new keys, cutting off. Permissions `cloud.view`, `cloud.manage`.
- Off-site backups: each nightly dump is encrypted (AES-256-GCM in 1 MiB chunks, PBKDF2-SHA256 key from `Backups:EncryptionPassphrase`; tampering, truncation and wrong passphrases detected) and copied to a folder or S3-compatible storage (SigV4 signing written here), with pruning that always keeps the newest 3; never sent unencrypted. `decrypt-backup` command; `test-offsite` endpoint; status on the backups page and in the heartbeat.
- Tests: keys, hub address rules, backfill, derived figures, alert rules, occupancy rule, encryption round trips and tamper/truncation/wrong-passphrase cases, the AWS SigV4 example signature, S3 list parsing and pruning, off-site settings — 154 passing. CI smoke `scripts/smoke-cloud.py` (this server as hub and linked property; folder off-site with a test file) runs after the portals smoke.

### Frontend
- **All properties** (on the hub only): overview with takings, outlet sales, rooms sold, till variance, 14-day takings chart, needs-attention list and a row per property (online state, figures, 14-day spark, backup state); property page with takings and occupancy charts, sales by outlet and payment method, live state, backups, alerts and figures by day; alerts; properties (add with key shown once, rename, new key, cut off).
- Settings → Cloud: link to the hub, status, send now, stop. Settings → System: off-site copy status and Test.

### Notes
- CI: `ci-workflow.yml` adds `CloudDbContext` and runs with `Deployment__Mode=Cloud`, `Cloud__Worker=false` and a folder off-site destination; copy it to `.github/workflows/ci.yml`.
- Cloud server (Option 4): `.env` gains `BACKUP_PASSPHRASE`, `OFFSITE_*`, `DEPLOYMENT_MODE=Cloud` on new installs; `restore.sh` takes `.osenc` files. Windows installer generates and keeps a backup passphrase and keeps `Backups.Offsite`.

## Sprint 4.4 — Guest and staff portals (added 9 Dec 2026)

### Backend
- Front desk: `stays.portal_token` (migration `20261212110000_GuestPortal`) made at check-in; `stay_requests` (migration `20261212111000_StayRequests`). `IGuestStays` in FrontDesk.Contracts serves the guest's stay: bill, requests, Do Not Disturb, payment. Cleaning, towels, amenities and turndown open (or add to) the room's housekeeping task; a fault raises `GuestIssueReported` and Maintenance opens a High ticket for the room; the rest go to the desk's request board (live `guest.request`). The link can be shown, sent (CRM message queue) or replaced; `frontdesk.stay_link_on_checkin` sends it at check-in.
- Payments: purpose `GuestFolio` — the guest pays the balance from their page; the payment is posted to the folio when the gateway confirms it, once, from the page or the callback.
- Portal: site fields Wi-Fi, check-out time and room-service outlet, `guest_requests.stay_id` (migration `20261212120000_StayPortal`), hotel guide `guide_entries` (migration `20261212121000_GuideEntries`); room-service orders land in the outlet's guest orders through a hidden request point (never a public code) and are accepted at the till like QR orders.
- HR: notices with read/acknowledge tracking, shift swaps and covers (colleague agrees, roster manager approves, the roster is re-checked and changed for both), details changes approved into the employee record (migration `20261212100000_StaffPortal`); permission `hr.announcements.manage` (HR Manager).
- Tests: stay links, request routing and checks, ticket titles, guide entries, swap rules, details changes — 142 passing. CI smoke `scripts/smoke-portals.py` runs after the payments smoke.

### Frontend
- Guest stay page `/stay/{token}` (guest.html): room and dates, Do Not Disturb, Wi-Fi with copy, call/WhatsApp the desk, ten request types with live status and cancel, room service menu and cart, the bill with pay-now (mobile money or card), the hotel guide.
- Front desk: Guest requests board (on it / done / decline with a reason); Guest link in the folio (QR, copy, send, replace).
- Online: Wi-Fi, check-out time and room-service outlet on the site page; Hotel guide editor.
- HR: My work shows the notice board, shift swaps and details changes; HR → Notices (readers) and Staff requests (swap and details approvals).

### Notes
- Public paths gain `/stay/*` (DEPLOYMENT.md). Payslips, shifts and leave were already on My work (Sprint 3.3).

## Sprint 4.3 — Payment gateways and GRA E-VAT (added 9 Dec 2026)

### Backend
- New `Payments` module (schema `payments`, migration `20261211120000_Initial`) and `Payments.Contracts` (`IGatewayCharges`, `IFiscalReceipts`, `GatewayChargeSucceeded`): gateway charges, refunds, callback log, payouts and the E-VAT queue.
- Gateways behind one interface, chosen in configuration: **Paystack** (mobile money `POST /charge` for mtn/vod/atl with one-time codes when asked, card and mobile money page via `/transaction/initialize`, verification `GET /transaction/verify`, refunds `POST /refund` with status follow-up, HMAC-SHA512 signed callbacks), **Hubtel** (Receive Money for mtn-gh/vodafone-gh/tigo-gh, Online Checkout page, transaction-status API; unsigned callbacks only trigger a check; refunds by hand) and a **simulator** for training and CI.
- A charge is Succeeded only from the provider's answer, and success raises `GatewayChargeSucceeded` once. A charge pays one thing: the bill, deposit or folio it was started for, for its exact amount, claimed once by the payment that records it (released if that payment cannot be saved). One waiting prompt per phone and bill; amounts the provider reports differently from ours are refused.
- Sales: `payments.gateway_charge_id`, `refunds.gateway_charge_id` (migration `20261211130000_GatewayPayments`); verified payments need no typed reference and note "Verified with …"; refunds and reversals go back through the gateway first. `payments.require_gateway_momo` with the new `payments.manual_verify` permission controls hand-recorded mobile money ("Verified by hand"). Gateway payments post to `pay.Gateway`. Receipts carry the GRA stamp (`IFiscalReceipts`; `ISalesDocuments` in Sales.Contracts gives bills and refunds with lines and taxes).
- Front desk: `reservation_deposits.gateway_charge_id`, `folio_postings.gateway_charge_id` (migration `20261211131000_GatewayPayments`); deposits and folio payments through the gateway, refunds back through it, gateway folio payments cannot be reversed (transfer or refund instead); the night-audit ledger reports them as `Gateway`.
- Booking site: guests pay the deposit on their own page (mobile money prompt with code, or the card page); the deposit is applied when the gateway confirms it — from the page, the callback or the background check — and the booking confirms. Holds are not released while a payment is in flight; a deposit arriving after a booking lapsed is still recorded for the desk to rebook or refund.
- Accounting: 1050 Payment gateway clearing (`pay.Gateway`) and 6170 Payment processing fees (`gateway_fees`), added to existing charts on start-up. Payouts post Dr bank / Dr fees / Cr 1050; a different amount received is taken as fees.
- GRA E-VAT: every closed bill and refund is queued and signed (mode off / simulate / staging / live), with levy slots and VAT codes from settings; refunds go with flag REFUND and the original number; unmapped tax codes stop signing with a message; retries with back-off; requests and answers kept. Receipts print the SDC id, receipt number, signature and QR (browser and ESC/POS, the QR drawn by the printer).
- Background: the payments worker checks waiting charges and refunds and sends invoices every 10 s (`Payments:Worker=false` to switch off).
- Tests: phones and networks, provider names, amounts in pesewas, Paystack signatures, status mapping, the charge state rules, claiming, refundable amounts, the simulator, redirects, start permissions, levy map, GRA invoice and refund bodies, reading GRA's answer, the training stamp, retry back-off — 135 passing.
- CI smoke (`scripts/smoke-payments.py`, after the portal smoke, simulated gateway and stamp): declined and approved prompts, wrong amount/used/failed charges refused, hand-recorded MoMo refused for a cashier and a receptionist, GRA stamp on the receipt and the JSON sent, refund back to the wallet and its REFUND invoice, guest deposit with one-time code and through the card page, desk deposit and part refund, unrecorded money sent back, callbacks only checking, payout journal (1020/6170/1050), sales journal on 1050, trial balance.

### Frontend
- POS tender: Mobile Money sends a prompt (number, network guessed from the prefix), waits for the gateway with live status, takes a one-time code when asked, and adds the verified payment; Card can show the gateway's payment QR. Money already paid for the bill is offered to use. "Record by hand" stays for users allowed to. Refunds offer "back through the gateway" for gateway payments.
- Front desk: the same prompt for booking deposits and folio payments; refunds back through the gateway.
- Guest booking page: pay the deposit now by mobile money or card; the page waits for the gateway and shows the confirmation.
- **Payments** area: overview, gateway payments (filters, check, send back money not recorded), refunds (mark hand refunds done), payouts (preview, post to the bank), GRA E-VAT (status, request/answer, send again), callback log. Receipts show the GRA stamp; the till waits a moment for it before printing.

### Notes
- CI: `ci-workflow.yml` adds `PaymentsDbContext` and runs the smoke with `Payments__Provider=Simulated`, `Payments__Worker=false`; copy it to `.github/workflows/ci.yml`.
- Gateway keys, callbacks, GRA set-up and the staging-first rule: DEPLOYMENT.md. Existing roles do not get `payments.*`; add them in Settings → Roles.
- Follow-up fixes (0.17.1): event deposits/payments and company (city-ledger) invoices can be paid through the gateway too (`events.event_payments.gateway_charge_id`, migration `20261211133000_GatewayPayments`; `frontdesk.invoice_payments.gateway_charge_id`, migration `20261211132000_InvoiceGateway`), with event refunds back through the gateway; and a payment reversed after a bill closed now takes the sales journal back (dated today) and posts it again as the bill stands — at once if it is still paid, otherwise when it closes again (`OrderPaymentReversed`). Smoke covers both.

## Sprint 4.2 — Online booking, QR ordering, channel manager (added 9 Dec 2026)

### Backend
- New `Portal` module (schema `portal`, migration `20261210130000_Initial`): booking site per branch, uploaded pictures, QR codes, guest requests, online bookings, enquiries, channel connections, code mappings, webhook queue and inbound log.
- Booking site: room search with nightly prices, taxes and deposit on rate plans marked **Sell online** (`frontdesk.rate_plans.is_online`, room-type `photos`; migration `20261210120000_OnlineSelling`); bookings go through the front desk's own pricing, availability lock and deposit rules as Website reservations (`IOnlineReservations` in FrontDesk.Contracts). No deposit → confirmed; otherwise held until the deposit (site hours, never past 18:00 the day before arrival); the desk takes the deposit as usual and the booking confirms; unpaid holds are released automatically or by staff. The guest gets a private link (view, cancel inside the free window) and e-mail/SMS messages (received, confirmed, cancelled, released) through CRM's queue (`ITransactionalMessages`). Enquiries for events and groups.
- QR ordering: codes per table (from the floor plan) or pick-up counter; the public menu (`IMenuReader` in Catalogue.Contracts) with options and sold-out items; guests order, call a waiter or ask for the bill; nothing reaches the kitchen until staff accept it on the till, which puts it on the table's bill through the normal order rules and sends it (`IOrderIntake` in Sales.Contracts). Requests unanswered for 3 hours close themselves.
- Channel manager: per-connection API key (hash stored) for products, availability/rates and bookings (new/modify/cancel, idempotent by reference, channel prices kept, overbookings flagged not refused); signed webhooks for availability changes (merged while waiting) and bookings made elsewhere, with retries. Reservations raise `ReservationChanged`/`InventoryChanged`.
- Public endpoints rate-limited per address with trap fields; tokens are 128-bit.
- Fix: a bill discount or price level given by a supervisor no longer blocks a waiter adding items to that bill.
- Tests: stay and guest checks, guest matching, channel amounts, channel sources, holds, API keys, webhook signatures, cart pricing and option limits, push ranges/backoff, code resolution, ARI building, picture sniffing, booking state and messages — 117 passing.
- CI smoke (`scripts/smoke-portal.py`, after the CRM smoke): pictures, photos and Sell online, site set-up, search, booking with guest link and e-mail, deposit at the desk confirming it, same-guest matching, guest cancellation, staff release, enquiries, QR menu, orders/calls/accept/decline/pick-up/rotation, and a channel manager against a local webhook receiver (key, products, ARI with mappings, OTA new/modify/resend/cancel, logs, signed webhooks, key rotation).

### Frontend
- Guests' pages (separate light page `guest.html`, no staff code, no offline cache): booking site `/book` (cover, dates and party, rooms with photos and rates, details and terms, enquiries), the guest's booking `/book/b/{token}` (deposit to pay with reference, status, cancel), QR menu `/m/{token}` (menu by category, options, cart, call waiter, bill, live status of what was sent). The hotel's colour is applied throughout.
- **Online** area: overview with set-up checklist and the booking link/QR, online bookings (release, guest link, open the reservation), enquiries, QR codes (make, pick-up, rotate, print A4 table cards), channel manager (connect, key shown once, codes, activity, test, push), booking site settings.
- POS: table QR requests with a badge and sound; accept onto the bill (choose among the table's bills), decline with a reason, done for calls.
- Front desk: room-type photos, "Sell online" on rate plans. Catalogue: product pictures (shown on the QR menu).

### Notes
- CI: `ci-workflow.yml` adds `PortalDbContext` and runs the smoke with `Portal__Worker=false`; copy it to `.github/workflows/ci.yml`.
- Making the site reachable from the internet and the paths to expose: DEPLOYMENT.md. Payment is by MoMo/bank transfer to the hotel and recorded at the desk until gateways arrive in 4.3.
- Existing roles do not get the new `portal.*` permissions automatically; add them in Settings → Roles.

## Sprint 4.1 — CRM & loyalty (added 8 Dec 2026)

### Backend
- New `Crm` module (schema `crm`, migration `20261209120000_Initial`) and `Crm.Contracts` (`CustomerActivity` and `CouponRedeemed` events, `ICoupons`, `ILoyaltyWallet`).
- One guest profile across departments: the front desk keeps the guest record (`IGuestDirectory` in FrontDesk.Contracts — search by any phone format, duplicate matching, VIP flag, bookings); CRM adds preferences, birthday and anniversary, notes, marketing consent per channel (with source and date), membership, tier and points. Floor staff see contacts masked.
- Visits and spend arrive as `CustomerActivity` from check-out (rooms, extras, outlet bills on the folio, fees), POS bills with a guest (refunds take their share back) and event invoices (`events.guest_id`, migration `20261209130000_GuestLink`).
- Loyalty: points per GH₵ (Settings `crm.loyalty.*`), tier multipliers, tiers by rolling 12-month spend (or fixed by a manager with a reason), VIP tiers flag the guest at the front desk, welcome points, expiry by lots (oldest first), manual adjustments. Points are a liability at their value: earning posts Dr 6160 / Cr 2330, expiry and refunds reverse it, paying with points at the POS (`Points` method) clears it through the sales journal.
- Vouchers (gift sold into a money account, promotional as a cost; partial use; cancel unused; unused balances expire to income or back off the cost) and coupons (percent/amount, cap, minimum bill, dates, total and per-guest limits, members only) — coupons set the bill discount on the POS (`orders.coupon_code`, migration `20261209130000_CrmCoupons`) without the discount right.
- Feedback: compliments, complaints, suggestions and surveys from any department, FB- numbers, response deadline for complaints, owner, resolution, optional goodwill voucher; dashboard by department with ratings.
- Messages: campaigns by SMS, WhatsApp or e-mail to a filtered audience (tier, members, recent or lapsed visits, spend, birthday month, preference) — only guests who consented to that channel, once each; birthday and anniversary greetings once a year while switched on; test sends; message log with retry; unsubscribe link in e-mails (public, rate-limited). Providers come from configuration (SMTP; HTTP gateways such as Arkesel or Hubtel for SMS and WhatsApp — see DEPLOYMENT.md); `crm.messaging.mode` = live / simulate / off.
- Hourly upkeep: expiry, tier moves, greetings; messages are sent every half minute.
- Tests: points and tier multipliers, refund share, tier choice, lot consumption, coupon rules and discounts, 29 February birthdays, consent/addresses, templates, audiences, voucher codes and masking — 101 passing. Static migration check for every module (`tools/check_migrations.py` locally).
- CI smoke (`scripts/smoke-crm.py`, after the statements smoke): tiers, profiles with duplicate check and masking, points from bills, coupons (once per guest), paying with points and giving them back, minimum to redeem, gift/promotional vouchers (used, refused, cancelled), refund taking points back, an event making the guest Gold and VIP at the front desk, the earlier check-out on its guest's profile, complaint with goodwill voucher, consent-only SMS campaign, birthday e-mail once, unsubscribe link — and the ledger reconciled: 2330 = points outstanding × point value, 2310 = active voucher balances.

### Frontend
- **Guests** area: guest list (search, tiers, members, sorting), guest 360° view (visits, spend, points, next tier, expiring points, history, points ledger, vouchers, feedback, messages, duplicates; edit, consent, enrol, membership card, points, tier), loyalty overview (tiers, best guests, birthdays and anniversaries, daily upkeep), vouchers & coupons (issue and print vouchers, cancel, coupons), feedback (log, follow up, resolve with goodwill voucher), messages (campaign editor with audience filters and placeholders, preview with reach, send/test/switch on, message log with retry, provider status).
- POS: guest on the bill (search or quick add with consent), coupon entry, paying with points or a voucher.
- Front desk: guest history, tier, points and preferences (and a birthday during the stay) on the booking and at check-in. Events: link the client to a guest profile.

### Notes
- CI: `ci-workflow.yml` now also checks and applies `EventsDbContext` (it was missed in 3.5) and `CrmDbContext`; copy it to `.github/workflows/ci.yml`.
- Set the loyalty rules under Settings → System (`crm.loyalty.*`), add tiers under Guests → Loyalty, and configure messaging providers before switching campaigns on.
- Known gap (from Phase 1), fixed in 0.17.1: reversing a payment on a bill after it closed now re-posts the sales journal.
