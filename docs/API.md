# API specification

Base URL `http://<server>:5000/api`. JSON over HTTPS in production. Swagger UI at `/swagger` documents every endpoint with schemas.

## Conventions
* **Auth**: `Authorization: Bearer <access JWT>` (15 min) + `POST /auth/refresh` with the rotating refresh token (30 days). PIN login and terminal bootstrap use the terminal's device key as the credential.
* **Scoping**: the JWT carries `branch`, `outlet`, `terminal` claims (from the terminal) and `perm` claims. Servers filter by the caller's tenant/branch; a request for another branch's data returns 404, not 403, unless the user is tenant-wide (HQ).
* **Idempotency**: documents use client-generated ids (`PUT /orders/{id}`, payment/refund/session ids in the body). In addition, any POST/PUT/PATCH/DELETE under `/api` may carry `Idempotency-Key` (≤ 64 chars): the first successful (2xx) response is stored and a repeat with the same key, user, method and path gets that stored response with `Idempotent-Replayed: true` instead of running again. Failed responses are not stored, so the request can be retried after the cause is fixed. A key reused for a different request returns 422. Records are kept 14 days (`Sync:IdempotencyRetentionDays`).
* **Offline replays**: `X-Offline-At: <ISO time>` marks a request captured offline. Within `Sync:MaxOfflineHours` (72) and no more than 5 minutes ahead of the server, that time becomes the order's open/close time, payment time and stock movement time, and the order records `capturedOfflineAt`; outside the window the server time is used.
* **Reasons**: destructive or sensitive actions require `X-Reason` (stored in the audit log) and, above limits, `X-Override-Pin` + `X-Override-User`.
* **Errors**: RFC 7807 problem details `{ type, title, status, detail, code }`; codes: `validation`, `not_found`, `conflict`, `forbidden`, `unauthorized`, `offline_conflict`, `approval_required`, `period_locked`.
* **Paging**: `?page=&pageSize=` → `{ items, page, pageSize, totalCount, totalPages }`. Max page size 500.
* **Dates**: ISO-8601 with offset; `businessDate` as `YYYY-MM-DD` in the branch time zone.
* **Enums**: strings (`"RoomService"`), never numbers.
* **Real-time**: SignalR hub `/hubs/notifications`; groups `branch:{id}`, `outlet:{id}`, `terminal:{id}`, `user:{id}`. Events are named `<module>.<entity>.<verb>` (`sales.ticket.created`, `frontdesk.folio.posted`, `inventory.stock.low`).

## Implemented (Sprint 1.0)

| Method | Path | Permission | Notes |
|---|---|---|---|
| POST | /auth/login | anon (rate-limited) | username/password [+deviceKey] |
| POST | /auth/pin | anon (rate-limited) | username/pin + deviceKey |
| POST | /auth/refresh · /auth/logout | anon | rotate / revoke |
| GET | /auth/terminal-users?deviceKey= | anon | users allowed to PIN-login on that terminal |
| GET | /auth/me · POST /auth/change-password | authenticated | |
| GET/POST/PUT/DELETE | /users, /users/{id}, /users/{id}/password, /users/{id}/pin | identity.users.* | |
| GET/POST/PUT/DELETE | /roles, /roles/permissions | identity.users.view / roles.manage | |
| GET/PUT | /company | org.view / org.manage | |
| GET/POST/PUT | /branches | org.* | |
| GET/POST/PUT/DELETE | /outlets | org.* | |
| GET/POST/PUT/DELETE | /terminals, /terminals/{id}/rotate-key | org.terminals.manage | key returned once |
| GET | /terminals/bootstrap?deviceKey= | anon | offline snapshot: company, branch, outlet, outlets, taxes, settings; `terminal.nextLocalSequence` |
| POST | /terminals/heartbeat | signed in on a terminal | body `{ appVersion, platform, pendingOperations, failedOperations, lastSyncAt, lastLocalSequence }` → `{ serverTime, isActive, allowOffline, nextLocalSequence }`; written without an audit row |
| POST | /terminals/discarded-sync | sales.void | body `{ reason, items[] }`: records refused offline steps a supervisor dropped (audit log, entity `OfflineSync`) |
| GET/POST/PUT | /taxes, /taxes/preview?amount= | org.view / org.tax.manage | |
| GET/PUT | /settings | org.view / org.settings.manage | |
| GET | /system/info · /health | anon | |
| GET/POST | /system/backups, /system/backups/run | system.backups.manage | |
| GET | /system/audit | system.audit.view | filters: entityType, entityId, userId, from, to |
| GET | /reports/sales/summary?from=&to=&outletId= | reports.view | business days (inclusive, property time zone; default today; ≤ 400 days). Bills by close date: gross, discounts, net (excl. tax and service), service charge, tax, total, average bill, covers, offline bills; refunds, voids, complimentary; tax lines; payments by method (received, refunded/reversed, net, by payment date); by day, hour, outlet, order type, category |
| GET | /reports/sales/products?from=&to=&outletId= | reports.view | per product incl. active products with no sales: qty, bills, gross, discounts, net, tax (bill discount and tax shared out per line), refunded qty/amount |
| GET | /reports/sales/cashiers?from=&to=&outletId= | reports.view | per user: bills, net, total, average, discounts, voids, refunds, complimentary, drawer sessions and cash variance |
| GET | /reports/stock/cost-of-sales?from=&to=&outletId= | reports.financial | cost per product from `inventory.sale_costs`, total, and value issued by sale movements |
| GET | /reports/stock/movements?from=&to=&locationId= | inventory.valuation | per item: opening, received, transfer in/out, sold, returned, adjusted, wasted, closing (qty and value) |
| GET | /inventory/valuation?locationId= | inventory.valuation | stock value now (used by the Stock value report) |
| GET/POST/PUT | /frontdesk/room-types | frontdesk.view / frontdesk.rooms.manage | occupancy limits, amenities |
| GET/POST/PUT | /frontdesk/rooms, /rooms/bulk, /rooms/{id}/housekeeping | frontdesk.view / frontdesk.rooms.manage | bulk adds a numbered range |
| GET/POST, DELETE | /frontdesk/rooms/{id}/blocks, /frontdesk/blocks/{id} | frontdesk.view / frontdesk.rooms.manage | out of order / out of service (to = first night back); refused over assigned bookings |
| GET/POST/PUT | /frontdesk/rate-plans | frontdesk.view / frontdesk.rates.manage | prices per room type (night, weekend, extra adult/child), seasons (% or fixed), deposit %, cancellation and no-show rules, corporate-only plans |
| GET/POST/PUT | /frontdesk/corporates, /frontdesk/guests?search= | frontdesk.view / frontdesk.reservations.manage | guest ID numbers masked without frontdesk.checkin |
| GET | /frontdesk/availability?from=&to= · /frontdesk/calendar?from=&days= | frontdesk.view | free rooms per type per night; tape chart: rooms, bookings, blocks |
| POST | /frontdesk/quote?corporateAccountId= | frontdesk.view | `{ rooms[], excludeReservationId }` → nightly prices, taxes, deposit, shortages |
| GET, PUT | /frontdesk/reservations?view=arrivals\|departures\|inhouse&from=&to=&status=&search= · /frontdesk/reservations/{id} | frontdesk.view / frontdesk.reservations.manage | PUT is an idempotent upsert with client ids (reservation and room lines), `version` guard, `confirm` flag, optional deposit override and per-night price overrides |
| POST | /frontdesk/reservations/{id}/confirm · /cancel · /no-show · /deposits | frontdesk.reservations.manage | GET /cancellation previews the fee; waiving needs frontdesk.folio.adjust |
| POST | /frontdesk/reservations/{id}/refunds | frontdesk.folio.adjust | refund of deposit beyond any retained fee |
| PUT | /frontdesk/reservations/{id}/rooms/{lineId}/room | frontdesk.reservations.manage | assign / unassign a room |

#### Sprint 2.2 — Front office
| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /frontdesk/business-date | frontdesk.view | open business date, today, whether an audit is due |
| POST | /frontdesk/reservations/{id}/check-in | frontdesk.checkin | `{rooms[{reservationRoomId, roomId}], idType, idNumber, nationality, phone, allowCharges}`; ID required unless `frontdesk.require_id=false`; dirty rooms refused unless `frontdesk.checkin_requires_clean=false`; one folio per room, deposit moved to the first |
| GET | /frontdesk/stays?status=InHouse\|CheckedOut · ?reservationId= | frontdesk.view | room, guest, folio number and balance |
| POST/PUT | /frontdesk/stays/{id}/move · /departure · /charges · /check-out | room_move / checkin / checkin / checkout | move `{roomId, reason}` (old room → dirty); departure extends (priced, availability-checked) or shortens; check-out `{billToCompany, note}` charges nights to today, drops unused nights, needs a zero balance or bills the company (credit limit; over-limit needs folio.adjust) |
| GET | /frontdesk/folios · /folios/{id} | frontdesk.view | open folios (and closed ones with a balance) · postings with who posted |
| POST | /frontdesk/folios/{id}/charges · /payments | frontdesk.folio.post | client `id` (idempotent); charges are Extra or Fee, tax inclusive or added; non-cash payments need a reference |
| POST | /frontdesk/folios/{id}/refunds · /adjustments · /postings/{postingId}/reverse | frontdesk.folio.adjust | refunds only of a credit balance; reversals are new postings pointing at the original |
| POST | /frontdesk/folios/{id}/transfers | frontdesk.folio.transfer | `{targetFolioId, amount, reason}` |
| GET/POST | /frontdesk/night-audit/preview · /night-audit/run | frontdesk.night_audit | run once per business date under the branch lock; 409 when already run |
| GET | /frontdesk/night-audits · /night-audits/{date} | frontdesk.view | history and the stored audit pack |
| GET | /frontdesk/reports/cashier?from=&to= | reports.financial | front-office receipts by user, method and kind |
| GET/POST | /frontdesk/invoices?corporateAccountId=&open= · /{id} · /{id}/payments · /{id}/void | frontdesk.view / folio.post / folio.adjust | void only when unpaid: amounts return to the guest folios |
| GET | /frontdesk/corporate-balances | frontdesk.view | outstanding and overdue per company against its credit limit |
| GET | /pos/rooms | sales.room_charge | in-house rooms that accept charges (POS picker) |

#### Sprint 2.3 — Restaurant & tables
| Method | Path | Permission | Notes |
|---|---|---|---|
| GET, PUT | /tables/plan?outletId= | sales.sell / sales.tables.layout | areas and tables (position, size, shape, seats) saved as a whole; removing a table with an open bill is refused; renamed tables carry their open bills |
| GET | /tables/board?outletId= | sales.sell | each table's state (Free, Occupied, Bill, Dirty), bills on it, covers, total, waiter, seated time |
| POST | /tables/{id}/clear | sales.sell | table cleared after guests leave |
| PUT | /tables/waiters | sales.tables.manage | `{tableIds, waiterId}` waiter sections; new bills on those tables go to the section waiter |
| GET | /pos/waiters?outletId= | sales.sell | users who can sell |
| POST | /orders/{id}/table · /waiter | sales.sell | move a bill to another table; hand it to another waiter (bill's waiter or sales.tables.manage) |
| POST | /orders/{id}/transfer-lines | sales.sell | `{newOrderId \| targetOrderId, tableId?, lines[{lineId, qty, newLineId}]}` split part of a bill to a new bill or move items to another bill; refused once payments exist; idempotent by newOrderId |
| POST | /orders/{id}/merge | sales.sell | `{sourceOrderIds}`; sources end as status Merged (not sales, not voids) |
| POST | /orders/{id}/bill-printed · /delivery | sales.sell | pre-bill printed (table shows Bill); delivery `{status: Dispatched \| Delivered, riderName}` forward only |
| GET | /orders?type=Delivery&activeDelivery=true | sales.sell | deliveries not yet delivered |
| GET | /pos/availability?outletId= | sales.sell | portions left per stock-tracked product (recipe ÷ stock at the outlet's location, after other open bills) |
| GET | /reports/sales/tips?from=&to=&outletId= | reports.view | tips by the bill's waiter and method |

`PUT /orders/{id}` also takes `tableId`, `waiterId`, `customerPhone`, `deliveryAddress`, `roomNumber`; payments take `tip` (not part of the bill; cash tips count in the drawer). With `pos.block_unavailable=true` a bill asking for more than the stock left is refused (offline replays never are).

`POST /orders/{id}/pay` accepts `{method: "RoomCharge", folioId}`; the folio posting is made by the FrontDesk handler of `OrderClosed` (idempotent per payment). Refunds of room-charged bills and reversal of a room charge on a closed bill are refused (corrected on the folio).

#### Sprint 2.4 — Kitchen & bar
| Method | Path | Permission | Notes |
|---|---|---|---|
| POST | /orders/{id}/send | sales.sell | `{rush}` sends the unsent part of the bill: one ticket (KOT-) per station from the product's category station; sending twice adds nothing |
| GET | /orders/{id}/tickets | sales.sell | tickets of a bill |
| POST | /orders/{id}/lines/{lineId}/comp | sales.complimentary | `{reason}` line on the house (100% off, logged with who approved); `{reason: null}` charges it again; refused once payments exist |
| GET | /kitchen/tickets?outletId=&stations= | sales.kitchen.view | open tickets plus those ready/served in the last 20 minutes; stations comma-separated |
| GET | /kitchen/stations?outletId= · /kitchen/config | sales.kitchen.view | stations in use; warn/late minutes |
| POST | /kitchen/tickets/{id}/status | sales.kitchen.bump | `{status: New \| Preparing \| Ready \| Served}`; recall (Ready → Preparing) and undo (Served → Ready) allowed; Ready pushes `kitchen.ready` to the bill's waiter |
| POST | /kitchen/tickets/{id}/items/{itemId}/toggle · /rush | sales.kitchen.bump · sales.sell | tick an item done; mark rush |
| GET, POST, PUT, DELETE | /happy-hours | sales.sell / catalogue.prices.manage | `{name, days (bitmask, bit 0 = Sunday), startTime, endTime, discountPct, categoryIds[], outletId?, isActive}`; windows may cross midnight |
| POST | /inventory/wastage | sales.bar.wastage | `{id, outletId, productId, productName, qty, kind: Wastage \| Breakage \| Damage \| Expiry, reason}` writes the recipe (or linked item) off the outlet's stock; idempotent by id |
| GET | /reports/sales/staff · /reports/sales/kitchen | reports.view | per person: bills, items, net sales, comps, voids, tips, wastage; per station: tickets, time to start/ready, slowest, late (`kitchen.late_minutes`) |

SignalR: `kitchen.ticket` (TicketDto) to the outlet group — screens call `SubscribeOutlet(outletId)` — and `kitchen.ready` to the waiter. `PUT /orders/{id}` takes `tabLimit` for type `Tab` (needs sales.bar.tabs and a guest name; refused when the bill would pass the limit, except offline replays). Lines take `isVoided`/`voidReason`; a sent line cannot be dropped (void it), going below what was sent needs sales.void, and the kitchen gets a void ticket on save. Paying sends anything unsent when `kitchen.send_on_pay` is on (default). New lines rung up inside a happy hour carry its name (`promoName`) and discount.

#### Sprint 2.5 — Housekeeping & laundry
| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /housekeeping/board | housekeeping.view | every room: Dirty/Clean/Inspected, occupied, DND, block, arrival/departure today, guest, live task |
| GET | /housekeeping/tasks?assignedTo=&mine= | housekeeping.view | open tasks and today's finished ones, in working order (in progress, arrivals first, floor) |
| POST | /housekeeping/tasks · /tasks/generate | housekeeping.assign | add a job `{id, roomId, kind: Departure \| Stayover \| Touchup \| Deep \| Turndown, priority, notes, assignedTo?}` (one open job per room); build the day's list (carry over unfinished, departure cleans for dirty empty rooms, stay-overs for occupied rooms) |
| POST | /housekeeping/tasks/assign · /auto-assign | housekeeping.assign | `{taskIds, userId}`; `{userIds}` shares unassigned jobs by workload points, arrivals first, consecutive rooms per attendant; pushes `housekeeping.assigned` |
| POST | /housekeeping/tasks/{id}/start · /items/{itemId}/toggle · /cleaned · /skip | housekeeping.tasks | the assignee (or housekeeping.assign); DND rooms cannot be started (skip them); cleaned needs every checklist step; `{reason}` to skip |
| POST | /housekeeping/tasks/{id}/inspect | housekeeping.inspect | `{passed, note}`: pass → room Inspected; fail (note required) → job back to the attendant, checklist reset, push `housekeeping.failed` |
| GET | /housekeeping/staff | housekeeping.view | people with housekeeping.tasks and today's jobs/points/done |
| PUT | /housekeeping/rooms/{id}/dnd | housekeeping.tasks | `{on}` occupied rooms only; cleared at check-out |
| GET, PUT | /housekeeping/checklists | view / assign | steps per job kind (defaults until saved) |
| GET, POST, PUT | /housekeeping/minibar/items | view / assign | name, price (tax inclusive), par |
| POST | /housekeeping/minibar/charges | housekeeping.minibar | `{id, roomId, lines[{itemId, qty}]}` one folio posting on the in-house guest (source `minibar`); idempotent by id |
| GET | /housekeeping/minibar/charges · /consumption?from=&to= | housekeeping.view | charges, and quantities used per item (restock list) |
| GET, POST, PUT | /housekeeping/lost-found | view / housekeeping.lost_found | LF- numbers; found in a room → last guest suggested as owner; `?status=&search=` |
| POST | /housekeeping/lost-found/{id}/return · /dispose | housekeeping.lost_found | `{returnedTo, contactPhone}` · `{note}` |
| GET, POST, PUT | /laundry/prices | view / laundry.manage | per garment: wash, dry clean, press |
| GET, POST | /laundry/orders?active= | view / laundry.manage | `{id, roomId, express, lines[{itemName, service, qty, unitPrice, note}], notes}`: LDR- order for the in-house guest, charged to the folio at once (source `laundry`), due by `laundry.turnaround_hours`/`laundry.express_hours`, express surcharge `laundry.express_percent` |
| POST | /laundry/orders/{id}/status | laundry.manage | Received → Processing → Ready → Delivered; Cancelled (before Ready) reverses the folio charge |
| GET, POST, PUT | /laundry/linen/types | view / laundry.manage | par per room |
| GET | /laundry/linen/summary · /movements?typeId= | housekeeping.view | store / floors / laundry / written off, in circulation vs par × rooms × 3 |
| POST | /laundry/linen/movements | laundry.manage | `{id, linenTypeId, kind: Purchase \| Issue \| Soiled \| Laundered \| Discard, qty, fromState?, note}`; refused if the source pile is short; write-offs need a note |

Check-out and room moves add a departure clean for the room (`housekeeping.auto_tasks`); an unfinished stay-over becomes a departure clean. SignalR `housekeeping.room` goes to the branch whenever a room's state changes.

#### Sprint 3.1 — Accounting core (`/api/accounting`)
| Method | Path | Permission | Notes |
|---|---|---|---|
| GET, POST, PUT | /accounts | accounting.view / accounting.chart.manage | chart with balances (headings total their accounts); type Asset/Liability/Equity/Revenue/Expense, kind (Cash, Bank, MobileMoney, PettyCash, Receivable, Payable, Tax, Inventory, CostOfSales); headings take no postings |
| GET, PUT | /mappings | view / chart.manage | posting map: `{mappings: {key: accountId \| null}}`; keys `pay.{Method}`, `revenue.rooms\|sales\|minibar\|laundry\|folio_other\|fees\|allowances`, `revenue.category.{id}`, `tax.{CODE}`, `tax.default`, `tax.input`, `guest_ledger`, `ar_city`, `ap`, `grni`, `inventory`, `cogs`, `stock_loss`, `stock_variance`, `stock_issues`, `deposits`, `tips`, `service_charge`, `cash_over_short`, `rounding`, `suspense`… unmapped postings fall back (category → outlet sales, tax → other taxes) and finally to suspense, marked `[unmapped key]` |
| GET | /journals?from=&to=&source=&status=&search=&page= · /journals/{id} | accounting.view | paged list; detail with lines, party, matched flag |
| POST, PUT, DELETE | /journals · /journals/{id} | accounting.journal.post | manual drafts `{date, description, reference, lines[{accountId, debit, credit, description, partyType?, partyId?, partyName?}]}`; balanced, postable accounts, open month |
| POST | /journals/{id}/post · /reverse | accounting.journal.approve | post a draft; reverse a posted journal `{date?, reason}` (mirror entry, original marked Reversed; bill/voucher journals are undone from their document) |
| POST | /auto-post | accounting.journal.post | runs the automatic poster now (also every 10 minutes): stock movements by window, night-audited days |
| GET, PUT | /periods · /periods/{year}/{month} | view / accounting.periods.manage | `{locked, note}`; reopening needs a note; drafts must be cleared first |
| GET | /reports/trial-balance?from=&to= · /reports/ledger/{accountId}?from=&to= | accounting.view | TB (P&L for the range when `from` given, earlier results under retained earnings); account or heading ledger with opening, running and closing balance |
| GET | /reports/receivables · /reports/payables?asOf= | accounting.view | ageing (Current, 1–30, 31–60, 61–90, 90+) of company invoices and supplier bills, with documents |
| GET, POST, PUT | /suppliers | view / accounting.expense.create | code, TIN, contact, MoMo, bank details, terms, usual expense account; balance owed |
| GET, POST | /bills?supplierId=&open= | view / expense.create | `{id, supplierId, supplierRef, billDate, dueDate?, lines[{accountId, description, amount, taxAmount}]}` → BILL- number, journal Dr expense + input tax / Cr AP (party); duplicate supplier invoice refused |
| POST | /bills/{id}/pay · /void | accounting.expense.approve | `{id, date?, amount, paidFromAccountId, reference}` from cash/bank/MoMo/petty cash (idempotent by id, no overpayment); void (unpaid only) reverses the journal |
| GET, POST | /petty-cash/funds · /vouchers | accounting.petty_cash | fund balances and pending; PCV- vouchers `{id, fundAccountId, date, payee, description, expenseAccountId, amount, receiptRef}` |
| POST | /petty-cash/vouchers/{id}/decide | accounting.expense.approve | `{approve, reason}`; not by the requester; approval posts Dr expense / Cr fund and needs the money in the fund |
| POST | /petty-cash/top-ups | accounting.petty_cash | `{id, fundAccountId, fromAccountId, amount, date?, reference}` |
| GET | /bank/{accountId} · /bank/{accountId}/reconciliations | accounting.bank.reconcile | statement lines not yet reconciled, book lines not yet cleared, book balance, last reconciliation |
| POST | /bank/{accountId}/statement · /match · /unmatch/{lineId} · /auto-match · /lines/{lineId}/post · /reconcile | accounting.bank.reconcile | import `{lines[{date, description, reference, amount}]}` (repeats skipped); match `{statementLineId, bookLineIds}` (must add up); auto-match same amount within 3 days (ties left); post a bank-only line against an account; reconcile `{statementDate, statementBalance}` (all lines to that date matched; books − uncredited receipts + unpresented payments = statement) |

Automatic journals: `OrderClosed` (tenders with tips, tips payable, service charge, each tax, revenue by category), `OrderRefunded` (in proportion), `CashSessionClosed` (variance vs cash over/short); stock movements per window (receipts → GRNI, sales → COGS, issues, losses, count variances, opening → opening equity; transfers net out); each night-audited business date (room, extras by source, fees, taxes split by rate, allowances, folio payments/refunds, deposits applied, company billing to AR with the company as party, deposits and company payments received since the previous audit). All idempotent by source; a locked month moves the journal to the first open day. `IJournalPoster` (Accounting.Contracts) lets later modules post the same way.

#### Sprint 3.2 — Procurement (`/api/procurement`)

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /settings · /dashboard · /items?search= · /accounts · /budget-check?department=&date=&amount= | procurement.view | departments and rules (approval limit, quotation threshold and count, invoice tolerance, default input tax, budget control warn/block/off, over-receipt %); counts to act on; stock items; posting accounts |
| GET, POST | /requisitions?status=&department=&mine= · /requisitions/{id} | view / procurement.requisition.create | `{id, department, purpose, neededBy?, deliverToLocationId?, lines[{itemId?, description, unit?, qty, estimatedUnitCost, accountId?}]}` → REQ- draft (stock lines take name, unit and last cost from the item; others need a description); saving again edits a draft or rejected one; detail shows the budget check and the RFQs/orders raised |
| POST | /requisitions/{id}/submit · /decide · /cancel | requisition.create / requisition.approve / requisition.create | decide `{approve, note}` not by the requester (note required to reject); budget control "block" refuses going over; cancel `{reason}` unless an order was raised |
| GET, POST | /rfqs?status= · /rfqs/{id} | view / procurement.po.create | `{id, requisitionId}` copies an approved requisition's lines (one open RFQ each), or `{id, title, department, closesOn?, deliverToLocationId?, lines[…]}` |
| PUT, DELETE | /rfqs/{id}/quotes · /rfqs/{id}/quotes/{quoteId} | po.create | `{supplierId, reference, validUntil?, deliveryDays, taxRate, notes, lines[{rfqLineId, unitPrice?}]}` (blank price = cannot supply; one quote per supplier, re-entering replaces it); cheapest complete quote compared before recoverable tax |
| POST | /rfqs/{id}/award · /cancel | po.create | `{quoteId, orderId, note}` → draft PO at the quoted prices; choosing other than the cheapest complete quote needs a note; expired quotes refused |
| GET, POST | /orders?status=&supplierId=&search= · /orders/{id} | view / po.create | `{id, supplierId, department, requisitionId?, orderDate?, expectedDate?, deliverToLocationId?, terms, notes, lines[{itemId?, requisitionLineId?, description, unit?, qty, unitPrice, taxRate?, accountId?}]}` → PO- draft; non-stock lines need an expense account; inactive or blocked suppliers refused |
| POST | /orders/{id}/submit | po.create | `{singleSourceReason?}`; above the quotation threshold needs an RFQ with the minimum number of quotes or a reason; total ≤ approval limit → Approved at once, else PendingApproval |
| POST | /orders/{id}/decide · /cancel · /close | po.approve / po.create / po.create | decide `{approve, note}` not by the buyer; approval marks the requisition Ordered; cancel `{reason}` only before anything is received; close `{reason}` short-closes a part-received order |
| GET, POST | /receipts?orderId= · /receipts/{id} | view / procurement.grn | `{id, orderId, locationId?, deliveryNote, notes, lines[{orderLineId, qtyAccepted, qtyRejected, rejectReason, lot?, expiry?}]}` → GRN (number shared with stock receipts); accepted stock into the store at order price (Dr inventory / Cr GRNI via the stock journal), accepted services Dr expense / Cr GRNI (journal source GRN); no more than outstanding + over-receipt %; rejections need a reason |
| GET, POST | /returns?orderId= | view / procurement.grn | `{id, receiptId, reason, lines[{orderLineId, qty}]}` stock lines only, up to what that GRN brought in less earlier returns; stock out as PurchaseReturn (Dr GRNI / Cr inventory); the already-invoiced part raises a debit note (DN-, Dr AP / Cr GRNI and input tax) |
| GET, POST | /invoices?status=&orderId= · /invoices/{id} | view / procurement.invoice.verify | `{id, orderId, supplierRef, invoiceDate, dueDate?, lines[{orderLineId, qty, unitPrice, taxAmount}]}` → PINV-; qty ≤ received − returned − invoiced; duplicate supplier invoice refused; price or tax outside tolerance → OnHold with reasons, else a bill is raised: Dr GRNI at order price, price difference to purchase price variance, input tax; Cr AP |
| POST | /invoices/{id}/release · /reject | procurement.payment.approve | release `{note}` (not the person who entered it) raises the bill; reject `{reason}` frees the quantities |
| GET | /payables?supplierId= | view | open bills and debit notes (from payables) |
| GET, POST | /payments?status= | view / invoice.verify | `{id, billId, amount, paidFromAccountId, reference, note}` → PRQ-; up to the bill balance less pending requests |
| POST | /payments/{id}/decide · /debit-notes/apply | procurement.payment.approve | decide `{approve, note}` not by the requester; approval pays the bill through payables; apply `{debitNoteId, billId, amount}` sets a debit note off against the same supplier's bill |
| GET, POST, PUT | /suppliers · /suppliers/{id} · /suppliers/{id}/profile | view / procurement.suppliers.manage | suppliers live in payables; profile `{categories, leadTimeDays, rating 0–5, isPreferred, isBlocked, blockReason, notes}`; list adds orders, spend this year (matched invoices before tax), on-time %, average days to first delivery, return rate, amount owed |
| GET | /price-history?itemId=&supplierId=&search= | view | order, invoice and quote prices, newest first |
| GET, POST, PUT, DELETE | /budgets?year= · /budgets/{id} | view / accounting.budgets.manage | `{department, year, month?, amount, notes}` one per department and period; committed = approved requisitions not ordered + open orders not yet invoiced; spent = matched invoices (before tax) |

Accounts payable bills (`IPayablesGateway`, Accounting.Contracts) can now be debit notes (negative, numbered DN-), which cannot be paid but are set off against bills. Purchase returns (`MovementKind.PurchaseReturn`, numbered RTN-) post against GRNI. New account 5050 Purchase price variance (mapping `purchase_variance`) is added to existing charts at start-up.

#### Sprint 3.3 — HR & payroll (`/api/hr`)

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /settings | hr.view | departments, SSNIT %, PAYE bands, non-resident rate, monthly hours, overtime multiplier, late grace, work days, meal allowance and value, default annual leave |
| GET, POST, PUT | /employees?search=&department=&status= · /employees/{id} | hr.view / hr.employees.manage | EMP- number; personal (Ghana Card unique, SSNIT no.), job, type (Permanent/Contract/Casual/Intern), monthly basic or hourly rate (casual), pay method (bank/MoMo/cash with details), SSNIT exempt, non-resident, annual leave, linked login, recurring `payItems[{componentId, amount, percent}]`; list shows on leave / clocked in today |
| POST | /employees/{id}/pin · /badge · /terminate · /reinstate · /structure | hr.employees.manage | PIN 4–8 digits (hashed); new QR badge token; end `{endDate, reason}`; apply a salary structure `{structureId}` |
| GET | /employees/{id}/leave-balances?year= | hr.view | entitlement (annual pro rata in the hiring year), taken, pending, remaining per type |
| GET, POST, PUT | /components · /structures · /shifts · /leave-types · /holidays (DELETE /holidays/{id}) | hr.view / employees.manage (shifts: hr.rosters.manage) | allowances/deductions (taxable flag); grades with basic + items; shifts (overnight allowed, break); leave types (days/year, paid, calendar days, employee entitlement); public holidays (fixed Ghana dates seeded for this and next year, weekend ones observed on Monday) |
| POST | /clock | hr.attendance.clock | `{employeeNumber, pin}` or `{qrToken}`: clocks in (matched to the nearest rostered shift; late beyond the grace) or out (worked minutes less break, overtime beyond the shift end) |
| GET | /attendance?from=&to=&employeeId= · /attendance/summary?from=&to= | hr.view | records; per employee days, rostered days, absences, late days/minutes, hours, overtime (approved) |
| POST | /attendance · /attendance/{id}/overtime · /attendance/import | hr.attendance.manage | manager record/correction `{id, employeeId, clockIn, clockOut?, reason}`; approve overtime `{approve}`; biometric punches `{punches[{employeeNumber, at}]}` (first/last of the day; recorded days skipped; unknown numbers listed). Months with approved payroll are locked |
| GET, PUT, POST | /roster?from=&to=&department= · /roster · /roster/copy | hr.view / hr.rosters.manage | grid with shifts, approved leave and holidays; set cells `{cells[{employeeId, date, shiftTypeId?}], clear}`; copy a week `{fromWeek, toWeek}` |
| GET, POST | /leave?status=&employeeId=&year= · /leave | hr.view / hr.leave.approve | HR enters leave for an employee `{id, employeeId, leaveTypeId, from, to, reason}`; working days (or calendar days) less holidays; no overlaps; paid types within the balance |
| POST | /leave/{id}/decide · /cancel | hr.leave.approve | not by the employee or requester; unpaid leave into an approved payroll month refused; started leave cannot be cancelled |
| GET, POST, DELETE | /payroll?year= · /payroll/{id} · /payroll | payroll.view / payroll.run | prepare `{year, month}` for the branch (re-preparing replaces the draft): basic prorated for joiners/leavers and unpaid leave, casual hours × rate, allowances, approved overtime (basic ÷ monthly hours × multiplier), SSNIT on basic, PAYE on taxable pay less employee SSNIT through the bands (flat for non-residents), deductions, charged meals, loan instalments; net never below zero |
| POST | /payroll/{id}/approve · /pay | payroll.approve / payroll.pay | approve (not the preparer): loans reduced, journal Dr salaries + employer SSNIT / Cr SSNIT payable, PAYE payable, staff loans (employee party), other deductions, staff meal recoveries, net pay owed; pay `{paidFromAccountId, date?}`: Dr net pay owed / Cr cash, bank or MoMo |
| GET, POST | /loans?status=&employeeId= · /loans | payroll.view / payroll.run | `{id, employeeId, kind Loan|Advance, amount, instalment, startPeriod (yyyymm), reason}` (one pending per employee; an advance is recovered at once) |
| POST | /loans/{id}/decide | payroll.approve | `{approve, note, paidFromAccountId}` not by the requester/employee; approval pays out (Dr staff loans / Cr money account) |
| GET, POST | /meals?from=&to= · /meals | hr.view / hr.attendance.clock | record by badge or staff number `{id, employeeNumber|qrToken|employeeId, meal}`; one of each meal a day; beyond the daily allowance it is charged |
| GET, POST, PUT | /appraisals · /appraisals/{id} · /appraisals/{id}/share | hr.employees.manage | scores 1–5 per criterion (average is the overall), strengths, improvements, goals; not of yourself; shared ones are read-only |
| GET, POST | /me · /me/clock · /me/leave · /me/leave/{id}/cancel · /me/loans · /me/appraisals/{id}/acknowledge | hr.self (clock: attendance.clock, leave: hr.leave.request) | the signed-in user's linked employee: profile, balances, requests, last month's attendance, next two weeks' roster, payslips of approved runs, loans, shared appraisals |

New accounts: 1150 Staff loans and advances (`staff_loans`), 2530 Other payroll deductions payable (`payroll_deductions`), 4210 Staff meal recoveries (`staff_meals`); payroll keys are now labelled in the posting map.

#### Sprint 3.4 — Vendors & tenants (`/api/vendors`)

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET, POST, PUT | / · /{id} | vendors.view / vendors.manage | `{code, name, businessType, contact, phone, email, tin, bank, account, momo, isActive, notes, outletIds, userIds}`; an outlet or login belongs to one vendor; linked logins need an outlet. List shows outlets, current contract, balance (issued statements not yet settled) and last statement |
| POST, PUT | /{id}/contracts · /{id}/contracts/{contractId} · …/terminate | vendors.manage | VC- number; rent (Monthly/Quarterly/Annual), revenue share %, minimum monthly commission, commission before tax or on everything collected, security deposit; no two active contracts overlapping; terms frozen once a statement is issued under it; end `{date, reason}` |
| POST, GET, DELETE | /{id}/documents · /{id}/documents/{docId} | vendors.manage / vendors.view | upload `{id, name, kind, contentType, data (base64, ≤ 5 MB), expiresOn}`; GET downloads the file |
| GET, POST, PUT | /meters?vendorId= · /meters · /meters/{id} | vendors.view / vendors.utilities | kind Electricity/Water/Gas, serial (unique), unit, rate per unit, fixed charge a month, starting reading |
| GET, POST, DELETE | /readings?vendorId=&from=&to= · /readings · /readings/{id} | vendors.view / vendors.utilities | `{id, meterId, date, reading, rollover?, note}` (idempotent by id): units since the previous reading × rate; readings in date order; a lower reading needs the meter's rollover maximum; only the latest unbilled reading can be removed |
| GET, POST, DELETE | /charges?vendorId=&unbilled= · /charges · /charges/{id} | vendors.view / vendors.manage | one-off charge (+) or credit (−) for the next statement; billed ones are locked |
| GET, POST, DELETE | /statements?vendorId=&status= · /statements/{id} · /statements | vendors.view / vendors.settle | prepare `{vendorId, periodFrom, periodTo}` (re-preparing recalculates the draft): sales and refunds in the vendor's outlets (`ISalesLedger.OutletSalesAsync`), commission = max(share × base, minimum × months), rent prorated by days, unbilled readings and fixed meter charges, unbilled charges; refused over an issued period |
| POST | /statements/{id}/issue | vendors.settle | after the period has ended; recalculates, marks readings/charges billed, posts Dr vendor sales held / Cr commission, rent, utility recoveries, other charges, and Cr due to vendor (or Dr due from vendor); a zero net is settled at once |
| POST | /statements/{id}/settle | vendors.settle | `{id, amount, accountId, date?, reference?}` (idempotent by id) from/into a cash, bank or MoMo account: Dr due to vendor / Cr money, or Dr money / Cr due from vendor; part settlements allowed |
| GET | /accounts | vendors.settle | money accounts for settlements |
| GET | /performance?from=&to= | vendors.view | per vendor: bills, sales, average bill, growth on the previous period of the same length, commission, rent, utilities and other income from issued statements, balance |
| GET | /portal?from=&to= | vendors.portal | the signed-in vendor login's own vendor: details, daily sales, statements (not drafts), readings, charges; 404 for logins not linked to a vendor |

Vendor isolation (`IOutletScope`, implemented by Vendors): a login linked to a vendor (and without `*`) only sells, opens drawers and sees bills, sales reports and drawer sessions in its vendor's outlets; sees only stock locations serving those outlets and cannot change locations; creates and edits only products sold solely in its outlets. The POS snapshot of a vendor outlet leaves out the hotel's all-outlet menu. Sales journals for a vendor outlet move revenue, tax and service charge into 2610 Vendor sales held (party = vendor). New accounts: 1160 Due from vendors (`vendor_receivable`), 2610 (`vendor_sales`), 2620 Due to vendors (`vendor_payable`), 4220 Commission (`vendor_commission`), 4230 Rent (`vendor_rent`), 4240 Utility recoveries (`vendor_utilities`), 4250 Other charges (`vendor_charges`).

#### Sprint 3.5 — Maintenance & assets (`/api/maintenance`, `/api/assets`)

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /maintenance/settings · /rooms · /technicians · /accounts · /dashboard | ticket.create (technicians: maintenance.view; accounts: maintenance.manage) | categories, response hours by priority, schedule lead days; rooms from the front desk; users holding maintenance.manage; dashboard raises due preventive tickets first |
| GET, POST | /maintenance/tickets?status=&includeDone=&assetId=&assignedTo=&category=&mine=&overdue=&search= · /tickets/{id} · /tickets | maintenance.ticket.create | create `{id, title, description, category, priority, location?, roomId?, assetId?, blockRoom, blockUntil?, assignTo?, photos[{name, contentType, data}]}` (idempotent; ≤ 6 photos of ≤ 3 MB); due = reported + response hours; blocking a room (managers only) takes it out of order through the front desk and is refused over a booking; without maintenance.view a user sees only tickets they reported or hold |
| GET, POST | /tickets/{id}/photos/{photoId} · /tickets/{id}/photos · /notes · /close | ticket.create | close `{reopen, note}` by the reporter or a manager once resolved |
| PUT, POST | /tickets/{id} · /assign · /status · /work · /parts · /costs · /block · /resolve | maintenance.manage | status InProgress/OnHold (reason)/Cancelled (reason; not with parts or costs)/Open; work `{minutes, labourCost, note}`; parts `{id, locationId, itemId, qty}` issue stores (Issue movement, ISS- number, posted as stores issued); costs `{id, description, amount, paidFromAccountId?}` paid ones post Dr repairs / Cr money; block `{block, until}` extends or releases; resolve `{resolution}` gives the room back, returns the asset to service and moves a preventive schedule on |
| GET | /maintenance/stock/items?search= · /stock/locations | maintenance.manage | stores for parts |
| GET, POST, PUT | /maintenance/schedules · /schedules/{id} · POST /schedules/generate | maintenance.view / manage | every N days and/or N meter units of an asset with a meter; due when the date (less lead days) comes or the meter has run the interval; generate raises one preventive ticket per due schedule |
| GET, POST, PUT | /maintenance/meters · /readings?meterId=&from=&to= · /fuel?assetId= | view / manage (readings and fuel: maintenance.meters) | property meters (Electricity/Water/Gas/GeneratorHours/Other) with rate; readings in order with rollover, units × rate, per-day use; fuel `{id, assetId, date, litres, unitPrice, meter, supplier, paidFromAccountId?}` moves the asset meter on, consumption = litres / units since the previous fill; paid ones post Dr fuel / Cr money |
| GET, POST, PUT | /assets?search=&category=&includeDisposed= · /assets/{id} (with history) · /assets | ticket.create / assets.view / assets.manage | register with cost posted Dr fixed assets / Cr the paying account (or opening equity for existing assets); cost fixed afterwards; salvage, life and start locked once depreciated |
| POST | /assets/{id}/meter · /assets/{id}/dispose | maintenance.meters / assets.manage | dispose `{date, proceeds, accountId?, reason}`: catches up depreciation to the previous month, then Dr accumulated depreciation, Dr money, Cr fixed assets, gain/loss to 4260; refused while tickets are open |
| GET, POST | /assets/depreciation · /assets/depreciation/preview?year=&month= · /assets/depreciation | assets.view / assets.manage | straight line (cost − salvage) / life, catching up missed months, last month takes the remainder; one run per branch and month, in order; Dr depreciation / Cr accumulated depreciation |

#### Sprint 3.5 — Events & banquets (`/api/events`)

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /settings · /dashboard · /calendar?from=&to= · /availability?start=&end=&eventId= · /accounts | events.view | deposit %, quote validity, prices incl. tax, balance due days, active taxes; availability per venue with the clash and the cheapest of hourly / half-day (≤ 5 h) / full-day rates |
| GET, POST, PUT | /venues · /venues/{id} · /packages · /packages/{id} | events.view / events.manage | venues with seated/standing capacity, rates and set-up buffer; packages of items priced per guest or fixed, minimum guests |
| GET, PUT | /?status=&from=&to=&search= · /{id} | events.view / events.quote | upsert `{id, title, kind, client…, guests, startAt, endAt, notes, packageId, discount, venues[{venueId, startAt, endAt, layout}], lines?[{category, description, qty, unitPrice, perGuest}], staff?, instalments?}`: lines default to the package's; capacity checked; quoted/confirmed bookings must stay clear of other held bookings (with the venue buffer); custom instalments must add up to the total |
| POST | /{id}/quote | events.quote | Enquiry/Quoted → Quoted; holds the venues (clash refused); valid for the configured days |
| POST | /{id}/confirm | events.manage | `{waiveDeposit, note}`: needs the deposit paid unless an events.settle user waives it with a reason; expired quotes must be re-issued |
| POST | /{id}/payments | events.settle | `{id, amount, accountId, date?, reference?}` idempotent; before the invoice Dr money / Cr event deposits; after it Cr event receivables up to the balance; negative = refund (of a cancelled event's money beyond the fee, or an overpayment) |
| POST | /{id}/expenses | events.manage | `{id, date, category, description, amount, paidFromAccountId?}`; paid ones post Dr event direct costs / Cr money |
| POST | /{id}/invoice | events.settle | confirmed events from their start date; `{finalGuests?}` reprices per-guest items; EVI- number; Dr event deposits (applied) + Dr event receivables (rest) / Cr events revenue and each tax |
| POST | /{id}/cancel | events.manage | `{reason, fee}` before the invoice; the fee (≤ paid) moves from deposits to cancellation fees |

New accounts: 1130 Event receivables (`event_receivable`), 1510 Accumulated depreciation, 2320 Event deposits, 4070 Events revenue (`revenue.events`), 4260 Gain or loss on disposal, 5060 Event direct costs, 6150 Depreciation; keys added to existing accounts: 1500 `fixed_assets`, 6020 `utilities`, 6030 `fuel`, 6040 `repairs`. FrontDesk.Contracts gained `IRoomBlocks`; Inventory.Contracts' `IPurchaseStock` gained `IssueAsync` and `LocationsAsync`.

#### Sprint 3.6 — Financial statements (`/api/accounting`, continued)

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /statements/income?from=&to=&compare=previous\|year&costCentreId=&budget= | accounting.statements.view | revenue, cost of sales (expense accounts with sub-type cost of sales), operating expenses, gross and net profit with margins; optional comparison period, cost-centre filter and prorated budget; closing journals are excluded |
| GET | /statements/balance-sheet?asOf=&compareAsOf= | accounting.statements.view | current / non-current assets (fixed assets and accumulated depreciation), liabilities, equity with "results of earlier years not yet closed" and "profit for {year} to date"; `balanced` flag |
| GET | /statements/cash-flow?from=&to= | accounting.statements.view | direct method: each journal's net cash under operating (by source), investing (asset purchases and disposals, manual journals touching fixed assets) or financing (manual journals touching equity); opening + change = closing; per cash account start and end |
| GET | /statements/departments?from=&to= | accounting.statements.view | profit by cost centre plus "not assigned", with budget; a line belongs to the centre named on it, else its outlet's, else its journal source's |
| GET, POST, PUT | /cost-centres · /cost-centres/{id} | accounting.view / accounting.chart.manage | `{code, name, outletId?, sources[], isActive, notes}`; an outlet or source belongs to one active centre; journal lines (manual and reversals) carry `costCentreId` |
| GET | /budgets?year=&costCentreId= | accounting.statements.view | 12 months per income/expense account with last year's actual |
| PUT | /budgets | accounting.budgets.manage | `{year, costCentreId?, lines[{accountId, months[12]}]}` replaces those accounts' budget |
| POST | /budgets/seed | accounting.budgets.manage | `{year, costCentreId?, fromYear, upliftPercent}` from another year's monthly actuals |
| GET | /year-end | accounting.periods.manage | per year: revenue, expenses, profit, locked months, drafts, closings, whether it can close and why not |
| POST | /year-end/{year}/close | accounting.periods.manage | after the year has ended, with no drafts and earlier years closed: per-branch closing journal (source YearEnd, 31 Dec, YE{year}) moving income and expenses to retained earnings, all 12 months locked |
| POST | /year-end/{year}/reopen | accounting.periods.manage | `{reason}`; refused while a later year is closed; reverses the closing journals (YearEndReopen) and reopens December |

#### Sprint 4.1 — CRM & loyalty (`/api/crm`)

The guest record stays with the front desk (`IGuestDirectory` in FrontDesk.Contracts); CRM keeps one profile per guest (same id) with loyalty, preferences, consent and history. Floor staff (`crm.view` without `crm.manage`) see phone numbers and e-mails masked.

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /guests?search=&tierId=&members=&sort=spend\|points\|visits&take= | crm.view | cards: tier, membership number, points and their GH₵ value, visits, spend, last visit, preferences; search covers name, phone (any format), e-mail and membership number |
| GET | /guests/card?guestId= \| ?member= | crm.view | the POS/front-desk card |
| GET | /guests/{id} | crm.view | 360° view: contact, consent, points ledger, activity (stays, bills, events, refunds), bookings, vouchers, feedback, messages, next tier and spend to reach it, points expiring in 60 days, possible duplicates (same phone or e-mail) |
| POST, PUT | /guests · /guests/{id} | crm.manage | `{fullName, phone, email, nationality, address, corporateAccountId, notes, birthday, anniversary, preferences (comma list), crmNotes, enrol?, consent?{email, sms, whatsApp, source}}`; a new guest whose phone or e-mail is on file is refused (409) |
| POST | /guests/quick | sales.sell | `{fullName, phone, email, enrol, consentSms, consentWhatsApp, consentEmail}` from the till; same duplicate check |
| POST | /guests/{id}/consent · /enrol | crm.manage | consent needs its source (registration card, phone…); opting in lifts an unsubscribe; enrolment gives an MBR- number (and the welcome points) |
| POST | /guests/{id}/tier · /points | crm.loyalty.manage | `{tierId?, reason}` fixes a tier (null follows spend again); `{id, points, reason}` adds (bonus lot) or takes away points, journalled |
| GET | /loyalty/settings · /loyalty/dashboard | crm.view | members, points outstanding and their liability, earned/used in 30 days, expiring in 60, repeat rate, tiers, best guests, birthdays and anniversaries in 14 days |
| GET, POST, PUT | /tiers · /tiers/{id} | crm.view / crm.loyalty.manage | `{name, rank, minSpend (12-month), earnMultiplier, isVip, benefits, color, isActive}`; ranks unique among active tiers; VIP tiers set the front-desk VIP flag |
| POST | /upkeep | crm.loyalty.manage | expires points and vouchers past their date, moves tiers, queues today's birthday/anniversary greetings (also runs hourly) |
| GET | /vouchers?status=&search= · /vouchers/lookup?code= · /vouchers/{id} | crm.view | codes GV-XXXX-XXXX (typed with or without dashes) |
| POST | /vouchers | crm.loyalty.manage | `{id, kind: Gift\|Promotional, value, price, paidFromAccountId, guestId?, issuedToName?, expiresOn?, note?}`: gift → Dr money (and the discount to loyalty cost) / Cr 2310; promotional → Dr 6160 / Cr 2310 |
| POST | /vouchers/{id}/cancel | crm.loyalty.manage | `{reason, refundFromAccountId}` unused vouchers only; reverses the issue |
| GET, POST, PUT | /coupons · /coupons/{id} | crm.view / crm.loyalty.manage | `{code, description, discountType: Percent\|Amount, discountValue, minSpend, maxDiscount?, validFrom?, validTo?, usageLimit?, perGuestLimit?, membersOnly, isActive}` |
| POST | /coupons/check | crm.view | `{code, guestId?, subtotal}` → discount or the reason it cannot be used |
| GET | /feedback?status=&kind=&department=&open=&search= · /feedback/{id} | crm.view | staff without crm.manage see what they logged |
| POST | /feedback | crm.view | `{id, kind: Compliment\|Complaint\|Suggestion\|Survey, channel, department, rating 1–5?, subject, details?, reference?, guestId?, guestName?, contact?}`; FB- number; complaints due within `crm.feedback.response_hours`; compliments close at once |
| POST | /feedback/{id}/assign · /resolve | crm.manage | `{userId?, status?}`; `{resolution, goodwillVoucher? (needs crm.loyalty.manage), close}` |
| GET | /feedback/dashboard · /feedback/departments · /staff | crm.manage / crm.view / crm.manage | |
| GET, POST, PUT | /campaigns · /campaigns/{id} | crm.campaigns.send | `{name, kind: Manual\|Birthday\|Anniversary, channel: Sms\|WhatsApp\|Email, subject?, body ({first_name} {name} {points} {points_value} {tier} {membership} {hotel} {unsubscribe}), audience?{tierId, membersOnly, lastVisitWithinDays, noVisitForDays, minSpend, birthdayMonth, preference}}` |
| GET | /campaigns/{id}/preview | crm.campaigns.send | matching, reachable (consented with an address), no consent, no address, sample names, the message as the first guest gets it |
| POST | /campaigns/{id}/send · /on · /off · /test | crm.campaigns.send | send queues one message per consenting guest, once; greetings are switched on/off; `/test {to}` sends to your own address |
| GET, POST | /messages?campaignId=&status= · /messages/{id}/retry · /messages/send-now · /messaging/status | crm.manage / crm.campaigns.send | |
| GET | /api/public/crm/unsubscribe?t= | anonymous | the link in marketing e-mails; stops all marketing to the guest |

POS (`/api/orders`): `customerId` and `couponCode` on the bill (the coupon sets the bill discount, re-checked on every save, no discount right needed); payment methods `Points` (members on the bill; amount in GH₵, whole points rounded up; from `crm.loyalty.min_redeem`) and `Voucher` (`reference` = code); neither can pay more than is due or carry a tip; reversing such a payment gives the points or voucher balance back. Bills with a guest raise `CustomerActivity` (Crm.Contracts) when paid (spend excludes room charges, points, vouchers and complimentary) and when refunded; check-out and event invoices raise it too (events have `guestId`). New accounts 2330 Loyalty points outstanding (`loyalty_liability`, `pay.Points`), 4270 Expired vouchers (`revenue.breakage`), 6160 Loyalty and promotions (`loyalty_cost`).

#### Sprint 4.2 — Online booking, QR ordering, channel manager (`/api/public`, `/api/portal`, `/api/channel/v1`)

Public endpoints need no sign-in and are rate-limited per address (`RateLimits:Public` 120/min, `PublicWrite` 15/min for bookings, enquiries and QR requests, `PublicAssets` 600/min for pictures, `Channel` 300/min). Forms carry a `website` trap field that must stay empty. A guest reaches only what the link or code in hand allows: a booking by its 22-character token, a QR request by its id and access key.

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /api/public/site?branch= | anonymous | the booking site of the branch (code), or the first one open: title, texts, contacts, cover picture, brand colour, what is open, terms, payment instructions, hold hours, room types with photos, other branches |
| GET | /api/public/rooms?branch=&arrival=&departure=&adults=&children= | anonymous | offers per room type × online rate plan: nightly rates, total, taxes, grand total, deposit, rooms free every night (0 = fully booked); online stays are at most 30 nights, arrival today to 500 days ahead |
| POST | /api/public/bookings | anonymous | `{branch, arrival, departure, rooms:[{roomTypeId, ratePlanId, adults, children, quantity}], guest:{fullName, phone, email, nationality}, specialRequests, eta, acceptTerms}` → `{token, number, status}`; a Website reservation through the front desk's own rules (prices, availability lock, deposit); joins a guest record only on the same name plus phone or e-mail; no deposit due → confirmed at once, else held until `HoldUntil` (site hours, never past 18:00 the day before arrival, at least 2 hours); the guest is sent the booking by e-mail (or SMS) |
| GET | /api/public/bookings/{token} | anonymous | the guest's booking: state (Held, Confirmed, Cancelled, Expired, Completed), hold end, rooms, total, deposit due and paid, free-cancellation end, whether it can be cancelled online |
| POST | /api/public/bookings/{token}/cancel | anonymous | `{reason?}` inside the free-cancellation window only (409 after it: contact the hotel); no fee |
| POST | /api/public/enquiries | anonymous | `{branch, kind: Event\|Group\|General, name, phone?, email?, eventDate?, guests?, message}` → 202 |
| GET | /api/public/images/{id} | anonymous | uploaded pictures (cached for a year) |
| GET | /api/public/qr/{token} | anonymous | the code's outlet, label (table or pick-up), whether ordering is on, and the menu: categories and items at the regular price with options (min/max per group) and sold-out flags; vendor outlets list only their own products |
| POST | /api/public/qr/{token}/requests | anonymous | `{kind: Order\|CallWaiter\|Bill, items:[{productId, qty 1–20, modifierIds, notes}], name, phone, note}` → `{id, key, status}`; the cart is priced and checked against the live menu (options within limits, not sold out, ≤ 30 lines/60 items); pick-up orders need name and phone; at most 5 orders waiting per code; a second call/bill request returns the open one; staff are notified (SignalR `qr.request` on the outlet) |
| GET | /api/public/qr/{token}/requests/{id}?k= | anonymous | status for the guest's phone: Pending, Accepted (with the bill number), Rejected (with the reason), Done, Expired (unanswered after 3 hours) |
| GET | /api/portal/overview | portal.view | waiting table requests, unpaid online bookings, bookings in 24 h, new enquiries, channels, failed pushes, set-up state |
| GET, PUT | /api/portal/site?branchId= | portal.view / portal.manage | the site's texts, cover, colour (#RRGGBB), contacts, booking on/off (needs payment instructions), hold hours 1–168, terms, enquiries, QR menus, ordering, send accepted orders to the kitchen; `publicUrl` is `crm.messaging.public_url` |
| GET, POST | /api/portal/images | signed in / portal.manage, catalogue.manage, frontdesk.rooms.manage or portal.qr.manage | `{fileName, dataBase64}` (JPEG, PNG or WebP recognised from the bytes, ≤ 2 MB) → `{id, url}`; use the url for room-type photos (`photos` on room types, up to 8), product pictures (`imageUrl`) and the site cover |
| GET | /api/portal/qr?outletId= | portal.qr.manage | codes with their path `/m/{token}` |
| POST | /api/portal/qr/generate · /qr/pickup | portal.qr.manage | `{outletId}` makes a code for every active table without one (relabels the rest); `{outletId, label}` a pick-up code |
| PUT, POST, DELETE | /api/portal/qr/{id} · /qr/{id}/rotate · /qr/{id} | portal.qr.manage | `{label, isActive}`; rotate gives a new token (old prints stop working); delete keeps codes that have requests (switched off) |
| GET | /api/portal/requests?outletId=&status= | sales.sell | the outlet's requests (waiting ones and the last 12 hours) with the guest's items |
| GET | /api/portal/requests/{id}/bills | sales.sell | open bills on the request's table |
| POST | /api/portal/requests/{id}/accept | sales.sell | `{targetOrderId?, sendToKitchen?}`: claims the request (a second accept gets 409), then puts the items on the table's newest open bill (or the one chosen, or a new dine-in bill; pick-up → new takeaway bill with the name and phone) as the accepting user, through the till's rules (prices, outlet, stock), and sends it to the kitchen/bar if the site says so; on failure the request goes back to waiting |
| POST | /api/portal/requests/{id}/reject · /done | sales.sell | `{reason}` shown to the guest; done closes a call or bill request |
| GET | /api/portal/bookings?state= | portal.view | online bookings with the guest's link |
| POST | /api/portal/bookings/{id}/release | frontdesk.reservations.manage | cancels an unpaid held booking now (as the hold ending would) and tells the guest |
| GET, PUT | /api/portal/enquiries?status= · /enquiries/{id} | portal.enquiries | `{status: New\|Contacted\|Converted\|Closed, staffNote}` |
| GET, POST, PUT | /api/portal/channels · /channels/{id} | portal.manage | `{name, source: BookingCom\|Expedia\|Airbnb\|TravelAgent\|Other, webhookUrl?, pushAvailability, pushReservations, horizonDays 30–400, isActive}`; create (and `/rotate`) returns the API key and webhook secret once |
| GET, PUT | /api/portal/channels/{id}/mappings | portal.manage | `[{kind: Room\|Rate, externalCode, internalId}]`: the channel's codes for our room types and online rate plans |
| GET | /api/portal/channels/{id}/activity | portal.manage | the last pushes and the calls received |
| POST | /api/portal/channels/{id}/push · /test · /api/portal/pushes/{id}/retry · /api/portal/run-now | portal.manage | queue full availability `{from?, to?}`; signed test ping; retry a failed push; run upkeep now (holds, stale requests, pushes) |
| GET | /api/channel/v1/products | X-Api-Key | room types and online rate plans: our code, name, the mapped channel code |
| GET | /api/channel/v1/ari?from=&to= | X-Api-Key | `{event, branch, from, to, currency, roomTypes:[{roomCode, name, rooms, available[], rates:[{rateCode, amounts[]}]}]}` one value per night (rate 0 = closed); with room mappings only mapped types are sent, under the channel's codes; at most 400 nights |
| POST | /api/channel/v1/reservations | X-Api-Key | `{action: new\|modify\|cancel, reference, guest:{name, phone, email, nationality}, rooms:[{roomCode, rateCode, arrival, departure, adults, children, amount?, guestName?}], notes?, amountPaid?, reason?}`; codes resolve through the mappings, then our own codes; `amount` (whole stay) is spread over the nights as sold; the booking is confirmed with no deposit (the channel collected), never refused for lack of rooms (an overbooking comes back as a warning); a repeated "new" for a known reference updates it; cancel waives the hotel's fee; every call is logged on the connection |

Webhooks (`POST` to the connection's address, JSON, 15 s timeout, retried after 1, 2, 4… minutes up to an hour, failed after 12 attempts): `ari.changed` (the ARI body above for the changed nights, merged while waiting) when bookings, blocks, early departures or online rate plans change, and `reservation.changed {event, branch, number, status, source, externalReference, arrival, departure}` for bookings made elsewhere (a channel is not told about its own). Header `X-Osampim-Signature: t=<unix seconds>,v1=<hex HMAC-SHA256 of "t.body" with the webhook secret>`; receivers should recompute it and reject old timestamps.

Front desk: rate plans have `isOnline` (not corporate plans), room types `photos`; reservations raise `ReservationChanged` and `InventoryChanged` (FrontDesk.Contracts) through the outbox. Sales: a bill discount or price level set by a supervisor no longer needs the right again when someone else adds items. CRM: `ITransactionalMessages` queues service messages (no consent needed, once per key) on the same senders.

### Sprint 1.1 — Catalogue & POS

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET/POST/PUT/DELETE | /catalogue/categories | catalogue.view / catalogue.manage | delete refused while products exist |
| GET/POST/PUT/DELETE | /catalogue/products, /{id} | catalogue.view / catalogue.manage | `?search=` matches name, SKU or barcode; prices (levels × outlet × time window) and modifier groups saved with the product; delete = soft |
| GET/POST/PUT/DELETE | /catalogue/modifier-groups | catalogue.view / catalogue.manage | |
| GET | /catalogue/snapshot?outletId= | sales.sell | ETag/304; cached in IndexedDB by terminals |
| GET | /orders?status=&outletId=&from=&to=&search= | sales.sell | paged summaries |
| GET | /orders/{id} · /orders/{id}/receipt | sales.sell | receipt = order + header/footer/paper width |
| PUT | /orders/{id} | sales.sell (+ sales.discount, sales.price_level, sales.void for line voids) | idempotent upsert; client generates the id and line ids; server re-prices every line and recomputes totals; `version` guards concurrent edits (409) |
| POST | /orders/{id}/hold · /resume | sales.sell | |
| POST | /orders/{id}/void | sales.void | reason required; refused once a payment is confirmed |
| POST | /orders/{id}/pay | sales.sell (+ sales.complimentary) | list of payments with client ids (replay-safe); MoMo/card/transfer need a reference; cash over-tender → change; closes when paid ≥ total, else stays open part-paid |

### Sprint 1.2 — Cash sessions, refunds, quotations

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /cash-sessions/current | sales.sell | the terminal's (or cashier's) open session; 204 when none |
| GET | /cash-sessions?outletId=&status=&from=&to= | sales.sell (+ cash_session.view_all for others' sessions) | |
| POST | /cash-sessions | sales.cash_session.open | `{id, openingFloat, notes}`; one open session per terminal |
| POST | /cash-sessions/{id}/movements | sales.sell (pay-out needs sales.open_drawer) | `{id, kind: PayIn|PayOut, amount, reason}` |
| POST | /cash-sessions/{id}/close | sales.cash_session.close | `{countedCash, varianceReason, notes}` → report; reason required above `pos.cash_variance_alert` |
| GET | /cash-sessions/{id}/report | sales.sell | X report while open, Z report when closed |
| POST | /orders/{id}/refunds | sales.refund | `{id, lines[{orderLineId, qty}] | amount, method, reason, reference, restockItems}`; creates RFD-number + negative payment row; `OrderRefunded` event |
| POST | /payments/{id}/reverse | sales.refund | `{reason}`; original → Reversed, negative reversal row; closed order reopens if under-paid |
| PUT | /orders/{id} with `isQuotation: true` | sales.quotations | QUO-number, valid 14 days by default |
| POST | /orders/{id}/convert | sales.sell | quotation → open order with a new ORD-number |

Cash payments are refused without an open session when `pos.require_cash_session` is true (default).

### Sprint 1.3 — Inventory (`/api/inventory`)

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET/POST/PUT | /locations | inventory.view / inventory.manage | one location per outlet; one default store per branch |
| GET/POST/PUT | /items, /items/groups | inventory.view / inventory.manage | base unit + alternative units (factor), reorder levels per location, costing Average/FIFO, batch/expiry flags, optional 1:1 product link |
| GET | /stock?locationId=&search=&group=&lowOnly=&includeZero= | inventory.view | status ok/low/out/negative/over, nearest expiry |
| GET | /alerts?expiryDays=30 | inventory.view | below reorder, expiring batches, negative count |
| GET | /valuation?locationId= | inventory.valuation | Average items at qty × avg; FIFO items from remaining layers |
| GET | /movements?itemId=&locationId=&kind=&from=&to= | inventory.view | append-only ledger with running balance |
| POST | /receipts | inventory.receive | `{id, locationId, supplier, reference, lines[{itemId, qty, unit, unitCost (per unit chosen), lot, expiry}]}` → GRN-number |
| POST | /adjustments | inventory.adjust | kinds Adjustment (±), Opening, Wastage, Damage, Expiry, Breakage; reason required → ADJ-number |
| GET | /documents, /documents/{id} | inventory.view | |
| GET/POST | /transfers, /{id}/approve, /reject, /issue, /receive | transfer.request / transfer.approve / transfer | partial issue and receive; shortfall written off as wastage at destination |
| GET/POST/PUT | /counts, /{id}, /{id}/submit, /reopen, /post, /cancel | inventory.count / count.approve | snapshot at start; variance = counted − snapshot, posted as CountVariance |
| GET/PUT | /recipes?productId=|modifierId=, /recipes/products | inventory.view / inventory.manage | per-unit consumption with yield % |

All posting endpoints take a client `id` and are idempotent. Concurrent changes to the same stock level return 409 (retry).

### Sprint 4.3 — Payment gateways and GRA E-VAT (`/api/payments`)

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /gateway | signed in | `{enabled, provider, mobileMoney, paymentLinks, refunds, networks, manualMoMoAllowed, evatMode}` for the till and desk |
| POST | /charges | sales.sell (Order), frontdesk.reservations.manage (Deposit), frontdesk.folio.post (Folio, Invoice), events.settle (Event) | `{id, purpose, purposeId, purposeRef, amount, channel: MobileMoney\|Link, phone, network}` → charge (Pending, or Failed when the provider refuses). One waiting prompt per phone and bill (409) |
| GET | /charges/{id}?check=true | signed in | asks the provider (at most every 2 s) and returns the charge; `check=false` reads only |
| POST | /charges/{id}/otp | signed in | `{otp}` when `needsOtp` (Paystack `send_otp`) |
| GET | /charges/for/{purpose}/{purposeId} | signed in | charges started for a bill/deposit/folio (resume, or use one already paid) |
| POST | /charges/{id}/refund | payments.manage | sends back money paid but never recorded (claimed charges are refunded from their bill/deposit/folio) |
| GET | /fiscal/{Invoice\|Refund}/{sourceId} | signed in | the GRA stamp (204 when e-invoicing is off) |
| GET | /overview, /charges?status=&from=&to=&q=, /refunds?status=, /settlements, /settlements/preview?upTo=, /einvoices?status= | payments.view | `status=Unapplied`: paid, not recorded |
| POST | /refunds/{id}/complete | payments.manage | `{reference}` for refunds sent by hand (Hubtel) |
| POST | /settlements | payments.manage | `{date, upTo, bankAccountId, netReceived?, reference?, chargeIds?}` → journal Dr bank (net), Dr 6170 fees, Cr 1050 gateway clearing (gross) |
| GET | /callbacks | payments.manage | the callback log |
| GET / POST | /einvoices/{id}, /einvoices/{id}/retry | payments.einvoice.manage | the JSON sent to GRA and its answer; send again |
| POST | /run-now | payments.manage | checks waiting charges and refunds, sends waiting invoices |

Recording a verified charge: add `gatewayChargeId` to the payment — `POST /api/orders/{id}/pay` (`payments[].gatewayChargeId`, amount + tip must equal the charge), `POST /api/frontdesk/reservations/{id}/deposits`, `POST /api/frontdesk/folios/{id}/payments`, `POST /api/frontdesk/invoices/{id}/payments` (purpose `Invoice`), `POST /api/events/{id}/payments` (purpose `Event`; `accountId` not needed, a negative amount with `gatewayChargeId` refunds through the gateway). The charge must be Succeeded (checked with the provider again if needed), for that bill/booking/folio, for exactly that amount, and not used by another payment (400 otherwise); no reference is typed. Refunds: `gatewayChargeId` on `POST /orders/{id}/refunds`, `/reservations/{id}/refunds`, `/folios/{id}/refunds` sends the money back through the provider first (nothing is recorded if it refuses); reversing a gateway payment on an open bill refunds it. Receipts (`GET /orders/{id}/receipt`) carry `fiscal`.

Public: `POST /api/public/payments/{paystack|hubtel|simulated}` — provider callbacks (logged; they only trigger a check with the provider; Paystack's `x-paystack-signature` is verified). `GET/POST /api/public/payments/simulated/pay` — the training gateway's payment page. Booking site: `POST /api/public/bookings/{token}/pay` `{channel, phone, network, email}` (the amount is always the deposit still due), `GET /api/public/bookings/{token}/pay/{chargeId}`, `POST …/{chargeId}/otp`; `GET /api/public/bookings/{token}` includes `pay` when a deposit can be paid online.

### Sprint 5.5 — Facilities, day passes, deleting set-up

| Method | Path | Access | Notes |
|---|---|---|---|
| GET | /api/memberships/facilities | memberships.view | `{id, code, name, description, dayPassEnabled, dayPassPrice, isActive, sortOrder, staffIds, visitsToday}` |
| POST, PUT | /api/memberships/facilities[/{id}] `{code, name, description?, dayPassEnabled, dayPassPrice, isActive, sortOrder, staffIds?}` | memberships.manage | `staffIds` replaces the facility's staff |
| GET | /api/memberships/facilities/staff-options | memberships.manage | users who may check people in |
| GET | /api/memberships/desk | checkin, daypass or view | `{facilities (the ones this user may use), restricted, accounts, canSell, canManage}` |
| POST | /api/memberships/check-in `{code, facility?, facilityId?}` | memberships.checkin | scans a member card **or a day pass**; `facilityId` required when there are facilities (implied when the user has only one); result adds `dayPass`, `facilityName`; `member` is null for a pass |
| GET | /api/memberships/day-passes?on= | checkin, daypass or view | the day's passes (facility staff: their facilities) |
| POST | /api/memberships/day-passes `{id, facilityId, fullName, phone?, validOn?, accountId, reference?}` | memberships.daypass | idempotent on `id`; posts the takings |
| POST | /api/memberships/day-passes/{id}/void `{reason}` | memberships.manage | unused passes only; reverses the takings |
| DELETE | /api/items/{kind}/{id} | the kind's manage permission | kinds: product, category, room-type, room, outlet, terminal, table, area, membership-plan, facility. `{result: deleted/switched-off/already-off, message, usedIn [{what, count}]}` |

Plans gain `facilityIds` (empty = every facility).

### Sprint 5.4 — Simpler set-up

| Method | Path | Access | Notes |
|---|---|---|---|
| GET | /api/setup | anonymous | `{needed, local}` — needed while there are no accounts; local when the caller is on the server PC |
| POST | /api/setup `{businessName, propertyName?, fullName, username, password, pin?, setupCode?}` | anonymous, rate `auth` | creates the Super Administrator and names the company and default branch; `setupCode` (from `setup-code.txt`) required unless on the server PC; 409 once any account exists |
| POST | /api/terminals/join `{deviceName, platform?, deviceKey}` | anonymous, rate `join` (10/min per address) | the device's own key (24–128 letters/digits); returns `{id, code, waitSeconds}`; the same key again returns the same request; managers get an inbox notice |
| POST | /api/terminals/join/{id}/status `{deviceKey}` | anonymous | `{status: pending/approved/declined/expired, terminal?}`; a wrong key reads as expired |
| GET | /api/terminals/join-requests | org.terminals.manage | waiting requests `{id, code, deviceName, platform, ipAddress, requestedAt}` |
| POST | /api/terminals/join-requests/{id}/approve `{outletId, terminalId?, name?, code?}` | org.terminals.manage | new till (next T-number unless `code`) or, with `terminalId`, the device behind that till is replaced; licence limit applies; returns the terminal |
| POST | /api/terminals/join-requests/{id}/decline | org.terminals.manage | |
| GET | /api/system/addresses | org.terminals.manage | `{port, urls}` — this PC's LAN addresses |
| GET | /api/system/remote-access | org.terminals.manage | `{kind: onsite|online, address, local[], tailscale: {installed, signedIn, on, address, network}}` — how this server is reached. Read-only; Tailscale is switched on at the server PC |
| GET | /api/system/update | system.update | `{current, feed, checkedAt, available {version, url, sha256, notes, published, size}, error, phase idle/downloading/backing-up/installing/failed, message, canInstall, cannotInstallReason}` |
| POST | /api/system/update/check | system.update | checks the feed now |
| POST | /api/system/update/install | system.update | 202 and starts download → checksum → backup → silent setup; 409 when there is nothing newer, one is running, or not on Windows |

**Discovery:** UDP 5001, probe `OSAMPIM-DISCOVER-1`, answer `{"app":"osampim","name","id","port","version"}` (settings `Discovery:Enabled`, default on except cloud mode; `Discovery:Port`).
**Command line:** `Osampim.Api.exe migrate` applies migrations and seeds, then exits (non-zero on failure).

### Sprint 5.3 — Hardware and integrations

**Time clocks and room keys (`/api/devices`)** — writes need the licence feature `devices` (Hotel, Group and Enterprise plans).

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /clocks | devices.manage | clocks that called in: `status` Pending / Active / Disabled, `online` (in touch within 30 min), last address, punches, commands waiting |
| PUT | /clocks/{id} | devices.manage | `{name, branchId, lockToIp}` — lockToIp refuses calls claiming to be this clock from any other address |
| POST | /clocks/{id}/accept · /clocks/{id}/disable | devices.manage | only accepted clocks may send punches |
| DELETE | /clocks/{id} | devices.manage | only a clock that never sent punches (409 otherwise: turn it off) |
| GET | /clocks/{id}/commands | devices.manage | add/remove-person commands and whether the clock confirmed them |
| GET | /staff | devices.manage | active staff with their clock number (`pin`), and people who left |
| PUT | /staff/{employeeNumber}/pin | devices.manage | `{pin}` 1–99999999 — match someone already enrolled under another number; 409 if taken |
| POST | /staff/sync | devices.manage | gives clock numbers (the digits of the staff number when free), queues names for the clocks at each person's branch and removals for leavers; `{pinsGiven, queued, removed, clocks}` |
| GET | /punches?day= | devices.manage | punches received that day: `outcome` recorded / repeat / unknown (number not matched) / old (before the clock was accepted) |
| GET | /keys/in-house?branchId= | devices.keys | in-house rooms, working keys, `needsRecut` when the stay was extended past what the keys were cut for |
| GET | /keys/stay/{stayId} | devices.keys | the stay's keys and `encode {room, from, until (local yyyy-MM-ddTHH:mm, until = check-out time on departure), guest (plain ASCII, 24 chars)}` for the lock encoder |
| POST | /keys/stay/{stayId} | devices.keys | `{method: Encoder/Manual, cards: [{cardNumber?}] (1–6), terminal?}` — in-house stays only; at most 8 working keys per stay; a card number working for another room is refused |
| POST | /keys/{id}/close | devices.keys | `{status: Returned/Lost/Voided, reason}` (reason required unless Returned); Lost raises `KeyCardLost` |
| GET | /keys?from&to&status&branchId | devices.keys | the key log |

Keys still working when the guest checks out or moves room become **Expired** ("not handed back") through the FrontDesk event `StayRoomReleased`.

**The clocks' own protocol (`/iclock`, ZKTeco ADMS push)** — no login; the clock is known by its serial number (`SN`), must be accepted under Settings → Devices,
and is rate-limited per address (`RateLimits:Clocks`, default 240 a minute). Plain-text answers.

| Method | Path | Notes |
|---|---|---|
| GET | /cdata?SN=…&options=all | registers a new clock as Pending (at most 20 waiting); answers its options: where its punch log stands (`ATTLOGStamp`), send in real time |
| POST | /cdata?SN=…&table=ATTLOG&Stamp=… | punch lines `PIN \t yyyy-MM-dd HH:mm:ss \t state \t verify …` in the property's local time; 403 until accepted (the clock keeps them and retries); each punch kept once; matched punches become clock-ins and clock-outs (HR `IStaffClock`); answers `OK: n` |
| POST | /cdata?…&table=OPERLOG (or other) | taken and ignored (`OK: n`) |
| GET | /getrequest?SN=… | up to 20 waiting commands `C:seq:DATA UPDATE USERINFO PIN=…\tName=…` / `DATA DELETE USERINFO PIN=…`, or `OK`; a command not confirmed within 10 minutes is sent again |
| POST | /devicecmd?SN=… | `ID=seq&Return=code&CMD=…` lines; Return ≥ 0 is done, below 0 failed |

The `.aspx` forms of these paths are accepted too. Bodies over 1 MB are refused (413).

**Rules, custom fields (`/api/automation`)** — writes need the licence feature `automation` (Group and Enterprise plans).

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /catalogue | automation.manage | triggers with the values each carries (`number`, `text`, `yesno`), roles, active users, branches |
| GET / POST | /rules | automation.manage | `{name, branchId?, trigger, matchAll, conditions: [{field, op, value}] (≤10; ops eq/ne/gt/gte/lt/lte for numbers, eq/ne/contains for text), actions: [1–5], active, cooldownMinutes (0–1440)}` |
| PUT / DELETE | /rules/{id} | automation.manage | |
| POST | /rules/{id}/active?on= | automation.manage | |
| GET | /rules/{id}/runs | automation.manage | the last 100 times it matched: Done / Quiet (inside the quiet time) / Failed, with what it did |
| POST | /rules/test | automation.manage | `{rule, values: {field: text}}` → `{matches, conditions (✓/✗ each), actions (as they would read), problem}`; sends nothing |
| GET | /fields?entity= | signed in | custom field definitions (entity guest, employee, product, supplier, room or member) |
| POST / PUT | /fields(/{id}) | automation.manage | `{entity, label, type: text/number/date/choice/yesno, options[] (choice: 2–30), sort, active}`; the key comes from the label; type is fixed once records have values |
| GET | /values/{entity}/{recordId} | the record's view permission | `{canEdit, fields: [{fieldId, label, type, options, value, updatedAt, updatedByName}]}` |
| PUT | /values/{entity}/{recordId} | the record's edit permission | `{values: {fieldId: text}}`; empty removes; numbers stored with a dot, dates yyyy-MM-dd, yes/no as true/false |

Actions: `{kind: "notify", roleIds, userIds, title, body, severity: info/warning/critical}` (inbox), `{kind: "message", channel: Sms/Email/WhatsApp, to, subject (e-mail), body}`
(through the messaging services, once per event), `{kind: "task", roleIds, userIds, title, body, dueHours (1–720)}` (a follow-up task plus a notice). `{field}` in a title or body is filled
in from the event (amounts as GH₵1,234.50), `{rule}` with the rule's name. Triggers: order.closed, order.refunded, order.voided, payment.reversed, till.closed, reservation.changed,
stay.ended, guest.issue, payment.received, coupon.redeemed, clock.offline, key.lost. Rules act after the event; they never block or change it. A redelivered event acts once.

**Inbox (`/api/inbox`)** — every signed-in user, every plan. New notices are also pushed on the notifications hub as `inbox`.

| Method | Path | Notes |
|---|---|---|
| GET | ?unread=&take= | `{unread, openTasks, items}` |
| POST | /{id}/read · /read-all | own notices only (404 for someone else's) |
| GET | /tasks?done=&all= | my open (or done) follow-up tasks; `all=true` shows everyone's to automation.manage |
| POST | /tasks/{id}/done | `{note?}` (≤ 512) — anyone the task was given to, or automation.manage; 409 when already closed |

**Also:** terminals take `hardware {labelPrinter, labelLanguage zpl/tspl, labelWidthMm 20–120, labelHeightMm 10–200, scalePort, scaleBaud, scaleProtocol continuous/request-w/request-enq,
polePort, poleBaud, customerScreen, lockEncoder}` (returned in the terminal and its bootstrap); products take `soldByWeight` (priced per kg; the till weighs it).

### Sprint 5.2 — Insights (`/api/intelligence`)

Advice only: nothing here changes rates, stock, bills or people's records until a person acts. Writes need the licence feature `intelligence`.
`branchId` is optional everywhere (branch staff always get their own branch; others default to the main branch).

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /status | intelligence.view | `{aiReady, provider}` |
| GET / PUT | /settings | intelligence.manage | `{provider: None/Anthropic/OpenAI, apiKey (write only; empty keeps the saved one), clearKey, model, baseUrl (https; OpenAI-compatible services), shareNames, briefEnabled, briefEmails[], briefHour, maxChangePercent (0–50)}`; returns `apiKeyHint` (last 4), never the key |
| POST | /settings/test | intelligence.manage | a one-word question to the AI service |
| POST | /ask `{question, branchId}` | intelligence.view | answer about the period the question names (yesterday when none); built-in, or from the AI service given the same figures (totals only, no guest or staff names) |
| GET | /ask/history | intelligence.view | the user's last 30 questions |
| GET | /briefs | intelligence.view | the branch's last 14 morning briefs |
| POST | /run | intelligence.manage | the morning work now: yesterday's till flags, price suggestions, yesterday's brief (and e-mail) |
| GET | /forecast/demand | intelligence.view | takings and outlet sales: last 28 days and the next 14 (expected, low, high) |
| GET | /forecast/occupancy | intelligence.view | next 30 nights per room type: rooms, booked, rate, expected occupancy |
| GET | /forecast/purchasing | intelligence.view | items to reorder: on hand, on order, daily use, days left, suggested quantity and cost, reason |
| GET | /pricing?decided= | intelligence.view | open suggestions (or the decided ones) |
| POST | /pricing/refresh | frontdesk.rates.manage | works the suggestions out again |
| POST | /pricing/{id}/apply `{rate?}` / /pricing/{id}/dismiss | frontdesk.rates.manage | apply sets a one-night rate for the room type on the rack plan (replacing an earlier suggested one; channels are told); 409 when already decided |
| GET | /flags?all= | intelligence.flags | till flags (open, or all) |
| POST | /flags/scan?date= | intelligence.flags | checks a day (default yesterday; within 3 months) |
| POST | /flags/{id}/review `{status: Cleared/Confirmed, note}` | intelligence.flags | the note is required |
| GET / POST | /scans | accounting.expense.create | upload `{fileName, contentType, dataBase64}` (PDF, JPEG, PNG, WebP; ≤8 MB) → draft `{supplierName, supplierTin, invoiceNumber, invoiceDate, dueDate, lines[{description, qty, unitPrice, amount, taxAmount}], subtotal, tax, total}`, `method` AI or Text, `supplierId` when matched |
| GET | /scans/options | accounting.expense.create | active suppliers; expense and stock accounts |
| GET | /scans/{id}, /scans/{id}/file | accounting.expense.create | |
| POST | /scans/{id}/bill | accounting.expense.create | `{billId, supplierId or newSupplierName, supplierRef, billDate, dueDate, lines[{description, accountId, amount, taxAmount}], notes}` → an Accounts bill; idempotent by billId |
| POST | /scans/{id}/discard | accounting.expense.create | not after a bill was made |

### Sprint 5.1 — Multi-branch, memberships, licences and the public API

Group report and inter-branch stock (staff, JWT):

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /api/reports/group?from=&to=&format=csv | reports.view | every branch's figures for up to 92 days, totals (takings, occupancy, ADR, RevPAR worked out from sums), days, breakdowns; branch users see only their branch |
| GET | /api/inventory/locations/other-branches | inventory.view | other branches' active stores, to send stock to or ask stock from |
| POST | /api/inventory/transfers | inventory.transfer.request | a transfer may now go to (or come from) another branch's store; `TransferDto` adds `fromBranchId, toBranchId, interBranch`. The sending branch approves and issues (moves `BranchOut`), the receiving branch receives (`BranchIn`); both post through **1240 Goods in transit between branches** |

Memberships (`/api/memberships`; writes need the licence feature `memberships`):

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /summary | memberships.view | active, renewal due, lapsed, pending, cancelled, renewing this week, unpaid, collected this month, visits today |
| GET / POST / PUT | /plans, /plans/{id} | view / memberships.manage | `{code, name, description, price, joiningFee, periodMonths: 1/3/6/12, visitsPerPeriod (0 = unlimited), benefits[], isActive, sortOrder}` |
| GET | /members?search=&status=&planId= | memberships.view | search by name, number, card code, phone, e-mail |
| GET | /members/{id} | memberships.view | member, invoices, payments, last 30 visits, visits used/left this period |
| POST | /members | memberships.manage | `{id, planId, guestId?, fullName, phone, email, startOn?, autoRenew, notes}` — idempotent by id; links (or adds) the shared guest record; first invoice includes the joining fee; status `Pending` until paid |
| PUT | /members/{id} | memberships.manage | contact, plan (from the next invoice), auto-renew, notes |
| POST | /members/{id}/renew, /members/{id}/cancel `{reason}` | memberships.manage | renew raises the next period's invoice (rejoin after a lapse or cancellation); cancel voids unpaid invoices |
| POST | /invoices/{id}/void | memberships.manage | unpaid open invoices only |
| GET | /accounts | memberships.view | cash, bank and mobile money accounts |
| POST | /payments | memberships.manage | `{id, invoiceId, amount, accountId, reference, date?}` — idempotent; Dr the account, Cr 4080 Membership fees; a fully paid invoice extends `paidThrough` (a lapsed member's period starts on the day they pay) |
| POST | /invoices/{id}/charge `{id, channel: MobileMoney/Link, phone, network, email}` | memberships.manage | starts a gateway charge (purpose `Membership`); `/api/payments/charges` works too |
| POST | /invoices/{id}/charges/{chargeId}/check | memberships.manage | asks the provider; a succeeded charge is recorded at once (also recorded by itself when the gateway confirms) |
| POST | /check-in `{code, facility}` | memberships.checkin | card code (any case, dashes ignored) or member number; refuses pending, lapsed or cancelled members and used-up visit allowances; a second scan within 2 minutes is the same visit |
| POST | /run | memberships.manage | the hourly renewal run now: renewal invoices `memberships.remind_days` (7) before the period ends, one SMS (or e-mail) reminder per invoice with a payment link when the gateway has links, then past due → lapsed after `memberships.grace_days` (7) |

Platform (`/api/platform`, `/api/branding`):

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /api/branding, /api/branding/logo | anonymous | `{productName, shortName, logoUrl, primaryColor, supportEmail, supportPhone, supportUrl, showPoweredBy, whiteLabel}`; the logo is PNG/JPEG/WebP only |
| PUT | /api/platform/branding | system.branding.manage | `{productName, shortName, logoDataUrl, removeLogo, primaryColor (#RRGGBB), support…, showPoweredBy}`; renaming or hiding "Powered by" needs the `whiteLabel` feature |
| GET | /api/platform/licence | signed in | status (Trial, Active, Grace, Expired, TrialEnded), plan, customer, expiry, days left, limits, features, what is in use |
| PUT | /api/platform/licence `{licence}` | system.licence.manage | installs a licence (`OSL1.…`, checked offline against the vendor key built into the server) |
| GET / POST | /api/platform/api-keys | system.api.manage | `{name, scopes[], branchId?, expiresOn?}` → `{key, secret}` (secret shown once; only a SHA-256 is kept) |
| POST | /api/platform/api-keys/{id}/revoke | system.api.manage | |
| GET / POST / PUT / DELETE | /api/platform/webhooks, /webhooks/{id} | system.api.manage | `{name, url (https, public; http/local only with Platform:AllowLocalWebhooks), events[], active}`; create returns the signing secret once |
| GET / POST | /webhooks/{id}/deliveries, /webhooks/{id}/test, /webhooks/deliveries/{id}/retry, /webhooks/run | system.api.manage | last 50 deliveries; ping; send again; send what is due now |

Writes to a module outside the licence answer **402** `{"title": "Not licensed"}`; adding a branch, active user or terminal beyond the licence answers 402 `"Licence limit"`. Reads, selling, stock, reports and guests' check-out and payments are never blocked.

Public API v1 (`/api/v1`; `Authorization: Bearer osp_…` or `X-Api-Key`; licence feature `publicApi`; rate limit `RateLimits:Api`, 300/min per key; 401 bad key, 403 missing scope):

| Method | Path | Scope | Notes |
|---|---|---|---|
| GET | /me | any | key name, scopes, company, branch |
| GET | /outlets, /outlets/{id}/menu | catalogue.read | active outlets of the key's branch; the menu as the QR menu shows it |
| GET | /room-types | rooms.read | room types and online rate plans |
| GET | /availability?arrival=&departure=&adults=&children= | rooms.read | offers per room type and plan with nightly prices, totals and deposit |
| POST | /reservations | reservations.write | `{reservationId, arrival, departure, rooms: [{roomTypeId, ratePlanId, adults, children}], guest: {fullName, phone, email, nationality}, specialRequests, eta}` — same rules as the booking site |
| GET | /reservations/{id} | reservations.read | the booking as the guest sees it |
| GET | /members/{code} | memberships.read | `{memberId, number, code, fullName, plan, status, paidThrough, visitsLeft, mayEnter}` — for door systems |
| GET | /reports/daily?from=&to= | reports.read | up to 31 days of the key's branch's figures and breakdowns |

Webhooks: `POST` JSON `{id, event, occurredAt, data}` with headers `X-Osampim-Event`, `X-Osampim-Delivery` (the id; deliveries can repeat), `X-Osampim-Signature: t=<unix>,v1=<hex HMAC-SHA256(secret, "<t>.<body>")>`. Receivers should recompute the signature and refuse timestamps older than 5 minutes. Events: `reservation.changed`, `order.closed`, `order.refunded`, `payment.received`, `membership.changed`, `membership.payment`, and `ping` (test). Any 2xx is success; otherwise retried after 1 min, 5 min, 30 min, 2 h, 6 h; 20 failures in a row switch the webhook off.

### Sprint 4.5 — Cloud management (`/api/cloud`)

Property servers to the hub (no user; `Authorization: Bearer osk_…` site key; rate limit `RateLimits:Cloud`, 120/min): `POST /api/cloud/ingest/hello` → `{siteId, siteName, company}`;
`POST /ingest/heartbeat` `{appVersion, branchName, branchCode, currency, timeZone, sentAt, now: {"now.*": n}, backup: {lastRunAt, nextRunAt, lastError, offsiteTarget, encrypted, lastOffsiteAt, offsiteError}}`;
`POST /ingest/snapshots` `{snapshots: [{date, metrics: {"sales.total": n, …}, breakdowns: [{key, label, value}]}]}` (≤ 40 days; a day sent again replaces it). 401 for a missing, wrong, replaced or cut-off key; 404 when the server is not a hub.

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | /overview?date= | cloud.view | every active property's figures for the day (with occupancy, ADR, RevPAR, average bill, total takings worked out), totals, open alerts, 14-day trend |
| GET | /sites/{id}?from=&to= | cloud.view | daily series (30 days by default), totals, the last day's breakdowns, health, alerts |
| GET / POST | /alerts?open=&siteId=, /alerts/{id}/ack | cloud.view | alerts open and clear themselves; acknowledging records who saw it |
| GET / POST / PUT | /sites, /sites/{id} | cloud.manage | add (returns the key once) / rename |
| POST | /sites/{id}/key, /sites/{id}/revoke | cloud.manage | new key (old one stops; restores a cut-off property) / cut off |
| GET / PUT / DELETE | /link | cloud.manage | this server's link: `{hubUrl, key}` checks both with the hub, then reports at once |
| POST | /link/push | cloud.manage | report now |

Figures (`ISiteMetricsSource` per module): sales.total/bills/covers/tax/discounts/refunds/refund_count/voids/void_total, cash.variance/sessions/short_sessions, rooms.total/available/out_of_order/occupied/revenue/revenue_estimated/other_revenue/arrivals/departures, payments.gateway/gateway_fees/gateway_count, events.held/received, online.bookings/booking_value, maint.reported/resolved, staff.attended/late; breakdowns sales.outlet and sales.method; live: now.open_bills, in_house, guest_requests_open, folio_balance, gateway_unapplied, maint_open/overdue/urgent, staff_on_duty, terminals, terminals_seen, offline_pending, offline_failed, guest_orders_waiting, outbox_backlog.

`POST /api/system/backups/test-offsite` (system.backups.manage) writes, lists and deletes an encrypted test file off-site; `GET /api/system/backups` adds `offsiteTarget, encrypted, lastOffsiteAt, lastOffsiteFile, lastOffsiteBytes, offsiteError`; `GET /api/system/info` adds `cloudHub`.

### Sprint 4.4 — Guest and staff portals

Guest stay page (public, rate-limited; the 22-character link made at check-in is the only key; works while in house and 3 days after check-out, read-only then):

| Method | Path | Notes |
|---|---|---|
| GET | /api/public/stay/{token} | room, dates, Wi-Fi, check-out time, bill lines and balance, `payOptions` (null when nothing is due), requests, room-service orders, hotel guide |
| POST | /api/public/stay/{token}/requests | `{id, kind, details, requestedFor}`; kind Cleaning/Towels/Amenities/Turndown (opens or adds to a housekeeping task, lifts DND), Maintenance (opens a High maintenance ticket with the request's id), LateCheckout/WakeUp/Transport (need a time), Concierge, Checkout. Repeating the id returns the same request; 10 open at most |
| POST | /api/public/stay/{token}/requests/{id}/cancel | only while New |
| PUT | /api/public/stay/{token}/dnd | `{on}` |
| POST / GET / POST | /api/public/stay/{token}/pay, …/pay/{chargeId}, …/pay/{chargeId}/otp | the amount is the balance now (purpose `GuestFolio`); recorded on the folio when the gateway confirms (page, callback or background check), once |
| GET / POST | /api/public/stay/{token}/menu, …/orders | room service from the site's room-service outlet; `{id, items, note}` lands in that outlet's guest orders labelled "Room 204 · Name" |

Staff: `GET /api/frontdesk/stays/{id}/guest-link?renew=` and `POST …/guest-link/send` (frontdesk.checkin); `GET /api/frontdesk/stay-requests?status=Open|Done|Declined`, `PUT /api/frontdesk/stay-requests/{id}` `{status: InProgress|Done|Declined, response}` (frontdesk.view; a decline needs the response). `GET/POST/PUT/DELETE /api/portal/guide[/{id}]` (view: portal.view, change: portal.manage). `PUT /api/portal/site` also takes `wifiName, wifiPassword, checkoutTime (HH:mm), roomServiceOutletId`.

Staff portal (`/api/hr`): `GET /me/portal` (notices, unread count, swaps, details changes, colleagues), `POST /me/notices/{id}/read?acknowledge=`, `POST /me/swaps` `{kind: Swap|Cover, date, colleagueId, reason}`, `POST /me/swaps/{id}/accept|decline|cancel`, `POST /me/profile-changes` (only changed fields), `POST /me/profile-changes/{id}/cancel` — all hr.self. `GET/POST/PUT/DELETE /notices`, `GET /notices/{id}/readers` (hr.announcements.manage); `GET /swaps?status=`, `POST /swaps/{id}/decide` `{approve, note}` (hr.rosters.manage; the roster is checked again and changed for both); `GET /profile-changes?status=`, `POST /profile-changes/{id}/decide` (hr.employees.manage; applied to the employee).

## Planned endpoint groups (added per sprint; each ships with Swagger schemas and tests)

| Sprint | Group | Key endpoints |
|---|---|---|
| 2.x | /catalogue (cont.) | recipes/BOM (1.3), promotions, combos |
| 2.4 | /print-jobs | server-side printing to network kitchen printers (tablets without the desktop app) |
| 4.x | /reports/schedules | scheduled e-mailed reports (server-side PDF/XLSX rendering) |
| 2.4 | /kitchen | tickets by station, acknowledge/bump/ready/served, priority; /bar tabs, measures, wastage |
| 2.5 | /housekeeping | tasks, assignments, checklists, inspections, room-status, lost-found, minibar; /laundry orders |
| 4.2 | /public | public booking & QR ordering (separate anonymous surface with its own rate limits) |
| 5.x | /intelligence, /branches/consolidated | assistant queries, forecasts; consolidated reports; public API keys |

## Sprint 5.6

| Method | Path | Permission | Notes |
|---|---|---|---|
| GET | `/api/frontdesk/day-use` | `frontdesk.view` | Open day uses, those finished in the business day, packages on sale, free rooms (with why a room is not offered), takings |
| POST | `/api/frontdesk/day-use` | `frontdesk.checkin` | `{ id, roomId, packageId, guestName, phone?, idNumber?, method, reference?, note? }`; the same `id` again changes nothing |
| POST | `/api/frontdesk/day-use/{id}/extend` | `frontdesk.checkin` | `{ id, packageId, method, reference? }` |
| POST | `/api/frontdesk/day-use/{id}/end` | `frontdesk.checkout` | Frees the room; housekeeping task |
| POST | `/api/frontdesk/day-use/{id}/void` | `frontdesk.folio.adjust` | `{ reason }`; only in the open business day |
| GET/POST/PUT/DELETE | `/api/frontdesk/day-use/packages[/{id}]` | `frontdesk.view` / `frontdesk.rates.manage` | `{ name, hours (1–23), price, roomTypeId?, isActive, sortOrder }` |
| GET | `/api/inventory/returnables` | `inventory.view` | Returnables, balances by supplier, recent entries |
| POST/PUT | `/api/inventory/returnables[/{id}]` | `inventory.manage` | `{ code, name, depositValue, isActive, sortOrder }` |
| POST | `/api/inventory/returnables/movements` | `inventory.receive` | `{ id, containerId, supplier, kind: Received|Returned|Lost, quantity, depositAmount, date?, reference?, note? }` |
| POST | `/api/inventory/returnables/movements/{id}/void` | `inventory.manage` | Takes an entry back |
| GET | `/api/accounting/reports/tax-return?year=&month=` | `accounting.view` | The month's tax accounts from posted journals |

