using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Osampim.Infrastructure.Persistence;

namespace Osampim.Infrastructure.Sync;

/// <summary>Deletes idempotency records older than Sync:IdempotencyRetentionDays (default 14), well past the offline window.</summary>
public sealed class IdempotencyCleanupService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IConfiguration _configuration;
    private readonly ILogger<IdempotencyCleanupService> _log;

    public IdempotencyCleanupService(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<IdempotencyCleanupService> log)
    {
        _scopes = scopes; _configuration = configuration; _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<InfrastructureDbContext>();
                var cutoff = DateTimeOffset.UtcNow.AddDays(-Math.Max(1, _configuration.GetValue("Sync:IdempotencyRetentionDays", 14)));
                var removed = await db.IdempotencyRecords.Where(r => r.CreatedAt < cutoff).ExecuteDeleteAsync(stoppingToken);
                if (removed > 0) _log.LogInformation("Removed {Count} expired idempotency records", removed);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { _log.LogWarning(ex, "Idempotency cleanup failed"); }
            try { await Task.Delay(TimeSpan.FromHours(6), stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}
