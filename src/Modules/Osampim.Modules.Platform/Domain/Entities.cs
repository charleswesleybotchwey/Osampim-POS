using Osampim.Shared.Domain;

namespace Osampim.Modules.Platform.Domain;

public enum DeliveryStatus { Pending = 1, Sent = 2, Failed = 3 }

/// <summary>One row: when this installation started (its trial), the installed licence and the white-label branding.</summary>
public sealed class PlatformState : Entity
{
    /// <summary>The latest business day this server has seen (DateOnly.DayNumber): turning the clock back does not bring an expired licence back.</summary>
    public int LastSeenDay { get; set; }
    public PlatformState() { }
    public PlatformState(Guid id) : base(id) { }
    public DateTimeOffset InstalledAt { get; set; }
    public string? LicenceText { get; set; }
    public DateTimeOffset? LicenceInstalledAt { get; set; }
    public string? LicenceInstalledByName { get; set; }
    public string? ProductName { get; set; }
    public string? ShortName { get; set; }
    public byte[]? Logo { get; set; }
    public string? LogoType { get; set; }
    public string? PrimaryColor { get; set; }
    public string? SupportEmail { get; set; }
    public string? SupportPhone { get; set; }
    public string? SupportUrl { get; set; }
    public bool ShowPoweredBy { get; set; } = true;
    public DateTimeOffset? BrandingUpdatedAt { get; set; }
    public string? BrandingUpdatedByName { get; set; }
}

/// <summary>A key another system uses to call the public API (/api/v1). Only its hash is kept.</summary>
public sealed class ApiKey : Entity
{
    public ApiKey() { }
    public ApiKey(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    /// <summary>The branch its bookings and figures are for (null: the default branch).</summary>
    public Guid? BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;
    public string Hash { get; set; } = string.Empty;
    public List<string> Scopes { get; set; } = new();
    public DateTimeOffset CreatedAt { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public DateTimeOffset? LastUsedAt { get; set; }
    public DateOnly? ExpiresOn { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

/// <summary>An address told about events here (bookings, bills, payments, memberships), signed with its secret.</summary>
public sealed class Webhook : Entity
{
    public Webhook() { }
    public Webhook(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Secret { get; set; } = string.Empty;
    public List<string> Events { get; set; } = new();
    public bool Active { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public int FailCount { get; set; }
    public DateTimeOffset? LastSuccessAt { get; set; }
    public DateTimeOffset? LastFailureAt { get; set; }
    public string? LastError { get; set; }
}

public sealed class WebhookDelivery
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WebhookId { get; set; }
    public string Event { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public DeliveryStatus Status { get; set; } = DeliveryStatus.Pending;
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public int? LastStatusCode { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
}
