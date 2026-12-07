namespace Osampim.Shared.Abstractions;

/// <summary>Display names for user ids (reports, receipts). Implemented by the Identity module.</summary>
public interface IUserDirectory
{
    Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IEnumerable<Guid> userIds, CancellationToken ct);
}
