using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Catalogue.Domain;

namespace Osampim.Modules.Catalogue.Dtos;

public sealed record CategoryDto(Guid Id, string Name, Guid? ParentId, string? Station, string? Color, string? ImageUrl, int SortOrder, bool IsActive, int ProductCount);
public sealed record SaveCategoryRequest(string Name, Guid? ParentId, string? Station, string? Color, string? ImageUrl, int SortOrder = 0, bool IsActive = true);

public sealed record PriceDto(Guid Id, PriceLevel Level, Guid? OutletId, decimal Amount, TimeOnly? FromTime, TimeOnly? ToTime, DateOnly? ValidFrom, DateOnly? ValidTo);
public sealed record SavePriceRequest(Guid? Id, PriceLevel Level, Guid? OutletId, decimal Amount, TimeOnly? FromTime = null, TimeOnly? ToTime = null, DateOnly? ValidFrom = null, DateOnly? ValidTo = null);

public sealed record ProductDto(Guid Id, string Sku, string Name, string? ShortName, ProductKind Kind, Guid CategoryId, string CategoryName, string? Description,
    string? ImageUrl, string? Station, bool TrackStock, bool TaxExempt, bool IsActive, bool IsSoldOut, int SortOrder,
    IReadOnlyList<string> Barcodes, IReadOnlyList<Guid> OutletIds, IReadOnlyList<PriceDto> Prices, IReadOnlyList<Guid> ModifierGroupIds, bool SoldByWeight = false);

public sealed record SaveProductRequest(string Sku, string Name, string? ShortName, ProductKind Kind, Guid CategoryId, string? Description, string? ImageUrl,
    string? Station, bool TrackStock, bool TaxExempt, bool IsActive, bool IsSoldOut, int SortOrder,
    List<string>? Barcodes, List<Guid>? OutletIds, List<SavePriceRequest>? Prices, List<Guid>? ModifierGroupIds, bool SoldByWeight = false);

public sealed record ModifierDto(Guid Id, string Name, decimal PriceDelta, bool IsActive, int SortOrder);
public sealed record ModifierGroupDto(Guid Id, string Name, int MinSelect, int MaxSelect, bool IsActive, IReadOnlyList<ModifierDto> Modifiers);
public sealed record SaveModifierRequest(Guid? Id, string Name, decimal PriceDelta, bool IsActive = true, int SortOrder = 0);
public sealed record SaveModifierGroupRequest(string Name, int MinSelect, int MaxSelect, bool IsActive, List<SaveModifierRequest> Modifiers);

/// <summary>Everything a terminal needs to sell offline. Cached in IndexedDB and refreshed when `Version` changes.</summary>
public sealed record CatalogueSnapshotDto(string Version, IReadOnlyList<CategoryDto> Categories, IReadOnlyList<ProductDto> Products, IReadOnlyList<ModifierGroupDto> ModifierGroups);
