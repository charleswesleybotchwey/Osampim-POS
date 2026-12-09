using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Organisation.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Organisation.Services;

/// <summary>Sprint 4.5 — tills and tablets for the owners' dashboard (right now only): offline work waiting or failed to sync, devices not heard from.</summary>
public sealed class TerminalSiteMetrics : ISiteMetricsSource
{
    private readonly OrganisationDbContext _db;
    public TerminalSiteMetrics(OrganisationDbContext db) { _db = db; }

    public async Task CollectAsync(SiteMetricsRequest r, SiteMetricsResult into, CancellationToken ct)
    {
        if (!r.IsToday) return;
        var t = await _db.Terminals.AsNoTracking().Where(x => x.BranchId == r.BranchId && x.IsActive)
            .Select(x => new { x.PendingOperations, x.FailedOperations, x.LastSeenAt }).ToListAsync(ct);
        into.Set("now.terminals", t.Count).Set("now.offline_pending", t.Sum(x => x.PendingOperations)).Set("now.offline_failed", t.Sum(x => x.FailedOperations))
            .Set("now.terminals_seen", t.Count(x => x.LastSeenAt > r.NowUtc.AddHours(-1)));
    }
}
