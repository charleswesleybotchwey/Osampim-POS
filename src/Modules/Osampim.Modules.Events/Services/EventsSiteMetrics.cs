using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Events.Domain;
using Osampim.Modules.Events.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Events.Services;

/// <summary>Sprint 4.5 — events for the owners' dashboard: confirmed events held that day and money received for events.</summary>
public sealed class EventsSiteMetrics : ISiteMetricsSource
{
    private readonly EventsDbContext _db;
    public EventsSiteMetrics(EventsDbContext db) { _db = db; }

    public async Task CollectAsync(SiteMetricsRequest r, SiteMetricsResult into, CancellationToken ct)
    {
        into.Set("events.held", await _db.Events.AsNoTracking().CountAsync(e => e.CompanyId == r.CompanyId && e.BranchId == r.BranchId
            && (e.Status == EventStatus.Confirmed || e.Status == EventStatus.Invoiced) && e.StartAt < r.ToUtc && e.EndAt > r.FromUtc, ct));
        var received = await _db.Payments.AsNoTracking().Where(p => p.CompanyId == r.CompanyId && p.BranchId == r.BranchId && p.Date == r.Date).Select(p => p.Amount).ToListAsync(ct);
        into.Set("events.received", received.Sum());
    }
}
