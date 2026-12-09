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
