using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Hr.Domain;
using Osampim.Modules.Hr.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Hr.Services;

/// <summary>Sprint 4.5 — staff for the owners' dashboard: who clocked in that day and how many were late; right now who is on duty.</summary>
public sealed class HrSiteMetrics : ISiteMetricsSource
{
    private readonly HrDbContext _db;
    public HrSiteMetrics(HrDbContext db) { _db = db; }

    public async Task CollectAsync(SiteMetricsRequest r, SiteMetricsResult into, CancellationToken ct)
    {
        var day = await _db.Attendance.AsNoTracking().Where(a => a.CompanyId == r.CompanyId && a.BranchId == r.BranchId && a.Date == r.Date)
            .Select(a => new { a.EmployeeId, a.LateMinutes, a.ClockOut }).ToListAsync(ct);
        into.Set("staff.attended", day.Select(a => a.EmployeeId).Distinct().Count()).Set("staff.late", day.Count(a => a.LateMinutes > 0));
        if (r.IsToday) into.Set("now.staff_on_duty", day.Where(a => a.ClockOut == null).Select(a => a.EmployeeId).Distinct().Count());
    }
}
