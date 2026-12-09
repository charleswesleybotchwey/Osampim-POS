namespace Osampim.Shared.Abstractions;

/// <summary>Sprint 5.1 — tells the company's webhooks about something that happened (the Platform module queues and signs the deliveries).</summary>
public interface IWebhookPublisher
{
    Task PublishAsync(Guid companyId, string evt, object data, CancellationToken ct);
}

/// <summary>A member's standing, for the public API (door systems, websites).</summary>
public sealed record MemberStanding(Guid MemberId, string Number, string Code, string FullName, string Plan, string Status, DateOnly? PaidThrough, int? VisitsLeft, bool MayEnter);

/// <summary>Implemented by the Memberships module.</summary>
public interface IMemberLookup
{
    Task<MemberStanding?> FindAsync(Guid companyId, string codeOrNumber, CancellationToken ct);
}
