using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;

namespace Osampim.Api.Hubs;

/// <summary>
/// Real-time fan-out. Clients join groups for their branch, outlet and terminal; modules push
/// events (new kitchen ticket, table status, low stock, folio posted) through <see cref="INotifier"/>.
/// </summary>
[Authorize]
public sealed class NotificationsHub : Hub
{
    private readonly ICurrentUser _user;
    private readonly IBranchDirectory _branches;
    public NotificationsHub(ICurrentUser user, IBranchDirectory branches) { _user = user; _branches = branches; }

    public override async Task OnConnectedAsync()
    {
        if (_user.BranchId is { } b) await Groups.AddToGroupAsync(Context.ConnectionId, $"branch:{b}");
        if (_user.OutletId is { } o) await Groups.AddToGroupAsync(Context.ConnectionId, $"outlet:{o}");
        if (_user.TerminalId is { } t) await Groups.AddToGroupAsync(Context.ConnectionId, $"terminal:{t}");
        if (_user.UserId is { } u) await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{u}");
        await base.OnConnectedAsync();
    }

    /// <summary>Kitchen displays and managers may subscribe to outlets other than their own.</summary>
    /// Only outlets in the caller's own branch (or company, for staff not tied to a branch): another property's orders stay private.
    public async Task SubscribeOutlet(Guid outletId)
    {
        var mine = await _branches.ListOutletsAsync(_user.BranchId, Context.ConnectionAborted);
        if (!mine.Any(o => o.OutletId == outletId)) throw new HubException("That outlet is not one of yours.");
        await Groups.AddToGroupAsync(Context.ConnectionId, $"outlet:{outletId}");
    }
    public Task UnsubscribeOutlet(Guid outletId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, $"outlet:{outletId}");
}

public sealed class SignalRNotifier : INotifier
{
    private readonly IHubContext<NotificationsHub> _hub;
    public SignalRNotifier(IHubContext<NotificationsHub> hub) => _hub = hub;
    public Task BranchAsync(Guid branchId, string eventName, object payload, CancellationToken ct = default) => _hub.Clients.Group($"branch:{branchId}").SendAsync(eventName, payload, ct);
    public Task OutletAsync(Guid outletId, string eventName, object payload, CancellationToken ct = default) => _hub.Clients.Group($"outlet:{outletId}").SendAsync(eventName, payload, ct);
    public Task TerminalAsync(Guid terminalId, string eventName, object payload, CancellationToken ct = default) => _hub.Clients.Group($"terminal:{terminalId}").SendAsync(eventName, payload, ct);
    public Task UserAsync(Guid userId, string eventName, object payload, CancellationToken ct = default) => _hub.Clients.Group($"user:{userId}").SendAsync(eventName, payload, ct);
}
