# Roadmap

Follows the five phases of the *Osampim Hospitality Suite Blueprint* (docs/Osampim_Hospitality_Suite_Blueprint.docx).
Each phase is split into sprints that each end with a working, tested increment. Nothing ships as a
placeholder: a module is either absent from the navigation or fully functional.

| Phase | Sprint | Deliverable | Blueprint areas |
|---|---|---|---|
| **1 Core foundation** | 1.0 ✅ Foundation | Solution, modular monolith, EF Core/PostgreSQL, Identity (users, roles, permissions, PIN), Organisation (tenant, branches, outlets, terminals, taxes, settings), audit, outbox, backups, SignalR, PWA shell, Tauri shell, installers | 01, 19, 18 (part), 21 (part) |
| | 1.1 ✅ Catalogue & POS | Products/menu, categories, modifiers, price levels (regular/VIP/wholesale/promo), barcodes; quick sale screen, hold/resume, discounts, mixed payments (cash/MoMo/card/transfer/complimentary), receipts | 03, 05 (part) |
| | 1.2 ✅ Payments & cash | Cash drawer sessions (float, pay-in/out, blind count, variance with reason), refunds by item or amount, payment reversals, quotations → sales, cashier shift (X/Z) report, ESC/POS printing via the desktop app (Windows spooler + network 9100) with browser fallback, drawer kick | 03, 17, 23 (part) |
| | 1.3 ✅ Inventory | Items, units & conversions, locations, receipts/issues/transfers, batch/expiry, FIFO & weighted average costing, stock counts & variance, recipe deductions, low-stock alerts | 08 |
| | 1.4 ✅ Offline & sync | Terminal outbox replay, idempotent server endpoints, conflict handling, device status, local snapshot refresh | 22 |
| | 1.5 ✅ Basic reports | Sales by period/outlet/cashier, best & slow sellers, margins, stock valuation & movement, exports (PDF/Excel) | 20 (part) |
| **2 Hotel operations** | 2.1 ✅ Rooms & reservations | Room types, floors, rates (seasonal/weekend/corporate), reservation calendar, individual/group/corporate bookings, deposits, cancellations/no-shows | 04 |
| | 2.2 ✅ Front desk & billing | Check-in/out, walk-ins, room transfers, folios, extra services, room charges from POS, night audit, corporate invoices | 04 |
| | 2.3 ✅ Restaurant & tables | Floor plans, table status, waiter assignment, dine-in/takeaway/delivery/room service, transfers/merges, service charge & tips, stock-based availability | 05 |
| | 2.4 ✅ Kitchen & bar | Kitchen Display System with stations, timers, priorities; kitchen printers; bar measures (bottle/shot/ml), cocktail recipes, open tabs, happy hour, complimentary drinks, wastage, bartender performance | 06, 07 |
| | 2.5 ✅ Housekeeping & laundry | Auto-dirty on checkout, assignments, checklists, inspections, minibar, lost & found, DND; guest laundry orders and linen flow | 13 |
| **3 Business administration** | 3.1 ✅ Accounting core | Chart of accounts, GL, auto-journals from sales/purchases/payroll, AR/AP, petty cash, bank reconciliation, period locking | 12 |
| | 3.2 ✅ Procurement | Requisition → approval → quotations → PO → GRN → invoice verification → payment approval; supplier profiles, returns, price history, budgets | 09 |
| | 3.3 ✅ HR & payroll | Employees, attendance (PIN/QR/biometric), rosters, leave, salary structures, SSNIT/PAYE (configurable), loans/advances, appraisals, employee portal, staff meals | 11 |
| | 3.4 ✅ Vendors & tenants | Vendor registration, contracts, rent & revenue share, isolated vendor POS/inventory, utility billing, settlements & statements, vendor portal | 10 |
| | 3.5 ✅ Maintenance & events | Tickets with photos, technicians, preventive schedules, meters & fuel, asset register & depreciation, room blocking; venue calendar, packages, quotations, deposits/instalments, event P&L | 14, 15 |
| | 3.6 ✅ Financial statements | Trial balance, income statement, balance sheet, cash flow, cost centres, month/year-end closing | 12, 20 |
| **4 Digital expansion** | 4.1 ✅ CRM & loyalty | Guest profiles across departments, VIP tiers, points, vouchers/coupons, birthdays, complaints/feedback, consent-based SMS/email/WhatsApp | 16 |
| | 4.2 ✅ Online booking & QR | Public booking site, QR menus & customer ordering, channel-manager hooks | 04, 05 |
| | 4.3 ✅ Payment gateways | MTN MoMo / Telecel Cash / AT Money via gateway (Paystack/Hubtel), provider-side verification, reversals, GRA e-invoicing where applicable | 17, 12 |
| | 4.4 ✅ Guest & staff portals | Guest self-service, digital concierge, employee portal (payslips, shifts, leave) | 11, 25 |
| | 4.5 ✅ Cloud management | Cloud deployment mode, branch→cloud replication, owner remote dashboards, encrypted off-site backups | 22 |
| **5 Enterprise & intelligence** | 5.1 ✅ Multi-branch & tenants | Consolidated reporting, inter-branch transfers, commercial subscriptions, white labelling, public API | 25 |
| | 5.2 ✅ Intelligence | Management assistant & daily summaries, demand/purchasing/occupancy forecasts, pricing suggestions, fraud flags, invoice scanning — advisory only, human approval for anything consequential | 24 |
| | 5.3 ✅ Hardware & integrations | Biometric devices, RFID/door locks, scales, label printers, customer displays; workflow builder, custom fields, notification rules (UPS monitoring dropped at the owner's request) | 23, 25 |
| | 5.4 ✅ Simpler set-up | One-click Windows installer with its own database, first-run wizard (no default password), devices that find the server and ask to join (manager approves), Update button in Settings (added at the owner's request after 5.3) | 24 |
| | 5.5 ✅ Facilities and clean-up | Membership plans cover chosen facilities (gym only, pool only, everything), day passes for non-members, facility attendants who work one desk; Delete for set-up items and sample data (used items are switched off); EF query warnings fixed | 25 |

Cross-cutting in every sprint: validation, error handling, access control, audit, tests (unit + integration), docs.
