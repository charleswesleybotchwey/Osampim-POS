# Phase 1 — what is in this scaffold

## Backend (not yet compiled on the build machine — run `dotnet build` first)
- Solution with central package management (`Directory.Packages.props`), .NET 8, nullable + implicit usings.
- `Osampim.Shared`: `Entity`/`AuditableEntity`, `Money` (exact decimal, allocation), `Result`/`Error` → HTTP problem details, paging, `ICurrentUser`, `IClock` (Africa/Accra), `IModule`/`IModuleSeeder`, full `Permissions` catalogue.
- `Osampim.Infrastructure`: `ModuleDbContext` (schema per module, snake_case, `numeric(18,4)` money, soft-delete filter, `xmin` concurrency), `AuditInterceptor` (audit rows + soft deletes + outbox in the same transaction, `X-Reason` header captured), `OutboxProcessor` + in-process event bus, `BackupService` (nightly `pg_dump`, prune, status), permission-based authorization policies.
- `Identity` module: users (password + PIN), roles with permission arrays, refresh-token rotation, lockout, login audit, terminal-scoped PIN login, `/api/auth/*`, `/api/users`, `/api/roles`, the blueprint's 19 built-in roles and the first Super Administrator; `tenant` claim on every token.
- `Organisation` module: company (tenant root), branches (per company), outlets (13 types), terminals with hashed device keys and `/api/terminals/bootstrap` (offline snapshot), Ghana tax components with a flat/cascading `TaxCalculator`, settings, numbering sequences; seeded defaults.
- `Osampim.Api`: Serilog, JWT (incl. SignalR query-string token), CORS for LAN, rate-limited auth endpoints, SignalR `NotificationsHub` with branch/outlet/terminal/user groups and `INotifier`, Swagger, health check, auto-migrate + seed on start, serves the web build, Windows Service support.
- Tests: `Money` and `TaxCalculator`.

## Specification set (from the blueprint)
- docs/SRS.md, DATA-MODEL.md, PERMISSIONS.md, API.md, WORKFLOWS.md, UI-DESIGN-SYSTEM.md, ROADMAP.md (blueprint phases 1–5, sprint by sprint), ARCHITECTURE.md; the blueprint itself is kept at docs/Osampim_Hospitality_Suite_Blueprint.docx.

## Frontend (type-checks and builds)
- Vite + React + TypeScript + Tailwind v4 + shadcn-style components, light/dark/system theme, PWA (manifest, service worker, icons).
- Responsive shell: sidebar (desktop), icon rail (tablet), bottom tabs (phone); online/offline badge. Navigation lists only implemented modules (no placeholders); the dashboard shows live configuration/health tiles only.
- Auth: password login, PIN keypad login (users cached offline), device setup (server address + device key, bootstrap cached in IndexedDB), forced password change.
- Settings: Company, Branches & outlets, Terminals (device key reveal/rotate), Taxes (with live inclusive-price breakdown mirroring the server), Users (roles, branch/outlet scoping, PIN/password reset), Roles (grouped permission editor), System (backups, audit trail).
- API client with token refresh and `X-Reason`, SignalR connection helper, Dexie store with an outbox table ready for Phase 2.

## Desktop
- Tauri 2 project wrapping the web build, with placeholder commands for raw printing (Phase 2).

## Before go-live checks
- Confirm GRA VAT/levy rates and whether prices are tax-inclusive (`Settings → Taxes`).
- Replace all default passwords/keys (`Seed:*`, `Jwt:Key`, PostgreSQL password).
- Put the server behind HTTPS on the LAN (reverse proxy or Kestrel certificate) before enabling MoMo/card integrations.

---

# Sprint 1.1 — Catalogue & POS (added 7 Dec 2026)

## Backend
- `Organisation.Contracts` now carries `TaxCalculator`, `ITaxDirectory`, `ISettingsReader`, `INumberSequences` (atomic `ORD-000123` numbering per branch).
- `Catalogue` module (schema `catalogue`): categories (station, colour), products (SKU, barcodes `text[]` GIN-indexed, outlet restriction, sold-out flag, tax-exempt), prices per level/outlet/time window, modifier groups; `PriceResolver`; `ICatalogueReader` contract so Sales prices every line server-side; `/api/catalogue/snapshot` with ETag for offline terminals; optional sample menu (`Seed:SampleCatalogue`).
- `Sales` module (schema `sales`): orders with client-generated ids (idempotent `PUT /api/orders/{id}`), line modifiers, line/order discounts with reasons and permissions, hold/resume/void, payments (append-only; cash change; MoMo/card/transfer references; complimentary with reason), `OrderCalculator` (inclusive/exclusive tax, service charge on dine-in/room service, pro-rata discount allocation, tax-exempt lines), `OrderClosed`/`OrderVoided` domain events through the outbox, receipt payload.
- Tests: `OrderCalculatorTests` (4 cases) + updated `TaxCalculatorTests`.

## Frontend
- **Catalogue** area: Products & menu (prices per level, barcodes, modifier groups, outlets, 86'd), Categories, Modifier groups.
- **Sell** (POS) screen: full-screen touch layout (desktop two-pane, tablet, phone with Menu/Order tabs), category chips, search + barcode Enter-to-add, modifier picker, line editor (qty, note, line discount), order discount with reason, order type and price level, hold/resume/recent orders, tender dialog (keypad, quick amounts, mixed payments, change), receipt preview + browser print (58/80 mm), local totals mirrored from the server calculator; snapshot and config cached in IndexedDB.
- Verified in a headless browser with mocked API at 1366×800, 1024×768 and 390×844.

## Still in Phase 1
Nothing — Phase 1 (sprints 1.0–1.5) is complete; details per sprint below. Next: Phase 2 (front desk, restaurant & bar operations).

---

# Sprint 1.2 — Cash, refunds, quotations, printing (added 7 Dec 2026)

## Backend
- `CashSession` + `CashMovement` (schema `sales`): open with float, pay-in/pay-out with reasons, close with blind count; expected cash computed from the payment ledger at close (never incremented); variance beyond `pos.cash_variance_alert` needs a reason and records the approver; `CashSessionClosed` event. Payments and refunds carry `CashSessionId`; cash is refused without an open session when `pos.require_cash_session` is true.
- `Refund` + `RefundLine`: by items (bill discount allocated pro-rata, refundable quantity tracked per line) or by amount; RFD numbering; negative `Payment` row with `RefundId`; `OrderRefunded` event (restock flag for Inventory in 1.3).
- Payment reversal: original marked Reversed, negative row with `ReversalOfId` and reason; a closed bill reopens when under-paid. Completed rows are never edited or deleted.
- Quotations: `isQuotation` on upsert → `QUO-` number, 14-day validity, `POST /orders/{id}/convert` issues the ORD number; cannot be paid before conversion.
- Cashier shift report (X while open, Z at close): by-method totals, bills closed, gross, discounts, service charge, tax, refunds, reversals, voids, expected/counted/variance, movements.
- Tests: refund pro-rata maths.

## Frontend & desktop
- POS header drawer menu: session badge, pay in / pay out, open drawer (desktop), print X report, close session (blind count → variance check → Z report preview + print). Banner when no session is open.
- Refund dialog from any paid bill (items with +/- or amount; method; reference; reason; restock toggle). Quotation toggle in the cart (Save quote → QUOTATION receipt), Quotes tab with convert-to-sale.
- Printing: `lib/escpos.ts` (ESC/POS encoder, 32/48 columns, bold/size/cut/drawer kick), `lib/printer.ts` (targets `TCP:host[:port]`, `USB:Printer name`, or browser), `receiptBytes` and shift-report bytes. Receipts auto-print (and kick the drawer on cash) when the desktop app has a printer target; otherwise the browser print dialog opens.
- Tauri: `print_tcp` (any OS, port 9100) and `print_raw` (Windows spooler RAW via winspool: OpenPrinterW/StartDocPrinterW/WritePrinter). Set the target per terminal under Settings → Terminals → Receipt printer.

---

# Sprint 1.3 — Inventory (added 7 Dec 2026)

## Backend
- New `Sales.Contracts` project holds the sales domain events so other modules can subscribe without referencing Sales; `IBranchDirectory.ListOutletsAsync` added to Organisation contracts.
- `Inventory` module (schema `inventory`): locations (per outlet + default store + housekeeping, seeded per branch), items (base unit, alternative units with factors, reorder levels per location, Average/FIFO costing, batch & expiry flags, optional 1:1 product link), `StockLevel` cache (xmin-guarded), `StockLayer` cost/batch layers (FEFO picking when expiry is tracked), append-only `StockMovement` ledger with running balance.
- `CostingEngine` (pure, 5 tests): weighted average, FIFO slices, average-costed layer consumption for batches, layerless shortfall slice. `StockLedger` is the only writer.
- Documents: GRN receipts (cost per chosen unit, lot/expiry enforcement), adjustments (± correction, opening balances, wastage/damage/expiry/breakage). Transfers: request → approve → issue (stock out at cost) → receive (in at issued cost; shortfall written off). Counts: snapshot → count sheet → submit → approve & post variance; send back; cancel.
- Recipes per product and per modifier with yield %. `SaleStockHandler` consumes `OrderClosed` (recipes first, else 1:1 linked item; modifier recipes on top; sale never blocked, negatives surface in alerts) and `OrderRefunded` with restock (returns at current average). Both idempotent by reference.
- Setting `inventory.allow_negative_stock` (default false) applies to manual issues/transfers.

## Frontend
- **Inventory** area: Stock (alerts cards, location/search/reorder filters, value, movement history per row), Receive, Adjust / waste, Transfers (workflow actions by permission, partial qty), Stock counts (blind count sheet, variance view for approvers), History (GRN/ADJ documents), Items (units, reorder grid per location, create from stock-tracked products), Recipes (product/modifier list, ingredient cost per unit), Locations. Quantities display in the largest unit (“4 crate 10 bottle”). Dashboard gets a stock-alerts tile.

---

# Sprint 1.4 — Offline & sync (added 7 Dec 2026)

## Backend
- `Idempotency-Key` middleware (infra table `idempotency_records`): the first 2xx answer to a POST/PUT/PATCH/DELETE is stored and replayed for the same key, user, method and path; failures are not stored; 422 on key reuse; cleanup after 14 days.
- `IOperationClock` + `X-Offline-At`: replays are dated when they were captured (72-hour window, 5-minute future tolerance, else server time). Orders record `capturedOfflineAt`; prices are taken as of the capture time; payments, close/void times and stock movements follow.
- Terminal heartbeat `POST /api/terminals/heartbeat` (no audit row per ping): last seen, IP, version, platform, waiting/refused counts, last sync, receipt counter; answers with server time, active/offline flags and `nextLocalSequence`. Bootstrap returns `nextLocalSequence`.
- `POST /api/terminals/discarded-sync` (sales.void) writes dropped offline steps to the audit log.
- Migrations `OfflineSync` for infra, org and sales. Tests: offline time window (4).

## Frontend
- Sync engine (`features/sync/engine.ts`): direct send or outbox, order-preserving queue per order, collapse of repeated saves, oldest-first replay per cashier, idempotency and offline-time headers, version carry-forward, stop on network/5xx, park 4xx as refused, health probe while offline, heartbeat with clock correction, menu/config/session refresh on reconnect. Scenario-tested with a fake IndexedDB (queue, collapse, order, headers, refusal isolation, 5xx stop, per-cashier replay).
- POS: save, hold, void and pay work offline; local order and receipt built with the server's calculator mirror and marked "recorded offline"; part-payments stay in the tender dialog; replays hand the till the server number and version; receipt numbering restored from the server.
- Drawer session cached for offline cash sales; closing is blocked while this cashier has waiting steps. Fixed: the "no session open" banner never appeared because the empty answer was `undefined`.
- **Sync** page (badge in every header, user menu): server state, waiting, refused, last sync, clock correction; list with Retry / Discard (reason, supervisor). Settings → Terminals shows Online/Offline (3 missed heartbeats) and Up to date / waiting / refused per device.
- Online-only by design: quotations, refunds, reversals, drawer open/close and movements, recalling held orders, new sign-ins (offline PIN sign-in arrives with 2.3).

---

# Sprint 1.5 — Basic reports (added 7 Dec 2026)

## Backend
- `ReportPeriod` (Shared): business days in the property time zone (`IClock.TimeZone`), inclusive, default today, max 400 days.
- `ReportMath` (Sales, 3 tests): shares each bill's order discount and tax across its lines, residue to the largest line, so product net sales add up to the bill's net.
- `SalesReportService` + `/api/reports/sales/{summary,products,cashiers}` (reports.view). Branch-scoped for terminal users, company-wide otherwise; optional outlet. Names from `IUserDirectory` (Identity, includes deleted users), outlets from `IBranchDirectory`, products/categories from `ICatalogueReader.ListProductsAsync` (zero-sales products included for slow sellers).
- Inventory: `SaleCost` table (migration `SaleCosts`) — cost per product per bill written with the stock issue (shared ingredients split by each product's need; restocking refunds negative). `SaleStockHandler` refactored into pure `Requirements`/`SplitCosts` (1 test). Stock movements are now dated with the bill's close time (offline sales keep their real time), as Sprint 1.4 intended.
- `StockReportService` + `/api/reports/stock/movements` (inventory.valuation) and `/cost-of-sales` (reports.financial).
- Tests: report period (2), report maths (3), sale cost split (1) — 26 in total.

## Frontend
- **Reports** in the navigation (reports.view): Sales (KPIs, net sales by day / bills by hour, busy hours, by outlet, category and order type, takings by method, taxes), Products & margins (best sellers by net or qty, slow sellers incl. unsold, lowest margins; category and search filters; cost, margin and margin % for reports.financial; gross profit of costed products), Cashiers, Stock value (by location and group, negative-stock lines), Stock movement (qty or value view).
- Period presets (today … last month) and custom dates, outlet or location filter, all kept in the URL.
- Exports (reports.export): Excel workbook (own `.xlsx` writer on fflate — numbers stay numbers, money/qty/% formats, bold header and totals, frozen header; checked in openpyxl and LibreOffice), CSV, and Print / Save as PDF (A4 layout with KPI header).
- Checked in a headless browser at 1366×900 and 390×844 with sample data.
- Note: server-side PDF/XLSX rendering and scheduled e-mailed reports come with the report scheduler (Phase 4).
