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
            version = typeof(SystemEndpoints).Assembly.GetName().Version?.ToString(3),
            environment = env.EnvironmentName,
            deploymentMode = config["Deployment:Mode"] ?? "Branch",
            cloudHub = string.Equals(config["Deployment:Mode"], "Cloud", StringComparison.OrdinalIgnoreCase),
            modules = modules.Select(m => m.Name),
            serverTime = DateTimeOffset.UtcNow
        })).AllowAnonymous();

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
