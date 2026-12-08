# Phase 3 — Business administration: status

## Sprint 3.1 — Accounting core (added 8 Dec 2026)

### Backend
- New `Accounting` module (schema `accounting`, own migrations) and `Accounting.Contracts` (`IJournalPoster` for later modules).
- Chart of accounts seeded for a Ghanaian hotel/restaurant (cash, bank, MoMo, card clearing, guest ledger, city ledger, inventory, input tax; AP, GRNI, VAT, Tourism Levy, NHIL, GETFund, service charge, tips, advance deposits, vouchers, salaries/SSNIT/PAYE; equity; room, F&B, minibar, laundry, other guest services, fees, allowances; cost of sales, stock losses, variances; operating expenses) with headings, kinds and balances; editable, with guards (no type change once posted, no deactivating a mapped account).
- Posting map (key → account) with fallbacks and a suspense account; revenue by product category and tax by code.
- General ledger: balanced, numbered (JV- per branch) journals; idempotent automatic sources (unique source key); line merging; parties (supplier, company) on lines; manual drafts, post, delete draft, reverse.
- Automatic journals: sales (`ISalesLedger` in Sales.Contracts), refunds, drawer variances, stock movements by window (`IStockLedger` in Inventory.Contracts, background worker every 10 minutes plus "post now"), night-audited front-office days (`IFrontOfficeLedger` in FrontDesk.Contracts).
- Periods: lock/reopen; locked months refuse manual postings and push automatic ones to the next open day.
- Payables: suppliers, bills with input tax, part payments from money accounts, void; receivables and payables ageing (company invoices come from the front desk).
- Petty cash: funds are accounts of kind PettyCash; vouchers with approval by another person; top-ups.
- Bank reconciliation: statement import with duplicate skipping, auto-match, manual multi-line match, unmatch, posting bank-only lines, sign-off with unpresented/uncredited items, history.
- Reports: trial balance (with retained earnings for earlier results), account/heading ledger with running balance, ageing.
- Migration Accounting `20261208140000_Initial`. Tests: `AccountingMath` (sale, refund, front-office and stock journals balance and hit the right accounts; allocation and tax split; locked-month dating; ageing; bank auto-match) — 53 passing.
- CI smoke (`scripts/smoke-accounting.py`, after the housekeeping smoke): chart and map seeded, automatic journals from the earlier smoke activity (balanced), front-office day posted once, trial balance balances, manual journal rules and reverse, period lock and reopen, supplier bill with duplicate guard, part and full payment, idempotent payment, overpayment and wrong-account refusal, AP ageing, void rules, petty-cash top-up, self-approval refused, manager approval, insufficient fund, rejection, statement import (and re-import), auto-match, unmatched line blocking reconciliation, bank charge posting, wrong and right statement balances, ledger closing balance.

### Frontend
- **Accounts** area: journals (filters, detail with lines, post/reverse/delete, new/edit journal with live balance check, "post automatic journals now"), chart of accounts by type with balances and editor, account ledger (links from the chart and trial balance, Excel/CSV/PDF), trial balance (export), payables (bills, suppliers, ageing; bill entry with lines and input tax; payment dialog), receivables ageing, petty cash (fund cards, vouchers, approve/reject, top-up), bank reconciliation (pick account, paste statement CSV/Excel rows, auto-match, select and match, post bank charges, reconcile, history), periods (lock/reopen), posting map (all keys plus product categories and taxes).

### Notes
- CI: `ci-workflow.yml` now checks and applies the `AccountingDbContext` migrations; copy it to `.github/workflows/ci.yml`.
- Existing databases keep their roles: give the Accountant and General Manager roles the accounting permissions in Settings → Roles if they were changed. Ledger posting (journal.post) and period locking are kept from the General Manager by design.
- Opening balances are entered as a manual journal against "Opening balance equity". Financial statements, budgets and cost centres come with Sprint 3.6.

## Sprint 3.2 — Procurement (added 8 Dec 2026)

### Backend
- New `Procurement` module (schema `procurement`, migration `20261208160000_Initial`): requisitions, requests for quotation with supplier quotes, purchase orders, goods received notes, supplier returns, supplier invoices (three-way match), payment requests, department budgets, supplier profiles.
- Suppliers and bills stay in Accounting; procurement reaches them through `IPayablesGateway` (Accounting.Contracts): supplier list/save, posting accounts, bills raised from matched invoices, debit notes (negative bills, DN-) for returns after invoicing, payments, and setting debit notes off against bills.
- Stock goes through `IPurchaseStock` (Inventory.Contracts): GRNs become stock receipts at order price, returns become `PurchaseReturn` issues (RTN-); the stock journal posts both against GRNI. Service lines post Dr expense / Cr GRNI through `IJournalPoster`.
- Controls: second-person approval of requisitions, orders above the approval limit, held invoices and payments; quotation threshold with single-source reason; budget warn/block; supplier blocking; over-receipt allowance; invoice tolerance; duplicate supplier invoice guard. All settings are under Settings → System (`procurement.*`).
- Accounting: new account 5050 Purchase price variance (`purchase_variance`); the seeder now adds accounts introduced later to existing charts.
- Tests: `ProcurementMath` (order totals, receiving status with returns, over-receipt, price/tax hold reasons, debit-note quantity after invoicing, budget use, cheapest complete quote) and purchase returns in the stock journal — 61 passing.
- CI smoke (`scripts/smoke-procurement.py`, after the accounting smoke): suppliers, budget over-run warning, requisition self-approval refused, three quotes and award rules, order approval by a second person, quotation rule with single-source reason, part delivery with rejection, over-delivery refused, service journal, invoice matched, duplicate and over-quantity invoices refused, held invoice released by someone else, order closed when fully invoiced, return over the GRN refused, return with debit note set off, payment above balance refused, payment approved by someone else, blocked supplier, supplier stats, price history, budget spent, purchase price variance in the trial balance.

### Frontend
- **Purchasing** area: overview (what needs doing, the rules in force), requisitions (editor with stock/service lines, detail with budget, approve/reject, ask for quotes, order directly), quotations (comparison grid with lowest prices highlighted, quote entry, award), purchase orders (editor, detail with received/returned/invoiced per line, submit with single-source prompt, approve/reject, receive, return, enter invoice with price-difference hints, close short, cancel, print/PDF), receiving (expected deliveries with late flags, GRNs, returns), invoices (hold reasons, release/reject), payments (open bills and debit notes, payment requests, approve & pay, set off), suppliers (performance table, editor with profile, rating, preferred/blocked, price history), budgets (use bars).

### Notes
- CI: `ci-workflow.yml` now also checks and applies `ProcurementDbContext`; copy it to `.github/workflows/ci.yml`.
- Existing databases: check the Procurement Officer, Storekeeper and Accountant roles in Settings → Roles if they were changed. Approvals of orders, invoices on hold and payments are by design not available to the person who raised them.

## Sprint 3.3 — HR & payroll (added 8 Dec 2026)

### Backend
- New `Hr` module (schema `hr`, migration `20261208180000_Initial`): employees with pay items, pay components, salary structures, shifts, roster, attendance, leave types and requests, public holidays, loans and advances, payroll runs with payslips and lines, appraisals with scores, staff meals. Seeds standard components, leave types (Labour Act minimums: 15 days annual, 12 weeks maternity), four shifts and fixed-date Ghana public holidays.
- Payroll rules (`HrMath`, all configurable under Settings → System `hr.*`): SSNIT 5.5% employee / 13% employer on basic; PAYE through the GRA monthly bands from January 2024 on taxable pay less employee SSNIT; 25% flat for non-residents; overtime at basic ÷ 176 h × 1.5; proration for joiners and leavers; unpaid leave by working days; loans and charged meals recovered without taking net below zero.
- Payroll posts through `IJournalPoster`; money accounts are checked through `IPayablesGateway`. Accounting gained Staff loans and advances, Other payroll deductions payable and Staff meal recoveries.
- Separation of duties: leave, loans, payroll approval, appraisals — never by the person concerned or the one who raised it.
- Tests: PAYE bands, payslip (SSNIT, taxable pay, PAYE, net), proration, unpaid leave, overtime, casual pay, exemptions, loan/meal capping, working days, lateness and overtime, overnight shifts, punch pairing, holidays (Farmers' Day, observed days) — 69 passing.
- CI smoke (`scripts/smoke-hr.py`, after the procurement smoke): employee rules, PIN and badge clocking, manager record with lateness and overtime, overtime approval, biometric import, portal leave with balance and overlap checks and second-person approval, loan payout, meals beyond the allowance, payroll checked line by line against the GRA bands, approval by someone else, locked attendance, payment, portal payslip/loan/appraisal acknowledgement, trial balance.

### Frontend
- **People** area: employees (editor with personal, job and leave balances, pay with allowances/deductions and salary structures, PIN, QR badge printing, portal login, end of employment), attendance (records, overtime approval, manager entries, biometric import, summary with absences and lateness), roster (week grid with shift colours, leave and holidays, copy last week), leave (approve/refuse, HR entry), payroll (prepare, payslips, approve, record payment; Excel exports of the register, SSNIT and PAYE schedules and the bank/MoMo list; payslip printing), loans and advances, staff meals (badge scanner), appraisals, setup.
- **Clock in**: terminal page with badge scanning and a staff-number/PIN pad. **My work**: self-service portal (clock in/out, leave balances and requests, shifts, recent clock-ins, payslips, loans, appraisals).

### Notes
- CI: `ci-workflow.yml` now also checks and applies `HrDbContext`; copy it to `.github/workflows/ci.yml`.
- Check the PAYE bands and SSNIT rates against GRA/SSNIT before the first live payroll, and add Easter and the Eids (and any new holidays) in People → Setup each year.
- Existing roles: HR Manager prepares payroll data; payroll approval and payment are with the General Manager and Accountant as set in Settings → Roles. Link each employee to their login for the portal.

## Sprint 3.4 — Vendors & tenants (added 8 Dec 2026)

### Backend
- New `Vendors` module (schema `vendors`, migration `20261208200000_Initial`): vendors with their outlets and logins, contracts (rent by month/quarter/year, revenue share, monthly minimum, deposit), documents kept inline (≤ 5 MB), sub-meters and readings, one-off charges/credits, statements with lines, settlements.
- Statement rules (`VendorMath`): sales collected less refunds; commission on sales before tax or on everything collected, never below the monthly minimum × months covered; rent prorated by days per calendar month; utilities = units since the last reading × rate (meter rollover handled) plus fixed meter charges; net due to the vendor or, if negative, owed by them.
- Vendor isolation through the new shared `IOutletScope`: enforced in Sales (orders, bills, cash sessions, sales reports), Inventory (locations) and Catalogue (product changes, POS snapshot).
- Accounting: vendor-outlet sales go to 2610 Vendor sales held (with the vendor as party) instead of hotel revenue and output tax; issuing a statement posts commission, rent, utility and charge income and the balance due to/from the vendor; settlements post against the chosen money account. Seven new accounts and mapping keys (added to existing companies at start-up). `ISalesLedger.OutletSalesAsync` gives daily sales per outlet.
- Tests: the SRS example (GH₵15,000 at 10% → GH₵13,500), commission before tax and refunds, monthly minimum with rent and utilities leaving the vendor owing, rent periods and proration, meter rollover, vendor sales held in the sales journal — 75 passing.
- CI smoke (`scripts/smoke-vendors.py`, after the HR smoke): vendor with outlet and Vendor-role login (outlet clash refused), contract (overlap refused), document; vendor products confined to their outlet (hotel-menu edits refused), snapshot of the vendor outlet; two backdated bills for GH₵15,000; selling elsewhere refused; vendor sees only own bills and locations; 2610 holds the sales; meter reading (below previous refused) and a levy; statement 15,000 − 1,500 − 300 − 200 = 13,000, re-preparing keeps the draft, an unfinished period cannot be issued, issue posts and locks readings/charges, overlapping period refused, trial-balance accounts checked; over-settlement refused, idempotent part settlement and final settlement clearing 2620; portal and performance.

### Frontend
- **Vendors** area: vendors (editor with details, outlets they run and their logins; contracts with end; documents upload/download with expiry; meters), statements (prepare, recalculate, issue and post, print, pay or receive with part settlements), utilities & charges (enter readings per meter with rollover, readings history, charges and credits), performance (sales, growth, hotel income per vendor, totals).
- **My business** (Vendor role): the vendor portal — sales for any period by day, balance, contract terms, statements with print, meter readings.

### Notes
- CI: `ci-workflow.yml` now also checks and applies `VendorsDbContext`; copy it to `.github/workflows/ci.yml`.
- Set up a vendor: create an outlet of type Vendor (Settings → Outlets), a user with the Vendor role (Settings → Users), then the vendor in Vendors with that outlet and login. The vendor's own POS terminal (or the web POS) sells only their products.
- Vendor sales are collected by the hotel in full (including any tax on them); the vendor accounts for its own taxes on what it is paid out. Check this arrangement against each concession agreement.

## Sprint 3.5 — Maintenance & events (added 8 Dec 2026)

### Backend
- New `Maintenance` module (schema `maintenance`, migration `20261208220000_Initial`): assets, depreciation runs, tickets with photos, history, parts and costs, preventive schedules, property meters and readings, fuel logs.
  - Tickets: anyone with "create ticket" reports a fault (photos compressed on the device), managers assign, technicians log time, take parts from stores (an inventory Issue, costed at average cost) and record outside costs; resolve and close (or reopen) with the full repair history. Response times by priority (Settings → System `maintenance.response_hours`) flag overdue jobs.
  - Rooms: a ticket can take a room out of order through the new `IRoomBlocks` contract (refused over a booking), extend the block, and gives the room back when resolved or cancelled.
  - Assets: register (acquisition posted to fixed assets from a money account or as an existing asset at opening balance), warranties, hour meters/odometers, repair cost to date; monthly straight-line depreciation with catch-up (one run per month, in order); disposal with gain or loss.
  - Preventive: schedules by days and/or meter units; due ones raise assigned tickets (on demand and whenever the dashboard is opened); resolving moves the schedule on.
  - Meters and fuel: property meters with rollover and cost; fuel per generator/vehicle with consumption between fills, moving the asset meter on.
- New `Events` module (schema `events`, migration `20261208230000_Initial`): venues, packages, events with venue bookings, lines, staff, instalments, payments and expenses.
  - Flow: enquiry → quotation (venues held, buffer-aware clash check) → confirmation once the deposit (Settings `events.deposit_percent`) is paid or waived with a reason → final invoice at the final head count → payment of the balance; cancellation with a fee kept from deposits and refunds of the rest.
  - Money: deposits are a liability until the invoice; the invoice applies them and puts the rest in event receivables; revenue and each tax post at invoice; expenses can be paid from a money account. Profitability per event and category (revenue before tax less expenses and staff cost).
- Accounting: 7 new accounts and 4 more mapped keys (see API.md). Inventory accepts Issue movements (ISS- documents) for departments.
- Tests: depreciation (monthly, catch-up, final-month remainder), disposal gain/loss, response hours, due schedules by date and meter, fuel consumption, per-guest pricing, totals with Ghana taxes (exclusive and inclusive), deposit/balance plan and overdue amounts, venue charges, buffer clashes — 86 passing.
- CI smoke (`scripts/smoke-maintenance-events.py`, after the vendors smoke): asset bought from the bank, depreciation preview/run (two months caught up, no double run), urgent room ticket with photo, room block and assignment (replay-safe), receptionist reports but cannot block or manage and sees only their own, work, part from stores, paid contractor cost, resolve/reopen/close, closed tickets locked; meter-based schedule raised by fuel-log hours, one ticket at a time, fuel posting and backwards meter refused; property meter reading; disposal refused with an open ticket, then loss of 8,200 posted; venues, package with minimum, capacity checks, package lines, quote, clash on a second event inside the buffer and a clear venue instead, deposit-gated confirmation, idempotent deposit, expense, invoice at 180 guests with deposits applied and the receivable cleared, overpayment refused, cancellation fee and refunds — each checked against the trial balance.

### Frontend
- **Maintenance** area: overview (counts, attention list, categories), tickets (report with photos from the phone camera, room/equipment/place, room out of order; ticket view with photos, technician, labour, parts from stores, outside costs, block, hold, cancel, resolve, close/reopen, history timeline), assets (register with depreciation preview, history with tickets/fuel/depreciation, dispose; month-end depreciation posting), preventive schedules (raise due tickets), meters & fuel. Staff with only "create ticket" (receptionists, housekeepers) see Maintenance → Tickets for their own reports.
- **Events** area: overview (pipeline, deposits held, unpaid invoices, overdue instalments, coming up, needs action), bookings (editor with package, live venue availability and suggested hire charge, items per guest or fixed, staff, discount; event view with quote/confirm/payment/refund/expense/final invoice/cancel, payment plan, profitability, printing the quotation, confirmation or invoice), two-week venue calendar (click an empty day to start an enquiry), venues & packages.

### Notes
- CI: `ci-workflow.yml` now also checks and applies `MaintenanceDbContext` and `EventsDbContext`; copy it to `.github/workflows/ci.yml`.
- Set the categories, response hours, deposit % and whether event prices include tax under Settings → System (`maintenance.*`, `events.*`). Register existing assets with "Already owned" so their cost goes to opening balances, and post depreciation month by month from the first month they should be depreciated.

## Sprint 3.6 — Financial statements (added 8 Dec 2026)

### Backend
- Accounting migration `20261209090000_StatementsAndCostCentres`: cost centres, budgets, year closings; `journal_lines.cost_centre_id`.
- Statements straight from posted journals: income statement (comparison with the previous period or the same period last year, cost-centre filter, budget and variance), balance sheet (current/non-current split, unclosed earlier results and this year's profit in equity, balance check), cash flow by the direct method (reconciles exactly to the change in cash and bank), and results by department.
- Cost centres: manual journal lines can name one; otherwise lines go to the outlet's centre, then to the centre owning the journal source. Six are seeded (Rooms, F&B, Events, Maintenance, Vendors, Admin).
- Budgets: monthly per income/expense account, whole business or per cost centre, seeded from last year with an uplift; prorated by days in the statements.
- Year end: close a finished year (in order, no drafts) — a closing journal per branch dated 31 December moves profit to retained earnings and locks all twelve months; reopen with a reason reverses it and unlocks December. Month-end closing remains period locking (3.1).
- Tests: cash-flow classification, cost-centre attribution, comparison periods, budget proration, closing lines — 91 passing.
- CI smoke (`scripts/smoke-statements.py`, after maintenance/events): income statement, balance sheet and cash flow agree with the trial balance; departments add up to net profit; budgets save, validate and seed; year-end blocked for the current year, then a past year closed (12 months locked, retained earnings = profit, statements unaffected), reopened, changed and closed again.

### Frontend
- Accounts → **Statements** (income statement, balance sheet, cash flow, by department; Excel and PDF export, ledger drill-down), **Budgets** (12-month grid, "from last year"), **Cost centres**, **Year end**; a cost-centre column in the journal editor.

### Notes
- No CI workflow change this sprint (the accounting context is already checked).
- Check each cost centre's outlet and sources under Accounts → Cost centres before relying on the departmental report.

## Phase 3 complete
Accounting, procurement, HR & payroll, vendors, maintenance & events and financial statements are in place, each posting to one general ledger. Phase 4 (digital expansion) starts with 4.1 CRM & loyalty.

