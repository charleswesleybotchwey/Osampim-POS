namespace Osampim.Modules.Catalogue.Contracts;

public enum PriceLevel { Regular = 1, Vip = 2, Wholesale = 3, Promo = 4 }

public sealed record ModifierOption(Guid ModifierId, Guid GroupId, string Name, decimal PriceDelta);

/// <summary>What Sales needs to price a line: the server never trusts prices sent by a terminal.</summary>
public sealed record ProductPricing(
    Guid ProductId, string Sku, string Name, Guid CategoryId, string CategoryName, string? Station,
    decimal UnitPrice, PriceLevel LevelUsed, bool TaxExempt, bool TrackStock, bool IsActive,
    IReadOnlyList<ModifierOption> Modifiers);

/// <summary>A product as listed in reports (name, category, state), without prices.</summary>
public sealed record ProductSummary(Guid ProductId, string Sku, string Name, Guid CategoryId, string CategoryName, bool IsActive, bool TrackStock);

public interface ICatalogueReader
{
    /// <summary>Every product of the tenant (active and inactive), for reports that must show items that did not sell.</summary>
    Task<IReadOnlyList<ProductSummary>> ListProductsAsync(Guid companyId, CancellationToken ct);

    /// <summary>Resolves the product and its price for an outlet/level at a point in time. Null if the product does not exist or is not sold in the outlet.</summary>
    Task<ProductPricing?> GetPricingAsync(Guid productId, Guid companyId, Guid outletId, PriceLevel level, DateTimeOffset at, CancellationToken ct);
    Task<IReadOnlyDictionary<Guid, ProductPricing>> GetPricingAsync(IEnumerable<Guid> productIds, Guid companyId, Guid outletId, PriceLevel level, DateTimeOffset at, CancellationToken ct);
}

// ---------- Sprint 4.2: the menu guests see when they scan a table's QR code ----------

public sealed record MenuOption(Guid Id, string Name, decimal PriceDelta);
public sealed record MenuOptionGroup(Guid Id, string Name, int MinSelect, int MaxSelect, IReadOnlyList<MenuOption> Options);
public sealed record MenuItem(Guid Id, Guid CategoryId, string Name, string? Description, string? ImageUrl, decimal Price, bool SoldOut, IReadOnlyList<MenuOptionGroup> Groups);
public sealed record MenuCategory(Guid Id, string Name, string? ImageUrl, int SortOrder);
public sealed record PublicMenu(IReadOnlyList<MenuCategory> Categories, IReadOnlyList<MenuItem> Items);

/// <summary>An outlet's menu at regular prices as of a moment (happy-hour prices apply when the order is rung up). Services are not listed.</summary>
public interface IMenuReader
{
    Task<PublicMenu> MenuAsync(Guid companyId, Guid outletId, bool vendorOutlet, DateTimeOffset at, CancellationToken ct);
}
