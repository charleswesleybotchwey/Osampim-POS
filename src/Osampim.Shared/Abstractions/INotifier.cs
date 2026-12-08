namespace Osampim.Shared.Abstractions;

/// <summary>Real-time push to connected clients (SignalR groups per branch, outlet, terminal and user). Best effort: callers never fail on it.</summary>
public interface INotifier
{
    Task BranchAsync(Guid branchId, string eventName, object payload, CancellationToken ct = default);
    Task OutletAsync(Guid outletId, string eventName, object payload, CancellationToken ct = default);
    Task TerminalAsync(Guid terminalId, string eventName, object payload, CancellationToken ct = default);
    Task UserAsync(Guid userId, string eventName, object payload, CancellationToken ct = default);
}
