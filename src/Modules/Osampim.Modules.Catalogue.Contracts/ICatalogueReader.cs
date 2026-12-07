namespace Osampim.Modules.Catalogue.Contracts;

public enum PriceLevel { Regular = 1, Vip = 2, Wholesale = 3, Promo = 4 }

public sealed record ModifierOption(Guid ModifierId, Guid GroupId, string Name, decimal PriceDelta);

/// <summary>What Sales needs to price a line: the server never trusts prices sent by a terminal.</summary>
public sealed record ProductPricing(
    Guid ProductId, string Sku, string Name, Guid CategoryId, string CategoryName, string? Station,
    decimal UnitPrice, PriceLevel LevelUsed, bool TaxExempt, bool TrackStock, bool IsActive,
    IReadOnlyList<ModifierOption> Modifiers);

public interface ICatalogueReader
{
    /// <summary>Resolves the product and its price for an outlet/level at a point in time. Null if the product does not exist or is not sold in the outlet.</summary>
    Task<ProductPricing?> GetPricingAsync(Guid productId, Guid companyId, Guid outletId, PriceLevel level, DateTimeOffset at, CancellationToken ct);
    Task<IReadOnlyDictionary<Guid, ProductPricing>> GetPricingAsync(IEnumerable<Guid> productIds, Guid companyId, Guid outletId, PriceLevel level, DateTimeOffset at, CancellationToken ct);
}
