using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Organisation.Domain;
using Osampim.Modules.Organisation.Persistence;
using Osampim.Modules.Organisation.Services;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Security;

namespace Osampim.Modules.Organisation.Endpoints;

public static class OrganisationEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        MapCompany(app);
        MapBranches(app);
        MapOutlets(app);
        MapTerminals(app);
        JoinEndpoints.Map(app);
        MapTaxes(app);
        MapSettings(app);
    }

    // ---------- Company ----------
    private static void MapCompany(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/company").WithTags("Organisation");
        g.MapGet("/", async (OrganisationDbContext db, CancellationToken ct) =>
        {
            var c = await db.Companies.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
            return c is null ? Results.NotFound() : Results.Ok(ToDto(c));
        }).RequireAuthorization(Permissions.OrganisationView);

        g.MapPut("/", async (SaveCompanyRequest req, OrganisationDbContext db, CancellationToken ct) =>
        {
            var c = await db.Companies.OrderBy(x => x.Id).FirstOrDefaultAsync(ct) ?? db.Companies.Add(new Company()).Entity;
            c.Name = req.Name.Trim(); c.TradingName = req.TradingName; c.TinNumber = req.TinNumber; c.VatRegistrationNumber = req.VatRegistrationNumber;
            c.Address = req.Address; c.Phone = req.Phone; c.Email = req.Email; c.Website = req.Website; c.LogoUrl = req.LogoUrl;
            c.Currency = req.Currency; c.TimeZone = req.TimeZone;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(c));
        }).RequireAuthorization(Permissions.OrganisationManage);
    }

    // ---------- Branches ----------
    private static void MapBranches(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/branches").WithTags("Organisation");
        g.MapGet("/", async (OrganisationDbContext db, CancellationToken ct) =>
            Results.Ok((await db.Branches.AsNoTracking().OrderBy(b => b.Code).Select(b => new { b, Count = b.Outlets.Count }).ToListAsync(ct)).Select(x => ToDto(x.b, x.Count))))
            .RequireAuthorization(Permissions.OrganisationView);

        g.MapPost("/", async (SaveBranchRequest req, OrganisationDbContext db, Osampim.Shared.Abstractions.ILicenceGuard licence, CancellationToken ct) =>
        {
            if (await licence.CanAddAsync("branches", await db.Branches.CountAsync(b => b.IsActive, ct), ct) is { } full) return Results.Problem(full, statusCode: 402, title: "Licence limit");
            var company = await db.Companies.OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
            if (company is null) return Results.Problem("Set up the company first.", statusCode: 400);
            if (string.IsNullOrWhiteSpace(req.Name)) return Results.Problem("Name the branch.", statusCode: 400);
            var code = await Osampim.Shared.Codes.PickAsync(req.Code, req.Name, c => db.Branches.IgnoreQueryFilters().AnyAsync(b => b.CompanyId == company.Id && b.Code == c, ct));
            if (await db.Branches.AnyAsync(b => b.CompanyId == company.Id && b.Code == code, ct)) return Results.Problem("Branch code already exists.", statusCode: 409);
            var b = new Branch { CompanyId = company.Id, Code = code };
            Apply(b, req);
            if (b.IsDefault) await db.Branches.Where(x => x.IsDefault).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDefault, false), ct);
            db.Branches.Add(b);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/branches/{b.Id}", ToDto(b, 0));
        }).RequireAuthorization(Permissions.OrganisationManage);

        g.MapPut("/{id:guid}", async (Guid id, SaveBranchRequest req, OrganisationDbContext db, CancellationToken ct) =>
        {
            var b = await db.Branches.Include(x => x.Outlets).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (b is null) return Results.NotFound();
            Apply(b, req);
            if (b.IsDefault) await db.Branches.Where(x => x.IsDefault && x.Id != id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDefault, false), ct);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(b, b.Outlets.Count));
        }).RequireAuthorization(Permissions.OrganisationManage);

        static void Apply(Branch b, SaveBranchRequest req)
        {
            b.Name = req.Name.Trim(); b.Address = req.Address; b.Phone = req.Phone; b.Email = req.Email; b.IsActive = req.IsActive;
            b.IsDefault = req.IsDefault; b.Currency = req.Currency; b.TimeZone = req.TimeZone; b.BusinessDayStart = req.BusinessDayStart ?? new TimeOnly(6, 0);
        }
    }

    // ---------- Outlets ----------
    private static void MapOutlets(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/outlets").WithTags("Organisation");
        g.MapGet("/", async (Guid? branchId, OrganisationDbContext db, CancellationToken ct) =>
        {
            var q = db.Outlets.AsNoTracking().AsQueryable();
            if (branchId is not null) q = q.Where(o => o.BranchId == branchId);
            return Results.Ok((await q.OrderBy(o => o.SortOrder).ThenBy(o => o.Name).Select(o => new { o, Count = o.Terminals.Count }).ToListAsync(ct)).Select(x => ToDto(x.o, x.Count)));
        }).RequireAuthorization(Permissions.OrganisationView);

        g.MapPost("/", async (SaveOutletRequest req, OrganisationDbContext db, CancellationToken ct) =>
        {
            if (!await db.Branches.AnyAsync(b => b.Id == req.BranchId, ct)) return Results.Problem("Branch not found.", statusCode: 400);
            if (string.IsNullOrWhiteSpace(req.Name)) return Results.Problem("Name the outlet.", statusCode: 400);
            var code = await Osampim.Shared.Codes.PickAsync(req.Code, req.Name, c => db.Outlets.IgnoreQueryFilters().AnyAsync(o => o.BranchId == req.BranchId && o.Code == c, ct));
            if (await db.Outlets.AnyAsync(o => o.BranchId == req.BranchId && o.Code == code, ct)) return Results.Problem("Outlet code already exists in this branch.", statusCode: 409);
            var o = new Outlet { BranchId = req.BranchId, Code = code };
            Apply(o, req);
            db.Outlets.Add(o);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/outlets/{o.Id}", ToDto(o, 0));
        }).RequireAuthorization(Permissions.OrganisationManage);

        g.MapPut("/{id:guid}", async (Guid id, SaveOutletRequest req, OrganisationDbContext db, CancellationToken ct) =>
        {
            var o = await db.Outlets.Include(x => x.Terminals).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (o is null) return Results.NotFound();
            Apply(o, req);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(o, o.Terminals.Count));
        }).RequireAuthorization(Permissions.OrganisationManage);

        g.MapDelete("/{id:guid}", async (Guid id, OrganisationDbContext db, CancellationToken ct) =>
        {
            var o = await db.Outlets.Include(x => x.Terminals).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (o is null) return Results.NotFound();
            if (o.Terminals.Count > 0) return Results.Problem("Remove or move the outlet's terminals first.", statusCode: 409);
            db.Outlets.Remove(o);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.OrganisationManage);

        static void Apply(Outlet o, SaveOutletRequest req)
        {
            o.Name = req.Name.Trim(); o.Type = req.Type; o.IsActive = req.IsActive; o.TrackTables = req.TrackTables; o.SendToKitchen = req.SendToKitchen;
            o.VendorId = req.VendorId; o.ReceiptHeader = req.ReceiptHeader; o.ReceiptFooter = req.ReceiptFooter; o.SortOrder = req.SortOrder;
        }
    }

    // ---------- Terminals ----------
    private static void MapTerminals(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/terminals").WithTags("Organisation");

        g.MapGet("/", async (Guid? outletId, OrganisationDbContext db, CancellationToken ct) =>
        {
            var q = db.Terminals.AsNoTracking().Include(t => t.Outlet).AsQueryable();
            if (outletId is not null) q = q.Where(t => t.OutletId == outletId);
            return Results.Ok((await q.OrderBy(t => t.Code).ToListAsync(ct)).Select(x => ToDto(x)));
        }).RequireAuthorization(Permissions.OrganisationView);

        g.MapPost("/", async (SaveTerminalRequest req, OrganisationDbContext db, Osampim.Shared.Abstractions.ILicenceGuard licence, CancellationToken ct) =>
        {
            if (TerminalHardwareRules.Check(req.Hardware) is { } bad) return Results.Problem(bad, statusCode: 400);
            if (req.IsActive && await licence.CanAddAsync("terminals", await db.Terminals.CountAsync(t => t.IsActive, ct), ct) is { } full) return Results.Problem(full, statusCode: 402, title: "Licence limit");
            var outlet = await db.Outlets.FirstOrDefaultAsync(o => o.Id == req.OutletId, ct);
            if (outlet is null) return Results.Problem("Outlet not found.", statusCode: 400);
            // No code typed: the next in the run (T01, T02…), as when a device asks to join.
            var code = string.IsNullOrWhiteSpace(req.Code)
                ? JoinEndpoints.NextCode(await db.Terminals.IgnoreQueryFilters().Where(t => t.BranchId == outlet.BranchId).Select(t => t.Code).ToListAsync(ct))
                : req.Code.Trim().ToUpperInvariant();
            if (await db.Terminals.AnyAsync(t => t.BranchId == outlet.BranchId && t.Code == code, ct)) return Results.Problem("Terminal code already exists in this branch.", statusCode: 409);
            var key = TerminalDirectory.NewDeviceKey();
            var t = new Terminal
            {
                BranchId = outlet.BranchId, OutletId = outlet.Id, Outlet = outlet, Code = code, Name = req.Name.Trim(),
                IsActive = req.IsActive, ReceiptPrinter = req.ReceiptPrinter, AllowOffline = req.AllowOffline, DeviceKeyHash = TerminalDirectory.HashKey(key),
                HardwareJson = TerminalHardwareRules.Store(req.Hardware)
            };
            db.Terminals.Add(t);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/terminals/{t.Id}", new TerminalCreatedDto(ToDto(t), key));
        }).RequireAuthorization(Permissions.TerminalsManage);

        g.MapPut("/{id:guid}", async (Guid id, SaveTerminalRequest req, OrganisationDbContext db, CancellationToken ct) =>
        {
            var t = await db.Terminals.Include(x => x.Outlet).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (t is null) return Results.NotFound();
            var outlet = await db.Outlets.FirstOrDefaultAsync(o => o.Id == req.OutletId, ct);
            if (outlet is null) return Results.Problem("Outlet not found.", statusCode: 400);
            t.OutletId = outlet.Id; t.Outlet = outlet; t.BranchId = outlet.BranchId; t.Name = req.Name.Trim(); t.IsActive = req.IsActive;
            if (TerminalHardwareRules.Check(req.Hardware) is { } bad) return Results.Problem(bad, statusCode: 400);
            t.ReceiptPrinter = req.ReceiptPrinter; t.AllowOffline = req.AllowOffline; t.HardwareJson = TerminalHardwareRules.Store(req.Hardware);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(t));
        }).RequireAuthorization(Permissions.TerminalsManage);

        g.MapPost("/{id:guid}/rotate-key", async (Guid id, OrganisationDbContext db, CancellationToken ct) =>
        {
            var t = await db.Terminals.Include(x => x.Outlet).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (t is null) return Results.NotFound();
            var key = TerminalDirectory.NewDeviceKey();
            t.DeviceKeyHash = TerminalDirectory.HashKey(key);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new TerminalCreatedDto(ToDto(t), key));
        }).RequireAuthorization(Permissions.TerminalsManage);

        g.MapDelete("/{id:guid}", async (Guid id, OrganisationDbContext db, CancellationToken ct) =>
        {
            var t = await db.Terminals.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (t is null) return Results.NotFound();
            db.Terminals.Remove(t);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.TerminalsManage);

        // Device heartbeat. Written with ExecuteUpdate so a minute-by-minute ping does not fill the audit log.
        g.MapPost("/heartbeat", async (TerminalHeartbeatRequest req, OrganisationDbContext db, ICurrentUser user, IClock clock, HttpContext http, CancellationToken ct) =>
        {
            if (user.TerminalId is not { } terminalId) return Results.Problem("This device is not signed in as a registered terminal.", statusCode: 400);
            var now = clock.UtcNow;
            var ip = http.Connection.RemoteIpAddress?.ToString();
            var version = Clip(req.AppVersion, 32);
            var platform = Clip(req.Platform, 16);
            var pending = Math.Max(0, req.PendingOperations);
            var failed = Math.Max(0, req.FailedOperations);
            var nextSeq = Math.Max(1, (req.LastLocalSequence ?? 0) + 1);
            var syncAt = req.LastSyncAt is { } s && s <= now.AddMinutes(5) ? s : (DateTimeOffset?)null;
            var updated = await db.Terminals.Where(t => t.Id == terminalId).ExecuteUpdateAsync(u => u
                .SetProperty(t => t.LastSeenAt, now)
                .SetProperty(t => t.LastIpAddress, ip)
                .SetProperty(t => t.AppVersion, t => version ?? t.AppVersion)
                .SetProperty(t => t.Platform, t => platform ?? t.Platform)
                .SetProperty(t => t.PendingOperations, pending)
                .SetProperty(t => t.FailedOperations, failed)
                .SetProperty(t => t.LastSyncAt, t => syncAt ?? t.LastSyncAt)
                .SetProperty(t => t.NextLocalSequence, t => t.NextLocalSequence < nextSeq ? nextSeq : t.NextLocalSequence), ct);
            if (updated == 0) return Results.NotFound();
            var state = await db.Terminals.AsNoTracking().Where(t => t.Id == terminalId)
                .Select(t => new { t.IsActive, t.AllowOffline, t.NextLocalSequence }).FirstAsync(ct);
            return Results.Ok(new TerminalHeartbeatResponse(now, state.IsActive, state.AllowOffline, state.NextLocalSequence));
        }).RequireAuthorization();

        // A supervisor dropped offline steps the server refused. Nothing changes in sales; the decision is audited.
        g.MapPost("/discarded-sync", async (DiscardedSyncRequest req, OrganisationDbContext db, ICurrentUser user, IClock clock, HttpContext http, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Reason)) return Results.Problem("A reason is required.", statusCode: 400);
            if (req.Items is null || req.Items.Count == 0) return Results.Problem("Nothing to discard.", statusCode: 400);
            db.AuditLogs.Add(new Osampim.Infrastructure.Auditing.AuditLog
            {
                OccurredAt = clock.UtcNow, UserId = user.UserId, Username = user.Username, BranchId = user.BranchId, TerminalId = user.TerminalId,
                Module = "org", EntityType = "OfflineSync", EntityId = (user.TerminalId ?? user.UserId ?? Guid.Empty).ToString(), Operation = "Discard",
                After = System.Text.Json.JsonSerializer.Serialize(req.Items, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)),
                Reason = req.Reason.Trim().Length > 500 ? req.Reason.Trim()[..500] : req.Reason.Trim(),
                IpAddress = http.Connection.RemoteIpAddress?.ToString()
            });
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.PosVoid);

        // Called by a device on start-up (anonymous: the device key is the credential). Returns the offline cache payload.
        g.MapGet("/bootstrap", async (string deviceKey, OrganisationDbContext db, CancellationToken ct) =>
        {
            var hash = TerminalDirectory.HashKey(deviceKey);
            var t = await db.Terminals.AsNoTracking().Include(x => x.Outlet).ThenInclude(o => o.Branch).FirstOrDefaultAsync(x => x.DeviceKeyHash == hash && x.IsActive, ct);
            if (t is null) return Results.NotFound(new { message = "Unknown or inactive device key." });
            var company = await db.Companies.AsNoTracking().OrderBy(x => x.Id).FirstAsync(ct);
            var outlets = (await db.Outlets.AsNoTracking().Where(o => o.BranchId == t.BranchId && o.IsActive).OrderBy(o => o.SortOrder).Select(o => new { o, Count = o.Terminals.Count }).ToListAsync(ct)).Select(x => ToDto(x.o, x.Count)).ToList();
            var taxes = (await db.TaxComponents.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.ApplyOrder).ToListAsync(ct)).Select(x => ToDto(x)).ToList();
            var settings = await db.Settings.AsNoTracking().Where(s => s.BranchId == null || s.BranchId == t.BranchId).ToListAsync(ct);
            var merged = settings.Where(s => s.BranchId == null).ToDictionary(s => s.Key, s => s.Value);
            foreach (var s in settings.Where(s => s.BranchId != null)) merged[s.Key] = s.Value;
            var branchOutletCount = await db.Outlets.CountAsync(o => o.BranchId == t.BranchId, ct);
            return Results.Ok(new TerminalBootstrapDto(ToDto(company), ToDto(t.Outlet.Branch, branchOutletCount), ToDto(t.Outlet, 0), ToDto(t), outlets, taxes, merged));
        }).AllowAnonymous().RequireRateLimiting("public");
    }

    // ---------- Taxes ----------
    private static void MapTaxes(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/taxes").WithTags("Organisation");
        g.MapGet("/", async (OrganisationDbContext db, CancellationToken ct) =>
            Results.Ok((await db.TaxComponents.AsNoTracking().OrderBy(t => t.ApplyOrder).ThenBy(t => t.Code).ToListAsync(ct)).Select(x => ToDto(x))))
            .RequireAuthorization(Permissions.OrganisationView);

        g.MapPost("/", async (SaveTaxComponentRequest req, OrganisationDbContext db, CancellationToken ct) =>
        {
            var company = await db.Companies.OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
            if (company is null) return Results.Problem("Set up the company first.", statusCode: 400);
            var code = await Osampim.Shared.Codes.PickAsync(req.Code, req.Name, c => db.TaxComponents.IgnoreQueryFilters().AnyAsync(t => t.CompanyId == company.Id && t.Code == c, ct));
            if (await db.TaxComponents.AnyAsync(t => t.CompanyId == company.Id && t.Code == code, ct)) return Results.Problem("Tax code already exists.", statusCode: 409);
            var t = new TaxComponent { CompanyId = company.Id, Code = code };
            Apply(t, req);
            db.TaxComponents.Add(t);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/taxes/{t.Id}", ToDto(t));
        }).RequireAuthorization(Permissions.TaxManage);

        g.MapPut("/{id:guid}", async (Guid id, SaveTaxComponentRequest req, OrganisationDbContext db, CancellationToken ct) =>
        {
            var t = await db.TaxComponents.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (t is null) return Results.NotFound();
            Apply(t, req);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(t));
        }).RequireAuthorization(Permissions.TaxManage);

        g.MapGet("/preview", async (decimal amount, bool? inclusive, OrganisationDbContext db, CancellationToken ct) =>
        {
            var components = await db.TaxComponents.AsNoTracking().Where(t => t.IsActive).ToListAsync(ct);
            return Results.Ok(TaxCalculator.Compute(amount, components.ToInfos(), inclusive ?? true));
        }).RequireAuthorization(Permissions.OrganisationView);

        static void Apply(TaxComponent t, SaveTaxComponentRequest req)
        {
            t.Name = req.Name.Trim(); t.Rate = req.Rate; t.Mode = req.Mode; t.ApplyOrder = req.ApplyOrder; t.IsActive = req.IsActive;
            t.IncludedInPrice = req.IncludedInPrice; t.EffectiveFrom = req.EffectiveFrom; t.EffectiveTo = req.EffectiveTo;
        }
    }

    // ---------- Settings ----------
    private static void MapSettings(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/settings").WithTags("Organisation");
        g.MapGet("/", async (Guid? branchId, OrganisationDbContext db, ICurrentUser user, CancellationToken ct) =>
        {
            var bid = branchId ?? user.BranchId;
            var rows = await db.Settings.AsNoTracking().Where(s => s.BranchId == null || s.BranchId == bid).OrderBy(s => s.Key).ToListAsync(ct);
            return Results.Ok(rows.Select(s => new SettingDto(s.BranchId, s.Key, s.Value, s.Description)));
        }).RequireAuthorization(Permissions.OrganisationView);

        g.MapPut("/", async (SaveSettingsRequest req, OrganisationDbContext db, CancellationToken ct) =>
        {
            var existing = await db.Settings.Where(s => s.BranchId == req.BranchId).ToDictionaryAsync(s => s.Key, ct);
            foreach (var (key, value) in req.Values)
            {
                if (existing.TryGetValue(key, out var s)) s.Value = value;
                else db.Settings.Add(new Setting { BranchId = req.BranchId, Key = key, Value = value });
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Permissions.SettingsManage);
    }

    // ---------- mappers ----------
    internal static CompanyDto ToDto(Company c) => new(c.Id, c.Name, c.TradingName, c.TinNumber, c.VatRegistrationNumber, c.Address, c.Phone, c.Email, c.Website, c.LogoUrl, c.Currency, c.TimeZone);
    internal static BranchDto ToDto(Branch b, int outlets) => new(b.Id, b.CompanyId, b.Code, b.Name, b.Address, b.Phone, b.Email, b.IsActive, b.IsDefault, b.Currency, b.TimeZone, b.BusinessDayStart, outlets);
    internal static OutletDto ToDto(Outlet o, int terminals) => new(o.Id, o.BranchId, o.Code, o.Name, o.Type, o.IsActive, o.TrackTables, o.SendToKitchen, o.VendorId, o.ReceiptHeader, o.ReceiptFooter, o.SortOrder, terminals);
    private static string? Clip(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Length > max ? value.Trim()[..max] : value.Trim();

    internal static TerminalDto ToDto(Terminal t) => new(t.Id, t.BranchId, t.OutletId, t.Outlet.Name, t.Code, t.Name, t.IsActive, t.Platform, t.AppVersion, t.LastSeenAt, t.LastIpAddress, t.ReceiptPrinter, t.AllowOffline,
        t.NextLocalSequence, t.PendingOperations, t.FailedOperations, t.LastSyncAt, TerminalHardwareRules.Read(t.HardwareJson));
    internal static TaxComponentDto ToDto(TaxComponent t) => new(t.Id, t.Code, t.Name, t.Rate, t.Mode, t.ApplyOrder, t.IsActive, t.IncludedInPrice, t.EffectiveFrom, t.EffectiveTo);
}
