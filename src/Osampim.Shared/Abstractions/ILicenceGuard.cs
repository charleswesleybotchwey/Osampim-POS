namespace Osampim.Shared.Abstractions;

/// <summary>Sprint 5.1 — what this installation's Osampim licence allows (implemented by the Platform module).</summary>
public interface ILicenceGuard
{
    /// <summary>Null when one more may be added, else why not. <paramref name="limit"/>: branches, users or terminals; <paramref name="current"/>: how many are active now.</summary>
    Task<string?> CanAddAsync(string limit, int current, CancellationToken ct);
    Task<bool> HasAsync(string feature, CancellationToken ct);
}

/// <summary>Counts one licensed quantity (branches, users, terminals) for Settings → Licence.</summary>
public interface ILicenceCounter
{
    string Limit { get; }
    Task<int> CountAsync(CancellationToken ct);
}
