namespace Osampim.Shared.Abstractions;

/// <summary>
/// Sprint 4.5 — what a property's server tells its owners' cloud hub about one business day. Each module contributes its own figures
/// (keys are "area.name", e.g. sales.total, rooms.occupied); "now.*" keys describe the moment of collection and are only sent for today.
/// </summary>
public sealed record SiteMetricsRequest(Guid CompanyId, Guid BranchId, DateOnly Date, DateTimeOffset FromUtc, DateTimeOffset ToUtc, bool IsToday, DateTimeOffset NowUtc);

/// <summary>A figure split by something (sales by outlet, by payment method).</summary>
public sealed record SiteBreakdown(string Key, string Label, decimal Value);

public sealed class SiteMetricsResult
{
    public Dictionary<string, decimal> Metrics { get; } = new(StringComparer.Ordinal);
    public List<SiteBreakdown> Breakdowns { get; } = new();

    public SiteMetricsResult Set(string key, decimal value) { Metrics[key] = value; return this; }
    public SiteMetricsResult Add(string key, string label, decimal value) { if (value != 0) Breakdowns.Add(new SiteBreakdown(key, label, value)); return this; }
}

/// <summary>Implemented by modules; called by the Cloud module without a signed-in user, so it must filter by company and branch itself.</summary>
public interface ISiteMetricsSource
{
    Task CollectAsync(SiteMetricsRequest request, SiteMetricsResult into, CancellationToken ct);
}

/// <summary>Collects a business day's figures from every module (used by the cloud link and the group reports).</summary>
public sealed class SiteMetricsCollector
{
    private readonly IEnumerable<ISiteMetricsSource> _sources;
    public SiteMetricsCollector(IEnumerable<ISiteMetricsSource> sources) { _sources = sources; }

    /// <summary>Errors in one module are passed to <paramref name="onError"/> and the rest still count.</summary>
    public async Task<SiteMetricsResult> CollectAsync(Guid companyId, Guid branchId, DateOnly date, TimeZoneInfo tz, DateTimeOffset nowUtc, CancellationToken ct,
        Action<ISiteMetricsSource, Exception>? onError = null)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, tz).DateTime);
        var r = new SiteMetricsRequest(companyId, branchId, date, Osampim.Shared.Reporting.ReportPeriod.StartOf(date, tz), Osampim.Shared.Reporting.ReportPeriod.StartOf(date.AddDays(1), tz), date == today, nowUtc);
        var into = new SiteMetricsResult();
        foreach (var s in _sources)
        {
            try { await s.CollectAsync(r, into, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { onError?.Invoke(s, ex); }
        }
        return into;
    }
}
