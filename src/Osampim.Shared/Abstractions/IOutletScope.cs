namespace Osampim.Shared.Abstractions;

public sealed record VendorRef(Guid Id, string Name);

/// <summary>
/// Which outlets the signed-in user may work in. Vendor (concessionaire) users are confined to their vendor's outlets; everyone else is unrestricted.
/// Implemented by the Vendors module.
/// </summary>
public interface IOutletScope
{
    /// <summary>Null when the user is not restricted; otherwise the outlets they may see and use.</summary>
    Task<IReadOnlySet<Guid>?> RestrictedToAsync(CancellationToken ct);
    /// <summary>The vendor operating an outlet, or null for the hotel's own outlets (works without a signed-in user).</summary>
    Task<VendorRef?> VendorForOutletAsync(Guid outletId, CancellationToken ct);
}
