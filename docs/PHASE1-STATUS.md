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
1.2 cash sessions, refunds/reversals, quotations, ESC/POS printing via Tauri · 1.3 inventory · 1.4 offline outbox replay · 1.5 reports.
