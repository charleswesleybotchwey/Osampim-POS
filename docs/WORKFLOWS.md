# Business workflows

State machines and cross-module flows. Each transition names the permission and the events raised. Events are delivered through the outbox (at-least-once, idempotent handlers).

## 1. Restaurant / bar order
```
draft ──send──▶ sent ──(all tickets ready)──▶ ready ──serve──▶ served ──pay──▶ closed
  │                 │                                                     ▲
  └──hold──▶ held ──resume──▶ draft                                       │
  └──void (sales.void, reason)──▶ void          refund (sales.refund) ─────┘ creates REFUND + reversal PAYMENT
```
1. Waiter opens order on a table (or tab/takeaway), adds lines with modifiers; stock-based availability checks the outlet store.
2. **Send** creates one `TICKET` per station (kitchen/bar) → event `sales.ticket.created` → KDS screens and kitchen printers; table → *seated*.
3. Kitchen bumps new → preparing → ready; waiter marks served; adding lines after send creates a new ticket (course 2…).
4. Cashier **closes** with one or more payments (mixed). `sales.order.closed` → Inventory deducts recipes (`STOCK_MOVEMENT kind=sale`), Accounting posts the sales journal (revenue, tax liabilities, service charge, tips payable, COGS), FrontDesk posts to the folio if a room-charge payment was used, Vendors accrues commission if the outlet belongs to a vendor, CRM adds spend/points.
5. Offline: steps 1–4 run against the local store; the outbox replays in order. Server conflicts (table closed elsewhere, product deactivated) are returned per item and resolved by the cashier.

## 2. Cash session
`open (sales.cash_session.open, float)` → pay-ins/pay-outs with reason → `close (count)`: expected = float + cash payments − pay-outs + pay-ins; variance over threshold requires manager PIN and reason; report printed; journal posted (cash on hand vs over/short account).

## 3. Payment verification (electronic)
`pending` → provider callback / poll → `confirmed` (reference, provider, verified_by=system) or `failed`. Manual mode (no gateway): cashier enters reference + the verifying supervisor's PIN → `confirmed`, `verified_by` recorded. Reversal → new payment row with negative amount linked by `reversal_of`; original stays.

## 4. Reservation → stay → folio
```
tentative ──confirm (deposit?)──▶ confirmed ──check-in──▶ checked_in ──check-out──▶ checked_out
     │                                 │
     └──cancel (fee rules)──▶ cancelled└──no-show (after cut-off)──▶ no_show
```
* Booking (Sprint 2.1): the quote prices each night from the rate plan (weekend rate on the nights in `frontdesk.weekend_days`, the most specific season, extra adults beyond the included guests, then children beyond the free places). Staff with frontdesk.rates.manage may type a different price per night; it is kept as an override. Saving checks availability per room type per night (active rooms − out-of-order/out-of-service blocks − tentative, confirmed and in-house bookings) under a per-branch database lock; a shortfall is refused unless `frontdesk.allow_overbooking` is true. An assigned room must be of the booked type, not blocked and not assigned to another booking on those nights.
* Deposits: received rows and refund rows (negative), never edited. Paying the required deposit confirms a tentative booking. Front-desk cash is not yet part of a POS drawer session (folios and front-office cash come with 2.2).
* Cancellation: free until `FreeCancellationHours` before the check-in time (`frontdesk.checkin_time`) on the arrival day; later, `CancellationFeePercent` of each room's first night. No-show (from the arrival day): the first `NoShowNights` nights. Fees can be waived only with frontdesk.folio.adjust. Deposits up to the fee are kept; the rest can be refunded. Charging a fee beyond the deposit comes with corporate/AR invoicing in 2.2.
* Check-in requires a vacant-clean room of the type; creates `STAY` + folio #1; room → *occupied*.
* Night audit (frontdesk.night_audit) at the business-day rollover: posts room + tax for every in-house stay, flags unposted POS charges, closes the business date, locks postings for that date, prints the audit pack, posts the accounting journal.
* Check-out: folio balance must be zero (settle, transfer to corporate AR, or city-ledger with approval); room → *vacant-dirty* → `housekeeping.task.created`.
* Room move: closes the old room assignment, opens the new one, rate difference posted.

## 5. Housekeeping
`dirty` → task assigned (auto by zone/roster) → `in_progress` → `cleaned` → inspection (checklist) → room *vacant-clean*. Failed inspection returns to `in_progress`. Minibar restock posts to the folio. Lost & found logged with room, finder, storage, return.

## 6. Inventory transfer and count
Transfer: `requested` (any outlet user) → `approved` (storekeeper/manager) → `issued` (movement out, in-transit) → `received` (movement in; shortfall → adjustment with reason). Count: `open` → counted quantities → `submitted` → variance report → `approved` (inventory.count, limits) → `posted` (adjustment movements, journal to stock variance account).

## 7. Procurement
`requisition.draft` → `submitted` → `approved` (budget check) → quotations compared → `PO.approved` (limit-based approver) → sent → `GRN` (partial allowed, batches/expiry captured, stock receipt movement at PO cost) → `supplier invoice` 3-way matched (PO vs GRN vs invoice; variance needs approval) → `payment approved` → paid (AP journal). Returns create negative GRN + debit note.

## 8. Vendor settlement (monthly)
Statement = Σ vendor outlet sales − commission (share %) − rent for period − utilities (meter readings × tariff) − previous balance + payments. Settlement approved by accountant → payment or invoice; journal posted; vendor sees statement in portal.

## 9. Payroll
Rosters + attendance → overtime computed → payroll run `draft` (salary structures, allowances, deductions, loans, statutory bands from `STATUTORY_RATE`) → `approved` (GM) → `posted` (journal: salaries, SSNIT employer/employee, PAYE payable) → `paid` (bank file/MoMo bulk list) → payslips available in portal.

## 10. Approval overrides
Any action beyond a role's limit (`discount`, `refund`, `void after send`, `adjustment`, `expense`, `PO`) returns `approval_required`; the client prompts for a supervisor PIN; the request is retried with `X-Override-User`/`X-Override-Pin`; both users are recorded on the audit row.

## 11. Period locking
Accounting periods `open → closed → locked`. Closed: only adjustments by accountant; locked: no postings at all (returns `period_locked`). Night audit closes business dates the same way.

## 12. Offline replay (Sprint 1.4)
1. A sale step (save order, hold, void, pay) is sent directly. If the server cannot be reached and the terminal allows offline sales, the step goes into the IndexedDB outbox with a new `uuid`, the cashier, a label and the capture time (device clock corrected by the heartbeat). The till continues with locally computed totals and prints a receipt marked "recorded offline" with the terminal number (T01-000123).
2. Later steps of an order that already has queued steps are queued behind them, even when the server is back, so the order of events is kept. Successive saves of the same order collapse into one.
3. Every 15 s (and on reconnect) the outbox replays the signed-in cashier's items oldest first, each as the normal API request with `Idempotency-Key: <uuid>` and `X-Offline-At`. A step whose answer was lost is answered from the stored response, never applied twice. The order's server version is carried forward between replayed steps.
4. Network error, 401, 429 or 5xx → stop and retry later (item stays waiting). Any other 4xx → the item becomes **Refused** with the server's message; later steps of the same order wait; other orders continue.
5. Refused items are resolved on the Sync page: **Retry** after fixing the cause (e.g. open a drawer session), or **Discard** (needs `sales.void`, a reason, and the server: the dropped steps are written to the audit log). Nothing is dropped silently.
6. Items queued by another cashier wait until that cashier signs in again on the device, so every sale stays attributed to the person who made it.
7. A drawer session cannot be closed while this cashier has waiting steps, so the expected cash includes offline sales.
8. Online-only: quotations and conversion, refunds and reversals, opening/closing drawer sessions, pay-in/pay-out, recalling held orders, and signing in.
