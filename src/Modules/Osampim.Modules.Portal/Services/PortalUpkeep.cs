using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Portal.Domain;
using Osampim.Modules.Portal.Dtos;
using Osampim.Modules.Portal.Persistence;
using Osampim.Shared.Domain;

namespace Osampim.Modules.Portal.Services;

/// <summary>Background work of the online surfaces: releasing unpaid holds, closing unanswered table requests, sending channel webhooks.</summary>
public sealed class PortalUpkeep
{
    private readonly BookingService _bookings;
    private readonly QrService _qr;
    private readonly ChannelService _channels;
    private readonly PortalDbContext _db;
    private readonly PortalContext _ctx;

    public PortalUpkeep(BookingService bookings, QrService qr, ChannelService channels, PortalDbContext db, PortalContext ctx)
    {
        _bookings = bookings; _qr = qr; _channels = channels; _db = db; _ctx = ctx;
    }

    public async Task<RunResultDto> RunAsync(CancellationToken ct)
    {
        var expired = await _bookings.ExpireHoldsAsync(ct);
        var stale = await _qr.ExpireStaleAsync(ct);
        var (sent, failed) = await _channels.SendDueAsync(ct);
        return new RunResultDto(expired, sent, failed, stale);
    }

    public async Task<OverviewDto> OverviewAsync(Guid? branchId, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(branchId, ct);
        var company = _ctx.CompanyId;
        var site = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == branch && x.CompanyId == company, ct);
        var since = _ctx.Now.AddHours(-24);
        var channels = await _db.ChannelConnections.AsNoTracking().Where(c => c.BranchId == branch && c.CompanyId == company && c.IsActive).Select(c => c.Id).ToListAsync(ct);
        return new OverviewDto(
            await _db.GuestRequests.CountAsync(x => x.BranchId == branch && x.CompanyId == company && x.Status == RequestStatus.Pending, ct),
            await _db.OnlineBookings.CountAsync(x => x.BranchId == branch && x.CompanyId == company && x.State == BookingState.Held, ct),
            await _db.OnlineBookings.CountAsync(x => x.BranchId == branch && x.CompanyId == company && x.CreatedAt >= since, ct),
            await _db.Enquiries.CountAsync(x => x.BranchId == branch && x.CompanyId == company && x.Status == EnquiryStatus.New, ct),
            channels.Count,
            await _db.ChannelPushes.CountAsync(p => channels.Contains(p.ConnectionId) && p.Status == PushStatus.Failed, ct),
            site is not null, site?.BookingEnabled == true, site?.QrEnabled == true);
    }
}

/// <summary>Reacts to front-desk changes: guests' online bookings follow their reservation, and channels hear about availability and bookings.</summary>
public sealed class PortalEventsHandler : IDomainEventHandler<ReservationChanged>, IDomainEventHandler<InventoryChanged>, IDomainEventHandler<GatewayChargeSucceeded>
{
    private readonly BookingService _bookings;
    private readonly ChannelService _channels;
    public PortalEventsHandler(BookingService bookings, ChannelService channels) { _bookings = bookings; _channels = channels; }

    public async Task HandleAsync(ReservationChanged e, CancellationToken ct)
    {
        await _bookings.OnReservationChangedAsync(e, ct);
        await _channels.OnReservationChangedAsync(e, ct);
    }

    public Task HandleAsync(InventoryChanged e, CancellationToken ct) => _channels.OnInventoryChangedAsync(e, ct);
    public Task HandleAsync(GatewayChargeSucceeded e, CancellationToken ct) => _bookings.OnChargeSucceededAsync(e, ct);
}

public sealed class PortalWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PortalWorker> _log;
    public PortalWorker(IServiceScopeFactory scopes, ILogger<PortalWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(25), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var r = await scope.ServiceProvider.GetRequiredService<PortalUpkeep>().RunAsync(stoppingToken);
                if (r.Expired + r.Pushed + r.Failed + r.StaleRequests > 0)
                    _log.LogInformation("Online upkeep: {Expired} holds released, {Stale} table requests closed, {Pushed} webhooks sent, {Failed} failed", r.Expired, r.StaleRequests, r.Pushed, r.Failed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "Online upkeep failed"); }
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }
}
