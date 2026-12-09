# Phase 4 — Digital expansion: status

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
- Known gap (from Phase 1): reversing a payment on a bill after it closed does not re-post the sales journal. Reverse points payments while the bill is open.
