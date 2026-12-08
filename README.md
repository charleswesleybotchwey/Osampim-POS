# Osampim POS — Hospitality ERP & Hotel Management System

Multi-platform point of sale and management system for a hotel and everything that trades on its premises:
front desk, restaurant, bar, kitchen, stores/inventory, staff and third-party vendors. Runs on desktop
(Windows, Tauri), tablets and phones (installable PWA), offline-first with LAN and cloud deployment.

* **Backend**: ASP.NET Core 8 modular monolith, EF Core, PostgreSQL 16, SignalR
* **Frontend**: React 18 + TypeScript, Vite, Tailwind CSS, shadcn/ui, TanStack Query, Dexie (offline), PWA
* **Desktop**: Tauri 2 shell (printers, cash drawer, kiosk mode)

Read **docs/ARCHITECTURE.md** for the design and **docs/ROADMAP.md** for the phases. This repository is at the end of **Phase 1 (Foundation)**.

## Prerequisites (developer machine)

| Tool | Version | Notes |
|---|---|---|
| .NET SDK | 8.0 | https://dot.net |
| Node.js | 20+ | https://nodejs.org |
| PostgreSQL | 16 | Docker Desktop (recommended for dev) or a local install |
| Rust + Visual Studio Build Tools | stable | only for the Tauri desktop build — https://tauri.app/start/prerequisites |
| dotnet-ef | 8.x | `dotnet tool install --global dotnet-ef` (the setup script does this) |

## First run

```powershell
# from the repository root
.\scripts\dev-setup.ps1          # starts PostgreSQL in Docker, restores packages, creates the initial EF migrations, npm install
dotnet run --project src\Osampim.Api
```

Then in a second terminal:

```powershell
cd apps\web
npm run dev                      # http://localhost:5173 (proxies /api and /hubs to the API on :5000)
```

* Swagger: http://localhost:5000/swagger
* Default login: **admin / Admin@12345** — you are forced to change it on first login.
* On first start the API log prints the **device key** of the seeded terminal `T01`. Open **Set up this device** on a tablet/phone/PC, paste the key, then staff can sign in with their PIN.

No Docker? Install PostgreSQL 16 locally, create a database `osampim` with user `osampim`/`osampim`, and skip the first step of the setup script.

## Deploying for a client

Four ways, chosen per client — full guide and comparison in [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md):

1. **On-site Windows PC** — free, keeps working without internet. CI builds the package (`osampim-server-windows`
   artifact); run `install-server.ps1` from it.
2. **On-site + remote access** — option 1 plus Tailscale (`enable-remote-access.ps1`): private https access for
   managers and app install on phones.
3. **Free cloud trial** — Render + Neon via `render.yaml`; for demos only (sleeps when idle).
4. **Cloud server** — Hetzner or any Ubuntu VPS: `deploy/cloud-vps/setup.sh` (Docker, automatic HTTPS, nightly backups).

Backups run nightly (`Backups` section in appsettings) and can be triggered from **Settings → System**. Copy the `backups` folder off-site.

### Receipt printers
Set each terminal's printer under **Settings → Terminals → Receipt printer**:
* `TCP:192.168.1.50` (or `TCP:192.168.1.50:9100`) — network ESC/POS printer; works from the desktop app on any OS.
* `USB:EPSON TM-T20` — the Windows printer name (install it with the vendor driver or *Generic / Text Only*); desktop app on Windows only.
* leave empty — the browser print dialog is used (tablets/phones without a network printer).
The desktop app kicks the cash drawer (ESC p) on cash sales when a printer target is set.

## Project layout

```
src/Osampim.Api                  host (DI, auth, SignalR, Swagger, static web app)
src/Osampim.Shared               building blocks (Entity, Money, Result, IModule, Permissions)
src/Osampim.Infrastructure       EF Core base context, audit interceptor, outbox, backups, permission auth
src/Modules/*                    business modules, one PostgreSQL schema each
tests/Osampim.Tests              xUnit
apps/web                         React PWA
apps/desktop                     Tauri shell
deploy/                          Dockerfile, dev docker-compose; onsite-windows/, cloud-vps/, free-cloud/ (see docs/DEPLOYMENT.md)
scripts/                         dev-setup.ps1, add-migration.ps1
docs/                            ARCHITECTURE.md, ROADMAP.md
```

## Adding a module (the pattern)

1. Create `src/Modules/Osampim.Modules.<Name>` referencing `Osampim.Shared` and `Osampim.Infrastructure`.
2. Add a `<Name>DbContext : ModuleDbContext` with `Schema => "<name>"` and your entity configuration in `ConfigureModel`.
3. Implement `IModule` (`ConfigureServices` registers the context with `AddModuleDbContext`, `MapEndpoints` maps Minimal API groups).
4. Register the module in `Program.cs` (`modules` array + `MigrateAsync`) and in `scripts/add-migration.ps1`.
5. Endpoints require permissions by name: `.RequireAuthorization(Permissions.PosVoid)`. Add new permissions to `Osampim.Shared/Security/Permissions.cs` and to the role seeds.
6. Talk to other modules only through their `*.Contracts` project or domain events (raised with `Entity.Raise`, delivered through the outbox).

## Tests

```powershell
dotnet test
cd apps\web && npm run typecheck
```
