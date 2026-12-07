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

## 12. Offline replay
Client outbox items carry `uuid`, sequence, timestamps and the terminal's local document number. Server processes a batch in order inside one transaction per item; results: `applied`, `duplicate` (already seen), `conflict` (with server state), `rejected` (validation). The client marks items and surfaces conflicts to the cashier; nothing is silently dropped.
