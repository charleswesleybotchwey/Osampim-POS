# Phase 4 — Digital expansion: status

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
