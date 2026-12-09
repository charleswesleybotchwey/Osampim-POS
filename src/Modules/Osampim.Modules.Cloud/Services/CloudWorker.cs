using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Osampim.Modules.Cloud.Services;

/// <summary>Every minute: on a hub, checks for properties gone quiet; on a linked property, reports to the hub every Cloud:PushMinutes (5).</summary>
public sealed class CloudWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<CloudWorker> _log;
    private readonly int _pushMinutes;

    public CloudWorker(IServiceScopeFactory scopes, ILogger<CloudWorker> log, IConfiguration config)
    {
        _scopes = scopes; _log = log; _pushMinutes = Math.Clamp(config.GetValue("Cloud:PushMinutes", 5), 1, 60);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(40), stoppingToken);
        var lastPush = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<HubService>().SweepAsync(stoppingToken);
                if (DateTimeOffset.UtcNow - lastPush >= TimeSpan.FromMinutes(_pushMinutes))
                {
                    lastPush = DateTimeOffset.UtcNow;
                    await scope.ServiceProvider.GetRequiredService<LinkService>().RunAsync(stoppingToken);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "Cloud upkeep failed"); }
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
