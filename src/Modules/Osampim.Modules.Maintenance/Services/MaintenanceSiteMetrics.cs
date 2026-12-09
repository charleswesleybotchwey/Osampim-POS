using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Maintenance.Domain;
using Osampim.Modules.Maintenance.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Maintenance.Services;

/// <summary>Sprint 4.5 — maintenance for the owners' dashboard: faults reported and fixed that day; right now open and overdue tickets.</summary>
public sealed class MaintenanceSiteMetrics : ISiteMetricsSource
{
    private readonly MaintenanceDbContext _db;
    public MaintenanceSiteMetrics(MaintenanceDbContext db) { _db = db; }

    public async Task CollectAsync(SiteMetricsRequest r, SiteMetricsResult into, CancellationToken ct)
    {
        var mine = _db.Tickets.AsNoTracking().Where(t => t.CompanyId == r.CompanyId && t.BranchId == r.BranchId);
        into.Set("maint.reported", await mine.CountAsync(t => t.ReportedAt >= r.FromUtc && t.ReportedAt < r.ToUtc, ct));
        into.Set("maint.resolved", await mine.CountAsync(t => t.ResolvedAt >= r.FromUtc && t.ResolvedAt < r.ToUtc, ct));
        if (!r.IsToday) return;
        var open = mine.Where(t => t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Cancelled);
        into.Set("now.maint_open", await open.CountAsync(ct));
        into.Set("now.maint_overdue", await open.CountAsync(t => t.DueAt < r.NowUtc, ct));
        into.Set("now.maint_urgent", await open.CountAsync(t => t.Priority == TicketPriority.Urgent, ct));
    }
}
