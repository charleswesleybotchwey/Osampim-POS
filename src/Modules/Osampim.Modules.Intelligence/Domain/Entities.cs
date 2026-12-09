using Osampim.Shared.Domain;

namespace Osampim.Modules.Intelligence.Domain;

public enum SuggestionStatus { Open = 1, Applied = 2, Dismissed = 3, Expired = 4 }
public enum FlagStatus { Open = 1, Cleared = 2, Confirmed = 3 }
public enum ScanStatus { Read = 1, Failed = 2, Billed = 3, Discarded = 4 }

/// <summary>Sprint 5.2 — the optional AI service and the assistant's settings (one row per company). The key is stored encrypted and never shown again.</summary>
public sealed class IntelSettings : Entity
{
    public IntelSettings() { }
    public IntelSettings(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    /// <summary>None, Anthropic or OpenAI.</summary>
    public string Provider { get; set; } = "None";
    public string? ApiKeyCipher { get; set; }
    public string? ApiKeyHint { get; set; }
    public string? Model { get; set; }
    /// <summary>For an OpenAI-compatible service at another address (optional).</summary>
    public string? BaseUrl { get; set; }
    /// <summary>Whether staff names may be sent to the AI service (otherwise "Staff member 1", …).</summary>
    public bool ShareNames { get; set; }
    public bool BriefEnabled { get; set; } = true;
    public List<string> BriefEmails { get; set; } = new();
    /// <summary>Local hour after which yesterday's brief is written.</summary>
    public int BriefHour { get; set; } = 6;
    /// <summary>Largest price change a suggestion may propose, in %.</summary>
    public int MaxChangePercent { get; set; } = 20;
    public DateTimeOffset? UpdatedAt { get; set; }
    public string? UpdatedByName { get; set; }
}

/// <summary>A branch's summary of one business day.</summary>
public sealed class DailyBrief
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>Built-in or AI.</summary>
    public string Source { get; set; } = "Built-in";
    public string Text { get; set; } = string.Empty;
    public string FactsJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
}

/// <summary>A question to the assistant and its answer (kept so managers can see what was asked and answered).</summary>
public sealed class AssistantTurn
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Question { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
    public string Source { get; set; } = "Built-in";
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A suggested rate for one room type on one night; it changes nothing until a manager applies it.</summary>
public sealed class PriceSuggestion : Entity
{
    public PriceSuggestion() { }
    public PriceSuggestion(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid RatePlanId { get; set; }
    public Guid RoomTypeId { get; set; }
    public string RoomTypeName { get; set; } = string.Empty;
    public DateOnly Night { get; set; }
    public decimal CurrentRate { get; set; }
    public decimal SuggestedRate { get; set; }
    /// <summary>Forecast occupancy of the room type that night, in %.</summary>
    public decimal Occupancy { get; set; }
    public int OnBooks { get; set; }
    public int Rooms { get; set; }
    public string Reason { get; set; } = string.Empty;
    public SuggestionStatus Status { get; set; } = SuggestionStatus.Open;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecidedByName { get; set; }
}

/// <summary>Something unusual in one person's till activity on one day, for a manager to look at. A flag is not an accusation.</summary>
public sealed class FraudFlag : Entity
{
    public FraudFlag() { }
    public FraudFlag(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public DateOnly Date { get; set; }
    public Guid UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    /// <summary>Info, Warning or High.</summary>
    public string Severity { get; set; } = "Warning";
    public decimal Value { get; set; }
    public decimal PeerValue { get; set; }
    public string Detail { get; set; } = string.Empty;
    public FlagStatus Status { get; set; } = FlagStatus.Open;
    public string? ReviewNote { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewedByName { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A supplier invoice photographed or uploaded, what was read from it, and the bill made from it after review.</summary>
public sealed class ScannedDocument : Entity
{
    public ScannedDocument() { }
    public ScannedDocument(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public byte[]? File { get; set; }
    public ScanStatus Status { get; set; } = ScanStatus.Read;
    /// <summary>AI, Text (read from the PDF's own text) or None.</summary>
    public string Method { get; set; } = "None";
    public string? ExtractionJson { get; set; }
    public string? Error { get; set; }
    public Guid? BillId { get; set; }
    public string? BillNumber { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
}
