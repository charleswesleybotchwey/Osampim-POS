using Osampim.Modules.Cloud.Domain;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Cloud.Dtos;

// ================= between a property's server and the hub =================

public sealed record HelloResponse(Guid SiteId, string SiteName, string Company);
public sealed record BackupHealth(DateTimeOffset? LastRunAt, DateTimeOffset? NextRunAt, string? LastError, string? OffsiteTarget, bool Encrypted, DateTimeOffset? LastOffsiteAt,
    string? OffsiteError);
/// <summary>Sent every few minutes: what the server is and how it is doing right now ("now.*" figures).</summary>
public sealed record HeartbeatRequest(string AppVersion, string BranchName, string BranchCode, string Currency, string TimeZone, DateTimeOffset SentAt,
    Dictionary<string, decimal> Now, BackupHealth Backup);
public sealed record SnapshotPayload(DateOnly Date, Dictionary<string, decimal> Metrics, List<SiteBreakdown> Breakdowns);
public sealed record SnapshotBatch(List<SnapshotPayload> Snapshots);
public sealed record IngestResult(int Accepted);

/// <summary>Kept on the hub as the site's health.</summary>
public sealed record SiteHealth(DateTimeOffset SentAt, string AppVersion, Dictionary<string, decimal> Now, BackupHealth Backup);

// ================= hub: owners =================

public sealed record SiteCardDto(Guid Id, string Name, SiteStatus Status, string? BranchName, string? Currency, DateTimeOffset? LastSeenAt, bool Online, string? AppVersion,
    Dictionary<string, decimal> Metrics, Dictionary<string, decimal> Now, BackupHealth? Backup, int OpenAlerts, bool Estimated);
public sealed record AlertDto(Guid Id, Guid SiteId, string SiteName, string Kind, AlertSeverity Severity, string Message, DateTimeOffset RaisedAt, DateTimeOffset LastSeenAt,
    DateTimeOffset? ClearedAt, DateTimeOffset? AcknowledgedAt, string? AcknowledgedByName);
public sealed record OverviewDto(DateOnly Date, IReadOnlyList<SiteCardDto> Sites, Dictionary<string, decimal> Totals, IReadOnlyList<string> Currencies, IReadOnlyList<AlertDto> Alerts,
    IReadOnlyList<TrendPointDto> Trend);
public sealed record TrendPointDto(DateOnly Date, Guid SiteId, decimal Sales, decimal Rooms, decimal Occupancy);
public sealed record SeriesPointDto(DateOnly Date, Dictionary<string, decimal> Metrics);
public sealed record SiteDetailDto(SiteCardDto Site, DateOnly From, DateOnly To, IReadOnlyList<SeriesPointDto> Series, DateOnly? BreakdownDate, IReadOnlyList<SiteBreakdown> Breakdowns,
    IReadOnlyList<AlertDto> Alerts, Dictionary<string, decimal> PeriodTotals);

// ================= hub: managing sites =================

public sealed record SiteDto(Guid Id, string Name, SiteStatus Status, string KeyPrefix, DateTimeOffset CreatedAt, string CreatedByName, DateTimeOffset? LinkedAt, DateTimeOffset? LastSeenAt,
    string? LastAddress, string? AppVersion, string? BranchName, string? BranchCode, DateOnly? LastSnapshotDate);
public sealed record SaveSiteRequest(string Name);
/// <summary>Key is shown this once; the hub keeps only its hash.</summary>
public sealed record SiteKeyDto(SiteDto Site, string Key);

// ================= branch: the link =================

public sealed record LinkRequest(string HubUrl, string Key);
public sealed record LinkDto(bool Linked, string? HubUrl, Guid? SiteId, string? SiteName, string? HubCompany, bool Enabled, DateTimeOffset? LinkedAt, string? LinkedByName,
    DateTimeOffset? LastPushAt, DateTimeOffset? LastErrorAt, string? LastError, DateOnly? BackfillFrom, bool IsHub);
