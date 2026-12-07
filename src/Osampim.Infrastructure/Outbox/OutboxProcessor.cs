using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Osampim.Infrastructure.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;

namespace Osampim.Infrastructure.Outbox;

/// <summary>Polls the outbox and dispatches events to handlers. At-least-once; handlers must be idempotent.</summary>
public sealed class OutboxProcessor : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<OutboxProcessor> _log;

    public OutboxProcessor(IServiceScopeFactory scopes, ILogger<OutboxProcessor> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await ProcessBatchAsync(stoppingToken);
                await Task.Delay(processed > 0 ? TimeSpan.FromMilliseconds(200) : TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _log.LogError(ex, "Outbox batch failed");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task<int> ProcessBatchAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InfrastructureDbContext>();
        var bus = scope.ServiceProvider.GetRequiredService<IEventBus>();

        var batch = await db.OutboxMessages
            .Where(m => m.ProcessedAt == null && m.Attempts < 10)
            .OrderBy(m => m.Id)
            .Take(50)
            .ToListAsync(ct);

        foreach (var msg in batch)
        {
            try
            {
                var type = Type.GetType(msg.Type);
                if (type is null || JsonSerializer.Deserialize(msg.Payload, type, Json) is not IDomainEvent ev)
                {
                    msg.Attempts = 99;
                    msg.LastError = "Unknown event type";
                    continue;
                }
                await bus.PublishAsync(ev, ct);
                msg.ProcessedAt = DateTimeOffset.UtcNow;
                msg.LastError = null;
            }
            catch (Exception ex)
            {
                msg.Attempts++;
                msg.LastError = ex.Message;
                _log.LogWarning(ex, "Outbox message {Id} ({Type}) failed, attempt {Attempts}", msg.Id, msg.Type, msg.Attempts);
            }
        }

        await db.SaveChangesAsync(ct);
        return batch.Count;
    }
}

/// <summary>Resolves IDomainEventHandler&lt;T&gt; implementations from DI and invokes them.</summary>
public sealed class ServiceProviderEventBus : IEventBus
{
    private readonly IServiceProvider _services;
    public ServiceProviderEventBus(IServiceProvider services) => _services = services;

    public async Task PublishAsync(IDomainEvent domainEvent, CancellationToken ct)
    {
        var handlerType = typeof(IDomainEventHandler<>).MakeGenericType(domainEvent.GetType());
        foreach (var handler in _services.GetServices(handlerType))
        {
            if (handler is null) continue;
            var method = handlerType.GetMethod(nameof(IDomainEventHandler<IDomainEvent>.HandleAsync))!;
            await (Task)method.Invoke(handler, new object[] { domainEvent, ct })!;
        }
    }
}
