namespace Osampim.Infrastructure.Auditing;

/// <summary>Append-only record of every change to an auditable entity. Lives in schema "audit".</summary>
public sealed class AuditLog
{
    public long Id { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public Guid? UserId { get; set; }
    public string? Username { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? TerminalId { get; set; }
    public string Module { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Operation { get; set; } = string.Empty; // Insert | Update | Delete | SoftDelete
    public string? Before { get; set; } // JSON
    public string? After { get; set; }  // JSON
    public string? Reason { get; set; }
    public string? IpAddress { get; set; }
}
