namespace Osampim.Shared.Abstractions;

/// <summary>Display names for user ids (reports, receipts). Implemented by the Identity module.</summary>
public interface IUserDirectory
{
    Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IEnumerable<Guid> userIds, CancellationToken ct);
    /// <summary>Active users holding a permission (directly or through "*"), optionally limited to a home branch (users without one are included).</summary>
    Task<IReadOnlyList<UserRef>> WithPermissionAsync(string permission, Guid? branchId, CancellationToken ct);
}

public sealed record UserRef(Guid Id, string Name);
