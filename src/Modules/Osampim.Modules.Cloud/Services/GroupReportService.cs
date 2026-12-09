using Microsoft.Extensions.Caching.Memory;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Reporting;
using Osampim.Shared.Results;

namespace Osampim.Modules.Cloud.Services;

public sealed record GroupBranchRow(Guid BranchId, string Code, string Name, string Currency, Dictionary<string, decimal> Metrics);
public sealed record GroupDayRow(DateOnly Date, Dictionary<string, decimal> Totals, Dictionary<Guid, decimal> TakingsByBranch);
public sealed record GroupBreakdownRow(string Key, string Branch, string Label, decimal Value);
public sealed record GroupReportDto(DateOnly From, DateOnly To, IReadOnlyList<GroupBranchRow> Branches, Dictionary<string, decimal> Totals, IReadOnlyList<GroupDayRow> Days,
    IReadOnlyList<GroupBreakdownRow> Breakdowns, IReadOnlyList<string> Currencies);

/// <summary>
/// Sprint 5.1 — consolidated reporting on this server: every branch side by side for a period (takings, outlet sales, rooms, occupancy,
/// ADR, RevPAR, till variances, events, staff), with group totals and day-by-day figures. Head-office users see every branch; branch users their own.
/// Figures come from the same per-module sources as the cloud hub, so the two always agree.
/// </summary>
public sealed class GroupReportService
{
    public const int MaxDays = 92;
    private readonly SiteMetricsCollector _collector;
    private readonly CloudContext _ctx;
    private readonly IMemoryCache _cache;

    public GroupReportService(SiteMetricsCollector collector, CloudContext ctx, IMemoryCache cache) { _collector = collector; _ctx = ctx; _cache = cache; }

    public async Task<Result<GroupReportDto>> ReportAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var tz = _ctx.Clock.TimeZone;
        var (period, error) = ReportPeriod.Resolve(from, to, _ctx.Now, tz);
        if (period is null) return Error.Validation(error!);
        if (period.To.DayNumber - period.From.DayNumber + 1 > MaxDays) return Error.Validation($"Choose at most {MaxDays} days.");
        var all = (await _ctx.Branches.ListAsync(ct)).Where(b => b.CompanyId == _ctx.CompanyId).ToList();
        var branches = _ctx.BranchId is { } mine ? all.Where(b => b.BranchId == mine).ToList() : all;
        var today = _ctx.Today;
        var rows = new List<GroupBranchRow>();
        var perDay = new Dictionary<DateOnly, List<(Guid Branch, Dictionary<string, decimal> M)>>();
        var breakdowns = new List<GroupBreakdownRow>();
        foreach (var b in branches.OrderBy(b => b.Name))
        {
            var days = new List<IReadOnlyDictionary<string, decimal>>();
            var outlet = new Dictionary<(string Key, string Label), decimal>();
            for (var d = period.From; d <= period.To; d = d.AddDays(1))
            {
                var m = await DayAsync(b.CompanyId, b.BranchId, d, tz, d >= today.AddDays(-1), ct);
                days.Add(m.Metrics);
                (perDay.TryGetValue(d, out var list) ? list : perDay[d] = new()).Add((b.BranchId, m.Metrics));
                foreach (var x in m.Breakdowns) outlet[(x.Key, x.Label)] = outlet.GetValueOrDefault((x.Key, x.Label)) + x.Value;
            }
            rows.Add(new GroupBranchRow(b.BranchId, b.Code, b.Name, b.Currency, CloudMath.Sum(days)));
            breakdowns.AddRange(outlet.OrderByDescending(kv => kv.Value).Select(kv => new GroupBreakdownRow(kv.Key.Key, b.Name, kv.Key.Label, Math.Round(kv.Value, 2))));
        }
        var dayRows = perDay.OrderBy(kv => kv.Key).Select(kv => new GroupDayRow(kv.Key, CloudMath.Sum(kv.Value.Select(x => (IReadOnlyDictionary<string, decimal>)x.M)),
            kv.Value.ToDictionary(x => x.Branch, x => CloudMath.WithDerived(x.M).GetValueOrDefault("revenue.total")))).ToList();
        return new GroupReportDto(period.From, period.To, rows, CloudMath.Sum(rows.Select(r => (IReadOnlyDictionary<string, decimal>)r.Metrics)), dayRows, breakdowns,
            branches.Select(b => b.Currency).Distinct().ToList());
    }

    /// <summary>Days before yesterday change rarely, so they are kept for ten minutes; today and yesterday are always read fresh.</summary>
    private async Task<SiteMetricsResult> DayAsync(Guid company, Guid branch, DateOnly d, TimeZoneInfo tz, bool fresh, CancellationToken ct)
    {
        var key = $"group:{branch}:{d}";
        if (!fresh && _cache.TryGetValue(key, out SiteMetricsResult? hit) && hit is not null) return hit;
        var m = await _collector.CollectAsync(company, branch, d, tz, _ctx.Now, ct);
        m.Metrics.Keys.Where(k => k.StartsWith("now.", StringComparison.Ordinal)).ToList().ForEach(k => m.Metrics.Remove(k));
        if (!fresh) _cache.Set(key, m, TimeSpan.FromMinutes(10));
        return m;
    }

    /// <summary>The report as CSV (one row per branch, then the total).</summary>
    public static string Csv(GroupReportDto r)
    {
        var cols = new (string Key, string Head)[]
        {
            ("revenue.total", "Takings"), ("sales.total", "Outlet sales"), ("sales.bills", "Bills"), ("sales.average_bill", "Average bill"), ("sales.refunds", "Refunds"),
            ("sales.void_total", "Voids"), ("rooms.revenue", "Room revenue"), ("rooms.available", "Room nights available"), ("rooms.occupied", "Room nights sold"),
            ("rooms.occupancy", "Occupancy %"), ("rooms.adr", "ADR"), ("rooms.revpar", "RevPAR"), ("cash.variance", "Till variance"), ("events.received", "Event payments"), ("memberships.received", "Membership payments"), ("memberships.visits", "Member visits"),
            ("payments.gateway", "Gateway payments")
        };
        static string Q(string s) => s.Contains(',') || s.Contains('"') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Branch," + string.Join(",", cols.Select(c => c.Head)));
        foreach (var b in r.Branches) sb.AppendLine(Q(b.Name) + "," + string.Join(",", cols.Select(c => b.Metrics.GetValueOrDefault(c.Key).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        sb.AppendLine("All branches," + string.Join(",", cols.Select(c => r.Totals.GetValueOrDefault(c.Key).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        return sb.ToString();
    }
}
