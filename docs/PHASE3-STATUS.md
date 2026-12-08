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
