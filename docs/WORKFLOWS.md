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
* Tables (Sprint 2.3): a floor plan per outlet (areas, tables with position, shape and seats). Table state comes from its bills: **Free** → seat guests (covers) → **Occupied** (bill open) → pre-bill printed → **Bill** → last bill paid → **Dirty** (setting `pos.tables_need_clearing`, default on) → cleared → Free. A table may hold several bills. Waiter sections: a table's waiter gets new bills on it; only the bill's waiter or sales.tables.manage may hand it over, move, split or merge it.
* Split/merge: items (or part of a line's quantity) move to a new bill or onto another open bill; merging folds whole bills into one (sources become **Merged**, excluded from sales and voids). Both are refused once a bill has payments — take payment after splitting.
* Delivery: customer phone and address on the bill; Pending → Dispatched (rider) → Delivered. Room service carries the room number and is usually charged to the room.
* Tips: entered at payment on top of the bill (for cash, kept from what the guest handed over); stored per payment, shown on the receipt, reported per waiter; cash tips are in the drawer's expected cash.
* Stock-based availability: portions left = stock at the outlet's location less what open bills will use, divided by the recipe; the POS shows "N left"/"No stock"; `pos.block_unavailable` (default off) refuses over-selling online.
* Kitchen & bar (Sprint 2.4): **Send** (or paying, with `kitchen.send_on_pay`) turns what each station has not yet had into a ticket per station (station from the product's category). Ticket: **New** → Preparing → **Ready** (all items ticked; waiter gets a push) → **Served**; recall and undo are allowed. Rush puts it first on the screen. A sent line can only be voided with a reason (sales.void); voids and reductions reach the kitchen at once as a VOID ticket the cook acknowledges. Screens turn amber at `kitchen.warn_minutes` and red at `kitchen.late_minutes`.
* Comps: a line made free with a reason by someone with sales.complimentary; shown on the bill and in the staff report. Happy hours: category discounts by day and time (windows may cross midnight), applied when the item is rung up (offline sales use the time captured).
* Bar tabs: order type Tab with the guest's name and an optional limit; adding past the limit is refused online. Bar measures use stock items with units (e.g. gin in ml, bottle = 750 ml) and cocktail recipes from Inventory → Recipes, so sales, availability and wastage all deduct in measures.
* Wastage: a dropped drink or burnt plate is written off from the POS with a reason (sales.bar.wastage); the recipe comes out of the outlet's stock as a loss document and counts against the person on the staff report.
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
* Check-in (Sprint 2.2, frontdesk.checkin) from the arrival day: the guest's ID document is recorded (`frontdesk.require_id`, default on); each room gets a free, non-dirty room (`frontdesk.checkin_requires_clean`), a `STAY` and its own folio (FOL-); a different room type at the desk is allowed when that type has space for the whole stay (the booked rates stay). Unapplied deposit moves to the first folio as a credit (`DepositApplied`); nights before the open business date (late check-in after the audit) are charged at once. Room → *occupied*, booking → checked in.
* Folio postings are append-only: Room (+Tax when the plan's prices exclude tax), Extra, Fee, Pos (outlet bills), Deposit, Payment, Refund, Adjustment (allowance or reversal pointing at the original), Transfer (pair of postings on both folios), CityLedger (billed to a company). Balance = Σ postings.
* Room charges from outlets: the POS tender "Charge to room" lists in-house rooms that allow charges (online only). When the bill closes, `OrderClosed` carries the room-charge payments and the FrontDesk handler posts each once (keyed by payment id); if the guest has left meanwhile, the folio reopens with the balance. Such bills are not refunded at the POS; they are corrected on the folio.
* Night audit (frontdesk.night_audit), once per business date under the branch lock: bookings still due to arrive are marked no-show with their fee (`frontdesk.auto_no_show`, default on; off = the audit is blocked until the desk deals with them); in-house guests past their departure are extended a night at the last rate; each in-house room is charged the night; the audit pack (occupancy, ADR, RevPAR, revenue by type, money received by method, arrivals/departures/no-shows, in-house list, notes) is stored and printable; the business date moves on. The accounting journal comes with the ledger (Phase 3).
* Room move (frontdesk.room_move): free non-dirty room, reason; the old room → *vacant-dirty*; the rate stays as booked. Extend or shorten (frontdesk.checkin): new nights priced from the plan and availability-checked; nights already charged cannot be dropped without reversing them first.
* Check-out (frontdesk.checkout): nights up to today are charged (at least one), unused nights dropped; the balance must be zero, or billed to the guest's company as an invoice (INV-, due after the company's payment terms; beyond the credit limit only with frontdesk.folio.adjust). A credit balance must be refunded first. Folio closed, room → *vacant-dirty* (housekeeping tasks arrive with 2.5), booking → checked out when its last room leaves.
* Company invoices: payments by method with reference; void only while unpaid, which puts the amounts back on the guest folios.
* Front-office cash report: folio payments/refunds/reversed payments, booking deposits and invoice payments per user and method.

## 5. Housekeeping
`dirty` → task assigned (auto by zone/roster) → `in_progress` → `cleaned` → inspection (checklist) → room *vacant-clean*. Failed inspection returns to `in_progress`. Minibar restock posts to the folio. Lost & found logged with room, finder, storage, return.

As built (Sprint 2.5):
* Jobs: check-out and room moves create a **departure clean** (`housekeeping.auto_tasks`); "Build today's list" carries over unfinished jobs, adds departure cleans for dirty empty rooms and **stay-overs** for occupied rooms (marking them dirty); rooms with an arrival today are priority. Touch-up, deep clean and turndown are added by hand. One open job per room.
* Assignment by hand or **auto-assign**: workload points (departure 3, stay-over 2, touch-up 1, deep 5), arrivals first, then consecutive rooms floor by floor in equal shares; attendants get a push.
* Job: **To do** → Start (refused on DND; skip with a reason instead) → tick every checklist step → **Cleaned** (room Clean) → supervisor **Pass** (room Inspected) or **Fail** with a note (job back to To do, checklist reset, attendant notified). With `housekeeping.inspection_required=false` cleaned is final. Someone without housekeeping.assign cannot inspect their own room.
* DND set on occupied rooms only, cleared at check-out. Check-in refuses only Dirty rooms (Clean and Inspected can be sold).
* Minibar: counted items post one charge on the in-house guest's folio (tax inclusive); consumption per item is the restock list. Lost & found: LF- number, room (owner suggested from the last stay) or place, storage, return to a named person or dispose with a reason.

### Guest laundry and linen
* A bag from an in-house room (charges allowed) is logged with garments and services from the price list, optional express (surcharge %, shorter due time) and **charged to the folio at once**; Received → Processing → Ready → Delivered; overdue orders are flagged; cancelling before Ready reverses the folio charge.
* Linen is counted in three piles: store → (issue) floors → (soiled) laundry → (laundered) store, plus new stock and write-offs (with a reason) from any pile. A move larger than its source pile is refused. Par = pieces per room × active rooms × 3.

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

As built (Sprint 3.1): months are **Open** or **Locked** (accounting.periods.manage). A locked month refuses manual journals, bills, payments, vouchers and bank postings dated in it; automatic journals (sales, stock, front office) dated in it are posted on the first day of the next open month and show their original date. Reopening needs a reason; locking needs no drafts left in the month.

## 13. Accounting (Sprint 3.1)
* Every operational event reaches the ledger without anyone typing it: closed bills and refunds (from the outbox), drawer variances, stock movements (every ten minutes, in windows, so nothing is counted twice), and each night-audited business date (after the audit, so the day's folios are final). Accounts come from the posting map; anything unmapped lands in suspense, visibly marked, rather than blocking a sale.
* The guest ledger carries in-house balances: POS room charges debit it at the sale, folio postings move it, payments, deposits and company billing clear it. Company billing moves the balance to accounts receivable (city ledger) with the company as the party; company payments clear it.
* Manual journals: draft (accounting.journal.post) → post (accounting.journal.approve) → reverse with a reason. Drafts can be edited or deleted; posted journals never change.
* Payables: supplier → bill (expense + input tax, Cr AP with the supplier as party) → payments (from cash, bank, MoMo or petty cash; part payments allowed; no overpayment) → Paid. Unpaid bills can be voided (journal reversed). Procurement (3.2) will raise bills from goods received; until then GRNI holds goods received.
* Petty cash (imprest): voucher → approved by someone other than the requester (posts Dr expense, Cr fund; refused if the fund is short) or rejected; top-ups from the bank.
* Bank reconciliation: paste the statement (repeats skipped) → auto-match by amount within 3 days → match the rest by hand (several book lines to one statement line) → post bank-only lines (charges, interest) → reconcile at the statement date and balance; matched lines are then locked into that reconciliation.

## 14. Procurement (Sprint 3.2)
* Requisition: a department lists what it needs (stock items or described services with an expense account) → submits → someone other than the requester approves or rejects it with a reason. The department budget for the month (or year) is shown: approved requisitions and open orders count as committed, matched invoices as spent. With budget control "block", going over is refused; "warn" flags it.
* Quotations: from an approved requisition (or typed lines) → enter each supplier's prices (blank = cannot supply) → compare side by side, cheapest complete quote before recoverable tax highlighted → award: a draft order at those prices. Choosing a dearer quote needs a reason; expired quotes cannot be awarded.
* Purchase order: draft → submit. Above the quotation threshold it needs the minimum number of quotes or a single-source reason. Up to the approval limit it is approved at once; above it a second person (not the buyer) approves or rejects. Blocked suppliers cannot be ordered from. Cancel before anything arrives; close short when the rest will not come.
* Goods received: count against the order; accepted stock goes into the chosen store at the order price, rejected items (with a reason) stay outstanding; no more than ordered plus the over-receipt allowance. Stock posts Dr inventory / Cr goods received not invoiced; services Dr expense / Cr GRNI at once.
* Supplier invoice (three-way match): quantities may not exceed what was received and not yet invoiced; the same supplier invoice number is refused twice. Prices and tax within tolerance raise the bill at once (Dr GRNI at order price, any price difference to purchase price variance, input tax; Cr AP). Outside tolerance the invoice is held with the reasons until someone other than whoever entered it releases it (with a note) or rejects it.
* Returns: stock from a GRN goes back to the supplier (Dr GRNI / Cr inventory). If it was already invoiced, a debit note comes back to payables (Dr AP / Cr GRNI and input tax) and is set off against the supplier's next bill.
* Payment: request payment of a bill from a cash, bank or MoMo account → someone other than the requester approves, which pays it through payables (or rejects with a reason). Requests cannot exceed what is unpaid and not already requested.

## 15. HR & payroll (Sprint 3.3)
* Employee: record with job, pay (monthly basic or hourly for casuals), bank/MoMo details, recurring allowances and deductions (or a salary structure), a clock-in PIN and a QR badge, and optionally the login used for the self-service portal.
* Roster → clocking: the week's shifts are set per person (or copied from last week). At the clock-in terminal staff scan their badge or type staff number + PIN; the clock-in is matched to the rostered shift, so lateness (beyond the grace) and overtime (beyond the shift end) are measured. Biometric readers' punches can be imported. Managers correct missed or wrong records with a reason, and approve overtime; only approved overtime is paid.
* Leave: requested in the portal (or entered by HR), counted in working days without public holidays (maternity in calendar days), checked against the year's balance and refused if it overlaps; someone other than the employee approves. Unpaid leave reduces basic pay by the working days missed.
* Loans and advances: asked for in the portal or by HR; approval by someone else pays the money out from cash, bank or MoMo; payroll recovers the instalments (never more than the balance, and never taking net pay below zero).
* Staff meals: badge or staff number at the canteen; the daily allowance is free, extra meals are charged and recovered at payroll.
* Payroll: prepare the month (recalculate as often as needed) → someone other than the preparer approves it, which locks that month's attendance and posts the journal → record the payment once the bank or MoMo bulk transfer is made. Exports: payroll register, SSNIT schedule (tier 1/tier 2), PAYE schedule for GRA, bank/MoMo payment list; payslips print one per page.
* Appraisals: scored, shared with the employee, acknowledged with a comment in the portal.

## 12. Offline replay (Sprint 1.4)
1. A sale step (save order, hold, void, pay) is sent directly. If the server cannot be reached and the terminal allows offline sales, the step goes into the IndexedDB outbox with a new `uuid`, the cashier, a label and the capture time (device clock corrected by the heartbeat). The till continues with locally computed totals and prints a receipt marked "recorded offline" with the terminal number (T01-000123).
2. Later steps of an order that already has queued steps are queued behind them, even when the server is back, so the order of events is kept. Successive saves of the same order collapse into one.
3. Every 15 s (and on reconnect) the outbox replays the signed-in cashier's items oldest first, each as the normal API request with `Idempotency-Key: <uuid>` and `X-Offline-At`. A step whose answer was lost is answered from the stored response, never applied twice. The order's server version is carried forward between replayed steps.
4. Network error, 401, 429 or 5xx → stop and retry later (item stays waiting). Any other 4xx → the item becomes **Refused** with the server's message; later steps of the same order wait; other orders continue.
5. Refused items are resolved on the Sync page: **Retry** after fixing the cause (e.g. open a drawer session), or **Discard** (needs `sales.void`, a reason, and the server: the dropped steps are written to the audit log). Nothing is dropped silently.
6. Items queued by another cashier wait until that cashier signs in again on the device, so every sale stays attributed to the person who made it.
7. A drawer session cannot be closed while this cashier has waiting steps, so the expected cash includes offline sales.
8. Online-only: quotations and conversion, refunds and reversals, opening/closing drawer sessions, pay-in/pay-out, recalling held orders, and signing in.
