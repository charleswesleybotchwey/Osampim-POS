# Software Requirements Specification — Osampim Hospitality Suite

Source: *Osampim Hospitality Suite Blueprint* (Dec 2026). Requirement IDs are `<area>-<n>`; the area numbers follow the blueprint (01–25).
Each requirement names its owning module (docs/ARCHITECTURE.md §5) and the roadmap sprint that delivers it (docs/ROADMAP.md).
Priority: **M** must, **S** should, **C** could.

## 0. System-wide (non-functional)

| ID | Requirement | Pri |
|---|---|---|
| SYS-1 | Modular monolith: one deployable API, one PostgreSQL database, one schema per module; modules communicate only through contracts and domain events. | M |
| SYS-2 | Tenant isolation: every row belongs to a tenant (`Company`); every operational row also to a `Branch`. Queries are filtered by the caller's tenant; cross-tenant access is impossible through the API. | M |
| SYS-3 | Deployment modes: *Branch* (on-site server, works with no internet), *Cloud* (HQ / remote), *Standalone* (server + terminal on one PC). Same binary, configuration flag. | M |
| SYS-4 | Offline-first terminals: POS sales, kitchen tickets and receipts continue with the LAN only, and for short periods with no network at all (local outbox, replay, idempotent server). | M |
| SYS-5 | Idempotency: every mutating POS/payment request carries a client UUID; replays never create duplicates. | M |
| SYS-6 | Financial integrity: completed financial documents are never edited or deleted; corrections are reversals/adjustments; amounts stored as `numeric(18,4)`; money-moving operations run in serializable transactions. | M |
| SYS-7 | Audit trail: every insert/update/delete on business entities records who, when, where (terminal, IP), before/after and a reason where required. Append-only. | M |
| SYS-8 | Security: permission-based RBAC scoped by tenant/branch/outlet; JWT access + rotating refresh tokens; PIN login only on registered devices; lockout; 2FA for privileged roles (Phase 3); session locking on terminals; HTTPS. | M |
| SYS-9 | Backups: automated daily dumps, retention, off-site copy option, restore procedure, dashboard warning when stale; encrypted when stored off-site. | M |
| SYS-10 | Real-time: SignalR hub pushes tickets, table status, stock alerts, folio postings and notifications to the relevant branch/outlet/terminal/user groups. | M |
| SYS-11 | Responsive, purpose-built layouts for desktop, tablet, phone and touchscreen POS; light and dark themes; large touch targets (≥ 48 px) on POS. | M |
| SYS-12 | Ghana specifics are configuration, not code: tax components and modes, payroll statutory rates, payment methods, currency (GHS default, multi-currency capable). Statutory rates must be verified before go-live. | M |
| SYS-13 | Quality: every implemented feature has validation, error handling, access control, persistence and tests. No placeholder features are exposed. | M |
| SYS-14 | Observability: structured logs (Serilog), health endpoint, device heartbeat, sync status. | S |

## 1. Foundation and front office

### 01 Main system modules (module: host) — Sprint 1.0
| 01-1 | Dedicated workspaces per department reachable from one navigation, filtered by the user's permissions. | M |
| 01-2 | Modules can be switched on/off per tenant (`Settings → Modules`). | S |

### 02 Executive dashboard (Reporting) — grows each phase
| 02-1 | Tiles: revenue, expenses, estimated profit, cash balances, occupancy, pending orders — for today / business day, branch-filtered. | M |
| 02-2 | Revenue trend and breakdown by outlet/department; upcoming reservations; outstanding guest bills. | M |
| 02-3 | Alerts: low stock, staff on duty, vendor balances, open maintenance tickets, suspicious transactions (voids/refunds/discounts above thresholds, cash variances). | M |

### 03 Point of Sale (Sales, Payments, Catalogue) — Sprints 1.1–1.2
| 03-1 | Quick sale screen: product grid by category, search by name/SKU/barcode (keyboard-wedge scanners), quantity and modifier entry, notes. | M |
| 03-2 | Multiple outlets per branch; a terminal is bound to one outlet; users restricted to allowed outlets. | M |
| 03-3 | Hold and resume transactions (locally and server-side). | M |
| 03-4 | Split bills (by item, by amount, equal shares) and merge; mixed payments on one bill. | M |
| 03-5 | Guest room charge (posts to the folio; requires an in-house guest). | M |
| 03-6 | Discounts: percentage or fixed, line or bill, with reason; approval above a configurable threshold. | M |
| 03-7 | Refunds: full or partial, authorised, with reason, linked to the original sale; stock returned where applicable. | M |
| 03-8 | Receipts: printed (ESC/POS 58/80 mm) and digital (PDF, SMS/e-mail/WhatsApp link later); reprint is logged. | M |
| 03-9 | Cash drawer: open/close sessions with opening float, blind count, expected vs counted, variance with reason; drawer kick. | M |
| 03-10 | Cashier shift reconciliation report per session: by payment method, by cashier, voids, refunds, discounts. | M |
| 03-11 | Price levels: regular, VIP, wholesale, promotional; selectable per customer or per sale with permission. | M |
| 03-12 | Customer credit (authorised accounts with limits) and quotations convertible to sales. | S |
| 03-13 | Voids before payment require reason; after payment only via refund/reversal. | M |

### 04 Hotel and room management / PMS (FrontDesk) — Sprints 2.1–2.2
| 04-1 | Room types, rooms, floors, amenities, status (vacant clean/dirty, occupied, out of order, blocked). | M |
| 04-2 | Rate plans: base, seasonal, weekend, corporate, per room type; extra-person and child rules. | M |
| 04-3 | Reservations: individual, group, corporate; walk-ins; interactive calendar/tape chart; overbooking prevention. | M |
| 04-4 | Guest identification and contact records (ID type/number, nationality) stored with access control. | M |
| 04-5 | Check-in, check-out, room moves, early/late rules, extensions. | M |
| 04-6 | Folios: accommodation, extras, POS charges, deposits, security deposits, taxes; split folios; corporate consolidated invoices. | M |
| 04-7 | Night audit: posts room charges for the business day, closes the day, produces the audit pack. | M |
| 04-8 | Cancellation fees, no-shows, deposits policy. | M |
| 04-9 | Guest history and preferences visible at check-in (via CRM). | S |
| 04-10 | Online booking website and channel integration. | C (Phase 4) |

## 2. Food and beverage operations

### 05 Restaurant management (Sales) — Sprint 2.3
| 05-1 | Customisable floor plans (sections, table shapes/capacity), table status in real time. | M |
| 05-2 | Order types: dine-in, takeaway, delivery, room service; per-type settings (service charge, printing). | M |
| 05-3 | Waiter assignment per table/order; waiter performance report. | M |
| 05-4 | Digital menu with photos; QR menu and customer self-ordering (Phase 4). | S |
| 05-5 | Modifiers, option groups, special instructions, combos, promotions. | M |
| 05-6 | Table transfer, table merge, multiple orders per table, course sequencing. | M |
| 05-7 | Service charge and tips (pooled or per waiter). | M |
| 05-8 | Stock-based availability (86'd items), preparation-time monitoring, customer feedback capture. | S |
| 05-9 | Automatic routing of items to kitchen/bar stations by category. | M |

### 06 Kitchen Display System (Sales/Kitchen) — Sprint 2.4
| 06-1 | Ticket flow: new → acknowledged → preparing → ready → served, with timers and colour thresholds. | M |
| 06-2 | Multiple stations (grill, fryer, cold, bar); items routed by station; station bump. | M |
| 06-3 | Priority/rush orders, cancelled-item alerts, allergen instructions highlighted. | M |
| 06-4 | Kitchen printer support as alternative/backup to screens. | M |
| 06-5 | Preparation performance reports (average prep time per item/station/hour). | S |

### 07 Bar and lounge management (Sales, Inventory) — Sprint 2.4
| 07-1 | Measures: bottle, shot, glass, millilitre; pour sizes per product; deductions in ml. | M |
| 07-2 | Cocktail recipes deducting multiple ingredients. | M |
| 07-3 | Open tabs (named/card-held), happy-hour pricing windows, VIP pricing. | M |
| 07-4 | Complimentary drinks with approval and reason. | M |
| 07-5 | Breakages, spills, expiry, wastage logging; physical vs expected reconciliation per shift. | M |
| 07-6 | Bartender sales by employee and shift; drinks ordered from restaurant tables route to the bar. | M |

### 08 Inventory and warehouse (Inventory) — Sprint 1.3
| 08-1 | Products with categories, SKUs, barcodes, units and unit conversions (carton → pack → bottle → unit). | M |
| 08-2 | Stock locations: central store and departmental stores (kitchen, bar, housekeeping). | M |
| 08-3 | Movements: receipts, issues, transfers (with request/approve/issue/receive states), returns, adjustments with reasons. | M |
| 08-4 | Min/max/reorder levels; low/out-of-stock alerts. | M |
| 08-5 | Batch and expiry tracking; expiry alerts. | M |
| 08-6 | Costing: FIFO and weighted-average, selectable per tenant; cost of sales per sale line. | M |
| 08-7 | Stock counts (full/partial/cycle) with variance report and approval before posting. | M |
| 08-8 | Recipe/BOM deduction on sale (ingredients, yields). | M |
| 08-9 | Non-food categories: toiletries, cleaning supplies, stationery; asset register for furniture/equipment (links to Maintenance). | S |

## 3. Supply chain and business administration

### 09 Procurement (Procurement) — Sprint 3.2
| 09-1 | Workflow: requisition → approval → quotations → PO → GRN → invoice verification (3-way match) → payment approval → stock & GL update. Each step has permission and audit. | M |
| 09-2 | Supplier profiles, balances, credit terms, price history, returns. | M |
| 09-3 | Procurement budgets per department/period; outstanding orders; supplier performance (lead time, fill rate, price variance). | S |

### 10 External vendors and tenants (Vendors) — Sprint 3.4
| 10-1 | Vendor registration, contract (start/end, rent amount, revenue-share %), documents. | M |
| 10-2 | Vendor outlets with separate POS and inventory, strictly isolated to the vendor's users. | M |
| 10-3 | Utility billing (electricity/water meter readings → invoices). | S |
| 10-4 | Settlements: sales − commission − rent − utilities = payable; statements; outstanding balances. Example: GH₵15,000 at 10 % → GH₵1,500 hotel, GH₵13,500 vendor before deductions. | M |
| 10-5 | Vendor portal (own sales, statements) and performance reports. | S |

### 11 HR and payroll (HR) — Sprint 3.3
| 11-1 | Employee records (photo, IDs, department, role, employment dates), linked to system users. | M |
| 11-2 | Attendance via PIN, QR or biometric device; shifts and rosters; overtime capture. | M |
| 11-3 | Leave types (annual, sick, maternity…), balances, requests and approvals. | M |
| 11-4 | Payroll: salary structures, allowances, deductions, overtime, loans/advances with repayment schedules; configurable SSNIT and PAYE bands; payslips; payroll journal to accounting. | M |
| 11-5 | Appraisals, recruitment, onboarding, training & certifications, disciplinary/incident records. | S |
| 11-6 | Employee portal: payslips, shifts, leave; staff meals and commissions. | S |

### 12 Finance and accounting (Accounting) — Sprints 3.1, 3.6
| 12-1 | Chart of accounts (template for hospitality), general ledger, manual journals, automatic journals from sales, payments, purchases, payroll, depreciation, vendor settlements. | M |
| 12-2 | Receivables (guests, corporates, vendors) and payables (suppliers); ageing. | M |
| 12-3 | Cash registers, petty cash with approvals, bank reconciliation, expense approvals, departmental budgets. | M |
| 12-4 | Fixed assets and depreciation schedules. | S |
| 12-5 | Statements: trial balance, income statement, balance sheet, cash flow; cost centres; period and year-end closing with locking. | M |
| 12-6 | Configurable taxes/levies; GRA e-invoicing integration where applicable (verified, not hardcoded). | S |

## 4. Property operations and guest services

### 13 Housekeeping and laundry (Housekeeping) — Sprint 2.5
| 13-1 | Checkout sets room dirty automatically; cleaning assignments; checklists; inspection makes room available. | M |
| 13-2 | Dirty-room notifications, DND status, minibar restocking (posts to folio), lost & found log, cleaning supplies issue. | M |
| 13-3 | Guest laundry: orders with pricing, status (collected → washing → ironing → delivered), room charge, damaged linen, external laundry vendors; linen inventory. | S |

### 14 Maintenance and assets (Maintenance) — Sprint 3.5
| 14-1 | Tickets with photos, priority, technician assignment, status, repair history, costs. | M |
| 14-2 | Asset register (AC units, generators, vehicles, pool equipment), warranties, spare parts, preventive schedules. | M |
| 14-3 | Meter readings (electricity, water), fuel consumption; block affected rooms from reservations. | S |

### 15 Events and banquets (Events) — Sprint 3.5
| 15-1 | Venues, conflict-free calendar, packages (wedding/conference/party), quotations → contracts. | M |
| 15-2 | Catering menus, equipment rental, guest counts, deposits and instalments, staff assignment. | M |
| 15-3 | Event expenses and profitability; consolidated final invoice. | M |

### 16 CRM (Guests) — Sprint 4.1
| 16-1 | One guest/customer profile shared by front desk, POS, events and vendors: visits, spend, preferences, VIP tier, corporate links. | M |
| 16-2 | Loyalty points, membership cards, vouchers and coupons. | S |
| 16-3 | Birthday/anniversary messages, complaints and feedback tracking; e-mail/SMS/WhatsApp with consent and privacy controls. | S |

## 5. Financial controls and access

### 17 Payments (Payments) — Sprints 1.2, 4.3
| 17-1 | Methods: cash, Mobile Money (MTN, Telecel, AT), card, bank transfer, room account, gift voucher, customer credit, mixed. | M |
| 17-2 | States: pending, confirmed, failed, reversed, refunded; reversals create new records. | M |
| 17-3 | Electronic payments verified with the provider (gateway callback/polling), never from a customer screenshot; manual-verification mode records who verified and the reference. | M |

### 18 Security and fraud prevention (Identity, Infrastructure) — all phases
| 18-1 | RBAC, 2FA for privileged roles, manager overrides with PIN, device authorisation, session locking after inactivity. | M |
| 18-2 | Alerts and reports for cash discrepancies, refunds, discounts, voids, stock variances; approval limits per role. | M |
| 18-3 | Login/IP history, encrypted backups, financial period locking. | M |
| 18-4 | No silent edits or hard deletes of completed financial transactions. | M |

### 19 Roles and permissions (Identity) — Sprint 1.0 (catalogue grows per sprint)
| 19-1 | Action-level permissions (docs/PERMISSIONS.md), roles as permission sets, scoping by tenant, branch and outlet. | M |
| 19-2 | Built-in roles: Super Administrator, Hotel Owner, General Manager, Accountant, Receptionist, Restaurant Manager, Waiter, Cashier, Chef, Bartender, Storekeeper, Procurement Officer, HR Manager, Housekeeper, Maintenance Officer, Security Officer, Vendor, Auditor (read-only), Guest. | M |

### 20 Reports and BI (Reporting) — every phase
| 20-1 | Filter, drill-down, export (PDF/Excel), print, scheduled e-mail. | M |
| 20-2 | Sales, product performance, margins; occupancy, ADR, RevPAR, length of stay; restaurant average bill, table turnover; inventory valuation/movement/wastage/variance; financial statements; HR/payroll; vendor statements; expenses; payments & balances; refunds/voids/suspicious; forecasts. | M/S |

## 6. Platform and integrations

### 21 Device experience (web, desktop) — Sprint 1.0 onward
| 21-1 | Desktop: accounting, administration, front desk, reports. Tablet: waiter ordering, POS, kitchen. Mobile: management monitoring, housekeeping, staff tasks. Layouts designed per device, not shrunk. | M |
| 21-2 | Themes, configurable dashboards, global search, keyboard shortcuts, notification centre, collapsible sidebar, quick actions, accessibility (WCAG AA), multi-currency display. | S |

### 22 Offline and cloud sync (Sync) — Sprints 1.4, 4.5
| 22-1 | Local caching of catalogue/tables/users; reconnect; sync queues; duplicate prevention; conflict resolution rules; backup restoration. | M |
| 22-2 | Device status monitoring; UPS awareness; note that provider payment verification and online bookings need internet. | S |

### 23 Hardware (Infrastructure/Tauri) — Sprints 1.2, 2.4, 5.3
| 23-1 | Thermal receipt and kitchen printers, barcode scanners, cash drawers, customer displays. | M |
| 23-2 | Biometric attendance, scales, RFID cards/door locks, QR scanners, label printers, UPS. | C |

### 24 AI features (Intelligence) — Sprint 5.2
| 24-1 | Advisory only: summaries, forecasts, pricing suggestions, fraud flags, expense analysis, sentiment, invoice scanning, staffing and menu suggestions; natural-language questions over reports. | S |
| 24-2 | Never autonomously approves payments, changes records or penalises employees. | M |

### 25 Additional features — Phase 5
| 25-1 | Multi-branch consolidation, guest portal, concierge, spa appointments, pool/parking/transport, security logs, document management, messaging, workflow builder, custom fields, white labelling, subscriptions, public API, health monitoring. | C |
