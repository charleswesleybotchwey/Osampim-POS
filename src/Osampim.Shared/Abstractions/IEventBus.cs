using Osampim.Shared.Domain;

namespace Osampim.Shared.Abstractions;

/// <summary>In-process dispatch of domain events to registered handlers (fed by the outbox processor).</summary>
public interface IEventBus
{
    Task PublishAsync(IDomainEvent domainEvent, CancellationToken ct);
}
