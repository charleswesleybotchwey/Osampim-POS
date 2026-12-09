using Osampim.Shared.Domain;

namespace Osampim.Modules.Cloud.Domain;

public enum SiteStatus { Active = 1, Revoked = 2 }
public enum AlertSeverity { Info = 1, Warning = 2, Critical = 3 }

// ================= on the cloud hub (Deployment:Mode = Cloud) =================

/// <summary>A property whose server reports to this hub. It authenticates with a key shown once when the site is added (only its hash is kept).</summary>
public sealed class CloudSite : Entity
{
    public CloudSite() { }
    public CloudSite(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public SiteStatus Status { get; set; } = SiteStatus.Active;
    /// <summary>The first characters of the key, to recognise it.</summary>
    public string KeyPrefix { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public DateTimeOffset? LinkedAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public string? LastAddress { get; set; }
    public string? AppVersion { get; set; }
    /// <summary>The branch's own name, code, currency and time zone as it reported them.</summary>
    public string? BranchName { get; set; }
    public string? BranchCode { get; set; }
    public string? Currency { get; set; }
    public string? TimeZone { get; set; }
    /// <summary>The last heartbeat's health: live figures and backup state (JSON).</summary>
    public string? HealthJson { get; set; }
    public DateOnly? LastSnapshotDate { get; set; }
}

/// <summary>One business day of a site: its figures and breakdowns, replaced each time the site sends that day again.</summary>
public sealed class SiteSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SiteId { get; set; }
    public DateOnly Date { get; set; }
    public string MetricsJson { get; set; } = "{}";
    public string BreakdownsJson { get; set; } = "[]";
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>Something an owner should look at; one open alert per site and kind, cleared when the condition ends.</summary>
public sealed class SiteAlert
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid SiteId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public AlertSeverity Severity { get; set; }
    public string Message { get; set; } = string.Empty;
    public DateTimeOffset RaisedAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    public DateTimeOffset? ClearedAt { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public string? AcknowledgedByName { get; set; }
}

// ================= on a property's own server =================

/// <summary>This branch's connection to its owners' cloud hub.</summary>
public sealed class HubLink : Entity
{
    public HubLink() { }
    public HubLink(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string HubUrl { get; set; } = string.Empty;
    public Guid SiteId { get; set; }
    public string SiteName { get; set; } = string.Empty;
    public string? HubCompany { get; set; }
    /// <summary>The site key (sent as a bearer token). Replace it on the hub to cut this server off.</summary>
    public string SiteKey { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public DateTimeOffset LinkedAt { get; set; }
    public string LinkedByName { get; set; } = string.Empty;
    public DateTimeOffset? LastPushAt { get; set; }
    public DateTimeOffset? LastErrorAt { get; set; }
    public string? LastError { get; set; }
    /// <summary>Earlier days are sent once after linking; this is the oldest day still to send (null when done).</summary>
    public DateOnly? BackfillFrom { get; set; }
}
