namespace Osampim.Infrastructure.Sync;

/// <summary>The stored outcome of a state-changing request, keyed by the client's Idempotency-Key, so a replay gets the same answer.</summary>
public sealed class IdempotencyRecord
{
    public string Key { get; set; } = string.Empty;
    public Guid? UserId { get; set; }
    public string Method { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public int StatusCode { get; set; }
    public string? ContentType { get; set; }
    public string? Body { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
