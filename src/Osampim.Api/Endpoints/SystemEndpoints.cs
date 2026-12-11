using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Backups;
using Osampim.Infrastructure.Persistence;
using Osampim.Shared.Modules;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Api.Endpoints;

public static class SystemEndpoints
{
    public static void Map(IEndpointRouteBuilder app, IReadOnlyList<IModule> modules)
    {
        var g = app.MapGroup("/api/system").WithTags("System");

        g.MapGet("/info", (IConfiguration config, IHostEnvironment env) => Results.Ok(new
        {
            product = "Osampim POS",
            version = Osampim.Api.Onboarding.ServerVersion.Current,
            environment = env.EnvironmentName,
            deploymentMode = config["Deployment:Mode"] ?? "Branch",
            cloudHub = string.Equals(config["Deployment:Mode"], "Cloud", StringComparison.OrdinalIgnoreCase),
            modules = modules.Select(m => m.Name),
            serverTime = DateTimeOffset.UtcNow
        })).AllowAnonymous();

        // Sprint 5.4: this PC's network addresses (for the "connect a device" QR code) and server updates.
        g.MapGet("/addresses", (HttpContext http) =>
        {
            var port = http.Connection.LocalPort is > 0 and var p ? p : 5000;
            return Results.Ok(new { port, urls = Osampim.Api.Onboarding.ServerVersion.LanAddresses().Select(a => $"http://{a}:{port}") });
        }).RequireAuthorization(Permissions.TerminalsManage);
        // How this server is reached: on the property's network, privately from outside (Tailscale on the server PC), or as an online server.
        g.MapGet("/remote-access", async (HttpContext http, IConfiguration config, Osampim.Api.Onboarding.TailscaleProbe tailscale, CancellationToken ct) =>
        {
            var port = http.Connection.LocalPort is > 0 and var p ? p : 5000;
            var online = string.Equals(config["Proxy:Enabled"], "true", StringComparison.OrdinalIgnoreCase);
            var ts = online ? null : await tailscale.StateAsync(port, ct);
            return Results.Ok(new
            {
                kind = online ? "online" : "onsite",
                address = online ? $"https://{http.Request.Host.Value}" : null,
                local = online ? Array.Empty<string>() : Osampim.Api.Onboarding.ServerVersion.LanAddresses().Select(a => $"http://{a}:{port}").ToArray(),
                tailscale = ts
            });
        }).RequireAuthorization(Permissions.TerminalsManage);
        g.MapGet("/update", (Osampim.Api.Onboarding.UpdateService u) => Results.Ok(u.State())).RequireAuthorization(Permissions.SystemUpdate);
        g.MapPost("/update/check", async (Osampim.Api.Onboarding.UpdateService u, CancellationToken ct) => Results.Ok(await u.CheckAsync(ct))).RequireAuthorization(Permissions.SystemUpdate);
        g.MapPost("/update/install", (Osampim.Api.Onboarding.UpdateService u, Osampim.Shared.Abstractions.ICurrentUser user) =>
            u.Start(user.Username) is { } why ? Results.Problem(why, statusCode: 409) : Results.Accepted("/api/system/update", u.State())).RequireAuthorization(Permissions.SystemUpdate);

        g.MapGet("/backups", (BackupStatus status) => Results.Ok(status)).RequireAuthorization(Permissions.BackupsManage);

        g.MapPost("/backups/run", async (BackupService service, CancellationToken ct) =>
        {
            var file = await service.RunBackupAsync(ct);
            return file is null ? Results.Problem("Backup failed — see server log.", statusCode: 500) : Results.Ok(new { file });
        }).RequireAuthorization(Permissions.BackupsManage);

        // Sprint 4.5: checks that encrypted backups can be written to the off-site destination (writes, lists and deletes a small test file).
        g.MapPost("/backups/test-offsite", async (BackupService service, CancellationToken ct) =>
            await service.TestOffsiteAsync(ct) is { } error ? Results.Problem(error, statusCode: 400) : Results.Ok(new { ok = true })).RequireAuthorization(Permissions.BackupsManage);

        g.MapGet("/audit", async (InfrastructureDbContext db, string? entityType, string? entityId, Guid? userId,
            DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize, CancellationToken ct) =>
        {
            var pr = new PageRequest(page ?? 1, pageSize ?? 50);
            var q = db.AuditLogs.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(entityType)) q = q.Where(a => a.EntityType == entityType);
            if (!string.IsNullOrWhiteSpace(entityId)) q = q.Where(a => a.EntityId == entityId);
            if (userId is not null) q = q.Where(a => a.UserId == userId);
            if (from is not null) q = q.Where(a => a.OccurredAt >= from);
            if (to is not null) q = q.Where(a => a.OccurredAt <= to);
            var total = await q.LongCountAsync(ct);
            var items = await q.OrderByDescending(a => a.Id).Skip(pr.Skip).Take(pr.Take).ToListAsync(ct);
            return Results.Ok(new PagedResult<Osampim.Infrastructure.Auditing.AuditLog>(items, pr.Page, pr.Take, total));
        }).RequireAuthorization(Permissions.AuditView);
    }
}
