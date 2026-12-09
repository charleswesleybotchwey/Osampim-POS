# Osampim Hospitality Suite — Architecture

## 1. Purpose

A single system for a hotel and everything that trades on its premises: front desk, restaurant, bar, kitchen, stores/inventory, procurement, staff and payroll, accounting, housekeeping, maintenance, events, guests and third-party vendors (concessionaires). It runs on desktop, tablet and mobile, keeps selling when the internet is down, and syncs to the cloud when it is up.

The product scope is defined by the *Osampim Hospitality Suite Blueprint* (docs/Osampim_Hospitality_Suite_Blueprint.docx) and detailed in:
docs/SRS.md (requirements), docs/DATA-MODEL.md (ERD), docs/PERMISSIONS.md (matrix), docs/API.md, docs/WORKFLOWS.md, docs/UI-DESIGN-SYSTEM.md, docs/ROADMAP.md (phases).

## 2. Guiding principles

1. **Modular monolith.** One deployable API, one database, but code split into business modules with hard boundaries (no cross-module entity references; modules talk through contracts and domain events). Any module can later be lifted into its own service without rewriting callers.
1a. **Tenant-aware from day one.** `Company` is the tenant. Every root entity carries `CompanyId`; operational rows also carry `BranchId`. A single-hotel installation has one company; the same schema serves a multi-property group or a hosted (SaaS) deployment in Phase 5 without migration. The JWT carries `tenant`, `branch`, `outlet`, `terminal` claims and every query is filtered by them.
1b. **No placeholders.** A module is either fully functional and tested or not exposed in navigation. Feature flags (`Settings → Modules`) switch modules per tenant.
2. **Offline-first at the edge.** A POS terminal must complete a sale, print a receipt and send a kitchen ticket with no internet and, for short periods, no LAN. The LAN server is the system of record on site; the cloud is a replica and multi-branch aggregator.
3. **Money is exact.** All amounts are `decimal(18,4)` in the database, `Money` value objects in code, rounded to GH₵ pesewas only at presentation/receipt time. Every financial change is append-only (ledger lines), never an update of a running total.
4. **Everything is auditable.** Every create/update/delete on an auditable entity writes an audit row (who, when, terminal, before/after JSON). Sensitive actions (void, refund, discount above threshold, price override, stock adjustment, cash drawer open) also require a reason and, where configured, a supervisor PIN.
5. **Boring technology.** ASP.NET Core 8 LTS, EF Core, PostgreSQL 16, React 18, TypeScript. No queues, no service mesh, no Kubernetes unless a real need appears.

## 3. Technology stack

| Layer | Choice |
|---|---|
| Backend | ASP.NET Core 8 (Minimal APIs), C# 12, EF Core 8 + Npgsql, SignalR, Serilog, FluentValidation |
| Database | PostgreSQL 16 (one DB, one schema per module) |
| Web client | React 18 + TypeScript, Vite, Tailwind CSS, shadcn/ui, TanStack Query, Zustand, Dexie (IndexedDB), `@microsoft/signalr`, vite-plugin-pwa |
| Desktop | Tauri 2 shell around the same web build (adds printers, cash drawer, kiosk mode, auto-update) |
| Tablet / mobile | The PWA, installed to the home screen (Android & iOS). Native wrappers (Capacitor) only if a hardware need appears |
| Auth | JWT access + refresh tokens; PIN quick-login on POS terminals; permission-based RBAC |
| Reporting | SQL views + server-side report endpoints; PDF/Excel export via QuestPDF / ClosedXML |
| Deployment | Windows Service or Docker on the on-site server; same image in the cloud. PostgreSQL logical replication / sync module for LAN → cloud |

## 4. Deployment topologies

```
                    ┌──────────────── Cloud (optional) ────────────────┐
                    │  Osampim.Api (cloud mode)  ──  PostgreSQL (HQ)    │
                    │  multi-branch dashboards, backups, owner app      │
                    └──────────────▲────────────────────────────────────┘
                                   │ Sync module (outbox → HTTPS, idempotent)
┌──────────────────────────────────┼──────────────── Hotel LAN ──────────────────────┐
│   On-site server (Windows/Linux) │                                                  │
│   Osampim.Api (branch mode) ── PostgreSQL (branch)  ── nightly pg_dump + offsite    │
│          ▲            ▲             ▲               ▲                               │
│   Front desk PC   Bar tablet    Restaurant       Kitchen display /                  │
│   (Tauri)         (PWA)         handheld (PWA)   network ESC/POS printers          │
└─────────────────────────────────────────────────────────────────────────────────────┘
```

* **Branch mode** (default): the on-site server is authoritative for that branch. Terminals talk to it over Wi-Fi/LAN. No internet required.
* **Cloud mode**: same binary, flagged `Deployment:Mode=Cloud`. The owners' hub (Sprint 4.5): branches link to it with a site key and report daily figures, breakdowns and health over HTTPS (Cloud module, `ISiteMetricsSource` in each module); it serves owners' dashboards and alerts and never writes to branch data. Within one group several branches share one server (Sprint 5.1: one company per server; branch-scoped users, stores, tills and reports; stock moves between branches through goods in transit; the group report sums every branch). Separate companies use separate servers linked to the same hub.
* **Standalone** (small property): the server and one terminal on the same PC.

## 5. Modules

Each module lives in `src/Modules/Osampim.Modules.<Name>` and owns its tables in a PostgreSQL schema of the same name. A module exposes: endpoints, a `DbContext`, public contracts (`<Name>.Contracts` folder — DTOs and interfaces other modules may call), and domain events.

| Module | Schema | Owns |
|---|---|---|
| **Identity** | `identity` | Users, roles, permissions, PINs, refresh tokens, login audit |
| **Organisation** | `org` | Company, branches, outlets (restaurant, bar, pool bar, spa…), terminals/devices, settings, tax configuration (VAT, NHIL, GETFund, COVID-19 HRL, Tourism Levy — flat and cascading), currencies, numbering sequences |
| **Catalogue** | `catalogue` | Products/menu items, categories, modifiers & option groups, recipes/BOM, price lists per outlet, happy-hour pricing, combos |
| **Inventory** | `inventory` | Stock items, units of measure & conversions, stock locations (main store, bar store, kitchen), stock movements (append-only), transfers, requisitions, suppliers, purchase orders, GRNs, stock counts, wastage, batch/expiry, reorder levels. Recipe consumption on sale (via events from Sales) |
| **Sales** | `sales` | Orders/bills, tables & floor plans, order lines, kitchen/bar tickets (KOT/BOT) & routing, split/merge bills, discounts & promotions, payments (cash, MoMo — MTN/Telecel/AT, card, bank transfer, room charge, vendor account, complimentary), cash sessions (open/close, blind count, variance), voids/refunds, receipts |
| **FrontDesk** | `frontdesk` | Room types, rooms, rate plans, seasons, reservations, check-in/out, guest profiles, folios & folio postings (POS charges post here), deposits, housekeeping status, night audit |
| **Vendors** | `vendors` | Concessionaires on the premises (salon, gift shop, car hire…), their outlets, commission/rent terms, vendor statements & settlements, vendor-user access scoped to their own outlet |
| **Staff** | `staff` | Employees (linked to Identity users), departments, shifts & rosters, attendance (clock in/out at terminal), commission rules, tips pooling |
| **Payments** | `payments` | Payment-provider integrations (Paystack/Hubtel MoMo, card), reconciliation, GRA E-VAT fiscalisation queue (optional) |
| **Procurement** | `procurement` | Suppliers, requisitions & approvals, quotations, purchase orders, GRNs, supplier invoices (3-way match), supplier payments, budgets, supplier performance |
| **Accounting** | `accounting` | Chart of accounts, journals (manual + automatic from every money-moving event), AR/AP, petty cash, bank reconciliation, expenses & approvals, budgets, fixed assets & depreciation, fiscal periods & locking, statements |
| **HR** | `hr` | Employees, departments, attendance (PIN/QR/biometric), shifts & rosters, leave, salary structures, payroll runs, payslips, loans, statutory rates (SSNIT/PAYE as data), appraisals, training, incidents |
| **Housekeeping** | `housekeeping` | Room cleaning tasks, assignments, checklists, inspections, DND, minibar, lost & found, laundry orders & linen |
| **Maintenance** | `maintenance` | Tickets, technicians, work logs, preventive schedules, asset register, warranties, spare parts, meter readings, fuel, room blocking |
| **Events** | `events` | Venues, calendar, packages, quotations, contracts, catering/equipment lines, deposits & instalments, event P&L |
| **CRM** | `crm` | Guests/customers shared across modules, corporate accounts, preferences, VIP tiers, loyalty, vouchers, feedback, campaigns with consent |
| **Reporting** | `reporting` | Read models / materialised views: daily sales, outlet P&L, stock valuation, cost of sales, staff performance, vendor statements, occupancy, ADR, RevPAR, financial statements; exports and schedules |
| **Intelligence** | `intelligence` | Phase 5: advisory analytics and assistant over the reporting read models; never writes to business data |
| **Devices** | `devices` | Phase 5: biometric time clocks (ZKTeco push), room key cards; scales, label printers and customer displays are driven by the tills |
| **Automation** | `automation` | Phase 5: notification inbox, managers' when–if–then rules and follow-up tasks, custom fields |
| **Portal** | `portal` | Phase 4: public booking site, QR ordering, guest and employee self-service (separate anonymous/limited surface) |
| **Sync** | `sync` | Outbox, change-tracking, branch→cloud push, cloud→branch config pull, conflict rules, device heartbeat |
| **Notifications** | `notifications` | SignalR hub fan-out (new ticket, table status, low stock), SMS/e-mail (receipts, reservation confirmations) |

Shared building blocks live in `src/Osampim.Shared` (entity base classes, `Money`, `Result`, domain events, `ICurrentUser`, `IClock`, pagination) and `src/Osampim.Infrastructure` (EF Core base context, audit interceptor, outbox, backup service, Serilog setup).

### Module rules
* A module never references another module's `DbContext` or entities. It may reference another module's **Contracts** (interfaces + DTOs).
* Cross-module writes happen through **domain events** (in-process, delivered through the outbox for reliability). Example: `OrderClosed` (Sales) → Inventory consumes recipe ingredients; FrontDesk posts to folio if payment type is RoomCharge; Vendors records commission if the outlet belongs to a vendor.
* Every table has `Id uuid` (client-generatable), `BranchId`, `CreatedAt/By`, `UpdatedAt/By`, `RowVersion` (xmin) and, where relevant, `IsDeleted` (soft delete).

## 6. Offline-first design

### 6.1 Terminal (PWA / Tauri) offline
* At device setup and sign-in the terminal caches a **snapshot** in IndexedDB (Dexie): company, branch, outlet, taxes, settings, the menu with prices and modifiers (ETag-checked), the PIN user list and the open drawer session. The snapshot refreshes on reconnect and on demand.
* Orders carry a client-generated `uuid` and a per-terminal number (`T01-000123`). Sale steps go to the server directly; when it cannot be reached the step is written to the local **outbox** and the till continues with locally computed totals (the same calculator as the server).
* Reconnect: the outbox replays oldest first with `Idempotency-Key` (server stores the first successful answer) and `X-Offline-At` (server dates the sale when it happened). Refusals (e.g. the order was voided on another till) are parked as conflicts for a person to retry or discard — see WORKFLOWS §12.
* A heartbeat every minute reports app version, waiting and refused items and the receipt counter; the server answers with its time (clock correction) and the terminal's `nextLocalSequence` (so a reset device never reuses receipt numbers). Settings → Terminals shows each device's connection and sync state.
* Offline sign-in (PIN verified on the device) and offline kitchen tickets come with Sprints 2.3–2.4; until then a terminal stays signed in through an outage but a new sign-in needs the server.
* Receipt numbers: terminal-prefixed (`T03-000123`) so they are unique without a server round-trip; the server also assigns a global sequential fiscal number when the order lands.

### 6.2 Branch → cloud sync
* The branch server writes every committed change to `sync.outbox` (change-data rows with entity type, id, operation, payload, version).
* A background worker batches and pushes to the cloud over HTTPS with the branch API key; the cloud applies idempotently and acknowledges watermarks.
* Cloud → branch: configuration entities only (users, roles, menus, prices, tax config), pulled on a schedule; branch wins for operational data, cloud wins for configuration unless locally overridden with an explicit flag.

## 7. Security

* Permission-based RBAC (`sales.void`, `inventory.adjust`, `frontdesk.checkin`, …) assembled into the blueprint's roles (Super Administrator, Hotel Owner, General Manager, Accountant, Receptionist, Restaurant Manager, Waiter, Cashier, Chef, Bartender, Storekeeper, Procurement Officer, HR Manager, Housekeeper, Maintenance Officer, Security Officer, Vendor, Auditor, Guest) — full matrix in docs/PERMISSIONS.md. Approval limits per role; overrides by supervisor PIN are recorded with both users.
* Terminal binding: a device must be registered to an outlet; users are additionally restricted by outlet.
* Passwords: Argon2id / ASP.NET Identity hasher. PINs: 4–6 digits, hashed, rate-limited, lockout.
* JWT access tokens (15 min) + rotating refresh tokens; HTTPS everywhere, including on the LAN (self-signed cert installed by the server installer).
* Audit log is append-only and excluded from normal delete rights.
* Secrets in `appsettings.*.json` are never committed; the installer writes them.

## 8. Hardware

| Device | How |
|---|---|
| Receipt printers (ESC/POS, USB/Serial) | Tauri shell plugin on desktop; on tablets, print via the server's print service to a network printer |
| Kitchen/bar printers (network) | Server-side `PrintService` routes tickets by outlet/section; falls back to a Kitchen Display Screen (web page) |
| Cash drawer | Kick via printer ESC/POS pulse (Tauri) |
| Barcode scanner | Keyboard-wedge; no driver needed |
| Card terminals / MoMo | Provider APIs (Paystack/Hubtel); manual-verified MoMo supported from day one |
| Customer display | Second browser window (Tauri) |

## 9. Data integrity, backups

* Serializable/REPEATABLE READ transactions on money-moving operations; optimistic concurrency via `xmin` everywhere else.
* Stock on hand is never a stored column — it is the sum of movements per location (with a materialised cache refreshed by trigger for speed).
* Backups: `pg_dump` nightly (configurable) to local disk + optional cloud (S3-compatible / Google Drive) + optional WAL archiving. The API exposes backup status; the dashboard warns when a backup is older than 26 hours.

## 10. Front-end structure

```
apps/web/src
  app/            routes, providers, layout shells (desktop sidebar / tablet / phone bottom nav)
  features/       one folder per module: auth, pos, tables, kitchen, inventory, frontdesk, vendors, staff, reports, settings
  components/ui/  shadcn/ui primitives
  lib/            api client (fetch + auth refresh), signalr, db (Dexie), money, i18n, theme
  stores/         Zustand stores (session, cart, terminal)
```
* Breakpoints: `sm` phone (bottom nav, single pane), `md/lg` tablet (POS two-pane, large touch targets ≥ 48 px), `xl` desktop (sidebar, data tables).
* Themes: light/dark via CSS variables (shadcn tokens); POS screen uses larger scale tokens.
* Every POS action is reachable by touch without hover; keyboard shortcuts exist on desktop.

## 11. Repository layout

```
Osampim.sln
src/
  Osampim.Api/                 host, DI composition, middleware, hubs
  Osampim.Shared/              building blocks
  Osampim.Infrastructure/      EF Core base, audit, outbox, backups
  Modules/
    Osampim.Modules.Identity/
    Osampim.Modules.Organisation/
    Osampim.Modules.Catalogue/        (phase 2)
    Osampim.Modules.Inventory/        (phase 3)
    Osampim.Modules.Sales/            (phase 2)
    Osampim.Modules.FrontDesk/        (phase 4)
    Osampim.Modules.Vendors/          (phase 4)
    Osampim.Modules.Staff/            (phase 3)
    Osampim.Modules.Payments/         (phase 5)
    Osampim.Modules.Reporting/        (phase 5)
    Osampim.Modules.Sync/             (phase 6)
tests/
  Osampim.Tests/               xUnit (unit + integration with Testcontainers Postgres)
apps/
  web/                         React PWA
  desktop/                     Tauri shell
deploy/
  docker-compose.yml           PostgreSQL (+ API) for dev/servers
  backup.ps1 / backup.sh
  install-server.ps1           Windows Service install
```

## Platform and memberships (Sprint 5.1)

* **Platform module** (schema `platform`): one state row (installation date, licence text, branding, logo), API keys (prefix + SHA-256), webhooks and their delivery queue. `LicenceService` (singleton, cached a minute) implements `ILicenceGuard` (Shared): `LicenceGate` middleware maps a request path to a feature (`LicenceMath.FeatureFor`) and answers 402 for writes outside the licence; Identity and Organisation ask `CanAddAsync` before adding users, branches and terminals (`ILicenceCounter` per module). The public API (`/api/v1`) is a thin layer over existing contracts (`IOnlineReservations`, `IMenuReader`, `SiteMetricsCollector`, `IMemberLookup`) with an endpoint filter for the key and scope. Webhooks: modules raise their usual domain events (handled by `WebhookEventsHandler`) or call `IWebhookPublisher` (Shared); deliveries are queued in the platform schema and sent by `WebhookWorker` with HMAC signatures, back-off and a resolver that refuses private addresses.
* **Memberships module** (schema `memberships`): plans, members (linked to the shared guest record), period invoices, payments (posted with `IJournalPoster`) and visits. `MembershipLedger` holds everything that also runs without a user (gateway confirmations through `GatewayChargeSucceeded` with purpose `Membership`, the hourly `MembershipUpkeep` run); `MembershipService` is the staff side.

## Insights (Sprint 5.2)

* **Intelligence module** (schema `intelligence`): settings (AI provider, encrypted key), daily briefs, assistant questions, price suggestions, till flags, scanned invoices.
  It reads other modules only through contracts: `SiteMetricsCollector` (the day figures every module already reports), `IRateOutlook` (FrontDesk: rooms, bookings and nightly rates; applying a one-night rate),
  `IStaffActivitySource` (Sales: per-person till activity), `IStockOutlook` (Inventory, with `IOpenOrders` from Procurement), `IPayablesGateway` (Accounting: suppliers, accounts, bills).
* `IntelMath` holds every rule (forecast, occupancy blend, pricing tiers, reorder, flags, question parsing, invoice text) as pure, unit-tested functions; `AiClient` is the only code that talks to an AI service, and every path has a built-in answer when it is absent or fails.
* `IntelWorker` runs each morning after the configured hour: flags for yesterday, price suggestions, then the brief (which counts both) and its e-mail.

## Hardware and integrations (Sprint 5.3)

* **Devices module** (schema `devices`): clocks, clock numbers (`clock_users`), commands, punches, key cards. `ClockProtocol` answers ZKTeco clocks on `/iclock` (outside `/api`, no login, rate-limited) and passes matched punches to HR through `IStaffClock` (Shared), which reuses the attendance rules (`AttendanceService.PunchAsync`: a punch clocks out within 20 hours of an open clock-in, a repeat within a minute or inside a recorded shift is ignored). Room keys read stays through `IStayKeys` (FrontDesk) and expire on `StayRoomReleased` (raised at check-out and room move). `DevicesWorker` reports clocks offline for 30 minutes once per outage (inbox and the `ClockWentOffline` event). `ZkMath` and `KeyMath` are pure and unit-tested.
* **Automation module** (schema `automation`): rules, rule runs, inbox, follow-up tasks, custom fields and values. `AutomationHandlers` turns domain events from Sales, FrontDesk, Payments, CRM and Devices into trigger values; `RuleEngine` evaluates conditions, keeps a run per rule and event (a hash of the event's values, so redelivery acts once), honours the quiet time, and acts: the inbox (`IInbox` in Shared, also used by other modules), CRM's `ITransactionalMessages`, follow-up tasks. A rule failing never stops the event's other handlers. `AutomationWorker` flags overdue tasks once. `AutomationMath` (conditions, templates, checks, field values) is pure and unit-tested.
* **Tills:** `lib/hardware.ts` builds pole-display bytes (ESC/POS DM-D), ZPL and TSPL labels and reads scale output; the desktop shell (Tauri) opens serial ports (`serial_exchange`, `serial_write`), runs the lock vendor's encoder program from a configuration file on that PC only (`encoder_run`, no shell, checked values), and opens the customer display window (`open_customer_display`). The customer display (`/display`) follows the till on the same computer through a BroadcastChannel; in a browser, scales use Web Serial.

