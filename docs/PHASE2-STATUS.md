# Phase 2 — Hotel operations: status

## Sprint 2.1 — Rooms & reservations (added 7 Dec 2026)

### Backend
- New `FrontDesk` module (schema `frontdesk`, own migrations): room types (occupancy limits, amenities), rooms (floor, building, features, housekeeping state), room blocks (out of order / out of service), rate plans with prices per room type (night, weekend, extra adult, extra child), seasons (% change or fixed rate for one type), deposit %, free-cancellation window, late-cancellation %, no-show nights, minimum nights, bookable window, corporate-only plans; corporate accounts (TIN, credit limit, terms, default plan); guests (ID documents visible and editable only with frontdesk.checkin).
- Reservations: individual, group and corporate; several rooms each with their own type, plan, guests and optional room; nightly prices stored per night (staff overrides kept and permission-checked); deposits and refunds as rows; tentative → confirmed (also automatically when the required deposit is paid) → cancelled / no-show with fees from the plan; RES- numbering per branch.
- `StayMath` (pure, 4 tests): night price (weekend, seasons, supplements), cancellation and no-show fees, availability per room type and night.
- Overbooking prevention: availability is checked inside a transaction holding a per-branch PostgreSQL advisory lock (runs under the retrying execution strategy), so two clerks cannot both sell the last room. `frontdesk.allow_overbooking` (default false) lets a property oversell deliberately.
- Quote endpoint (prices, Tourism Levy + VAT per plan's inclusive/exclusive setting, deposit, shortages), availability, tape-chart calendar, reservation list with arrivals / departures / in-house views.
- Sample rooms and rack + B&B plans in Development (`Seed:SampleRooms`). New settings `frontdesk.weekend_days` and `frontdesk.allow_overbooking` are added to existing databases.
- CI: a module without migrations gets its Initial migration generated in CI and returned in the `ef-migrations` artifact; `scripts/smoke-frontdesk.py` books, takes a deposit, reads the calendar and cancels against the running API.

### Frontend
- **Front desk** area: room calendar (tape chart: rooms by type, free rooms per night, bookings from arrival afternoon to departure morning, lanes for unassigned bookings, out-of-order hatching, housekeeping dot, deposit-due marker, click a night to book), reservations list (upcoming, arrivals, departures, in house, all; search), booking editor (returning-guest search or new guest, rooms with type/plan/guests/room, live server quote with per-night prices editable by rate managers, taxes, deposit, shortage warnings), booking detail (assign rooms, confirm, deposit, refund, cancel with fee preview, no-show, printable A4 confirmation), setup pages for rooms (range creation, blocks, housekeeping), room types, rate plans (price grid, seasons, policies), corporate accounts and guests.

### Not yet (by plan)
- Guest ID numbers are access-controlled and masked, not encrypted at rest; encryption with managed keys is scheduled with the security hardening in Phase 5.

## Sprint 2.2 — Front desk & billing (added 7 Dec 2026)

### Backend
- Stays and folios: check-in of some or all rooms of a booking (ID recorded, clean free room, upgrade at the desk if the type has space), one folio per room, deposit carried to the folio, late check-in after an audit charges the missed night. Walk-ins are bookings of kind Walk-in checked in straight away.
- Folio postings (append-only): extras and fees (tax inclusive or added), payments (cash, MoMo, card, transfer; reference required except cash), refunds of credit balances, allowances, reversals pointing at the original, transfers between folios. Every posting carries the business date and who posted it.
- Room moves (old room becomes dirty), extensions (priced and availability-checked) and early departures; check-out charges nights to today, drops unused nights, needs a zero balance or bills the company.
- Business date per branch and night audit: auto no-show (setting `frontdesk.auto_no_show`), overstays rolled on at the last rate, room + tax posted per in-house room, audit pack with occupancy, ADR, RevPAR, revenue by type, receipts by method; stored as JSON, one per date (unique), run under the branch lock.
- City ledger: company invoices (INV-) from check-out with credit-limit check, payments, void (back to folios), balances and overdue per company.
- POS room charge: new `FrontDesk.Contracts` (`IRoomChargeDirectory`), `RoomCharge` payments carry the folio id (new column `sales.payments.folio_id`), validated at payment (in house, open folio, charges allowed, permission `sales.room_charge`), posted to the folio from `OrderClosed` by an idempotent handler; refunds of room-charged bills are refused at the POS.
- Front-office cash report by user, method and kind (folio, deposits, invoices).
- EF queries now split collections by default (removes the multiple-collection warning). Guid ids are marked as application-assigned, so a payment, line or movement added to an existing bill is inserted rather than mistaken for an update (this broke paying an open order).
- Migrations: FrontDesk `20261207180000_FrontOffice` (stays, folios, folio_postings, room_moves, business_days, night_audits, corporate_invoices + lines + payments; reservations.deposit_applied), Sales `20261207180000_RoomCharge`.
- Tests: `AuditMath` (statistics, due nights, overstay, overdue) — 34 passing. CI smoke runs walk-in → check-in → charge/reverse → POS room charge → night audit (and refusal of a second run) → payment → check-out, then a company stay billed to an invoice and paid, and the cashier report.

### Frontend
- Front office board (default front-desk page): in-house guests with balances, due-outs, arrivals today, walk-in button, audit-due warning.
- Check-in dialog from the booking (room picker per room, ID capture, room-charge switch); booking detail lists its stays and folios.
- Folio dialog: postings, charge, payment, refund, allowance, transfer, reverse a line, move room, change dates, check out (with bill-to-company), printable A4 guest bill.
- Night audit page (preview with blockers and warnings, run, history, audit pack on screen and printable), company accounts (balances vs credit limit, invoices, payments, void, printable invoice), front-office cash report.
- POS: "Charge to room" tender with in-house room search (hidden offline); receipts of room-charged bills print a guest signature line.

### Notes
- Existing databases keep their roles' permissions: add `sales.room_charge` to Cashier, Bartender, Receptionist and Restaurant Manager in Settings → Roles (new installations get it).
- Not yet: split folios by charge type (one folio per room for now), the accounting journal from the audit (Phase 3), housekeeping tasks on check-out (2.5).

## Sprint 2.3 — Restaurant & tables (added 7 Dec 2026)

### Backend
- Floor plans per outlet: dining areas and tables (name, seats, shape, position, size), saved as a whole with checks (names unique, tables with open bills cannot be removed, renamed tables carry their bills). Sample plans for the restaurant and bar in Development (`Seed:SampleTables`).
- Live table board: Free / Occupied / Bill / Dirty from the bills on each table, covers, total, seated time, waiter; tables marked for clearing when their last bill closes (`pos.tables_need_clearing`).
- Waiter sections (sales.tables.manage); bills keep their waiter; hand-over, move to another table, split (items or part quantities to a new bill or another bill, idempotent by the new bill id), merge (sources become Merged), pre-bill printed flag.
- Order types: dine-in on a table, takeaway, delivery (phone, address, rider, Pending → Dispatched → Delivered), room service (room number).
- Tips on payments (`payments.tip`, `orders.tip_total`): change on cash takes the tip into account, cash tips count in the drawer, room-charge tips go to the folio, reversals take the tip back; tips report by waiter and method.
- Stock-based availability: new `Inventory.Contracts` (`IStockAvailability`) — portions per product from recipes and stock at the outlet's location after other open bills; optional blocking (`pos.block_unavailable`, default off; offline replays never blocked).
- Migration `20261207190000_Restaurant` (sales: dining_areas, dining_tables, order service columns, payment tip).
- Tests: `TableMath` (state, delivery steps, split checks) and `StockAvailability.Portions` — 38 passing. CI smoke: floor plan, bill on a table, split, move, merge, pre-bill, MoMo payment with tip, table clearing, delivery flow, availability, waiters, tips report.

### Frontend
- POS: tables button opens the floor (drawn plan on tablets and desktops, table cards on phones) with live colours; tap a table to seat guests or open its bill; several bills per table; bill menu with print bill, split, merge, move table, change waiter; delivery phone/address and room-service room fields; deliveries list with dispatch and delivered; "N left" / "No stock" on menu tiles; tip entry at payment and on receipts.
- Settings → Floor plans: drag-and-drop editor (areas, square/round/long tables, duplicate, seats, size), waiter sections per table or whole area.
- Reports → Tips.

### Notes
- Kitchen tickets, stations and the kitchen display come with Sprint 2.4.
