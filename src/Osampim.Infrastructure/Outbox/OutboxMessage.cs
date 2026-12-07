namespace Osampim.Infrastructure.Outbox;

/// <summary>
/// Domain events are written here in the same transaction as the business change, then dispatched by
/// <see cref="OutboxProcessor"/>. The same table feeds branch → cloud sync later (Phase 6).
/// </summary>
public sealed class OutboxMessage
{
    public long Id { get; set; }
    public Guid EventId { get; set; }
    public string Type { get; set; } = string.Empty;      // assembly-qualified-ish short type name
    public string Payload { get; set; } = string.Empty;   // JSON
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public Guid? BranchId { get; set; }
}
