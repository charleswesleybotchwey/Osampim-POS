using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Portal.Domain;
using Osampim.Modules.Portal.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Portal.Services;

/// <summary>Sprint 4.5 — online for the owners' dashboard: bookings made on the booking site that day; right now guest orders waiting for staff.</summary>
public sealed class PortalSiteMetrics : ISiteMetricsSource
{
    private readonly PortalDbContext _db;
    public PortalSiteMetrics(PortalDbContext db) { _db = db; }

    public async Task CollectAsync(SiteMetricsRequest r, SiteMetricsResult into, CancellationToken ct)
    {
        var made = await _db.OnlineBookings.AsNoTracking().Where(b => b.CompanyId == r.CompanyId && b.BranchId == r.BranchId && b.CreatedAt >= r.FromUtc && b.CreatedAt < r.ToUtc)
            .Select(b => b.GrandTotal).ToListAsync(ct);
        into.Set("online.bookings", made.Count).Set("online.booking_value", made.Sum());
        if (r.IsToday)
            into.Set("now.guest_orders_waiting", await _db.GuestRequests.AsNoTracking().CountAsync(x => x.CompanyId == r.CompanyId && x.BranchId == r.BranchId
                && x.Status == RequestStatus.Pending, ct));
    }
}
