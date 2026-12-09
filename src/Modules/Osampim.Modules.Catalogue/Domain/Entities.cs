using Osampim.Modules.Catalogue.Contracts;
using Osampim.Shared.Domain;

namespace Osampim.Modules.Catalogue.Domain;

public sealed class Category : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid? ParentId { get; set; }
    /// <summary>Default preparation station for products in this category (kitchen, bar, grill…). Null = no ticket.</summary>
    public string? Station { get; set; }
    public string? Color { get; set; }
    public string? ImageUrl { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public List<Product> Products { get; set; } = new();
}

public enum ProductKind { Retail = 1, Menu = 2, Service = 3 }

public sealed class Product : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>Short name for POS tiles and receipts (≤ 24 chars).</summary>
    public string? ShortName { get; set; }
    public ProductKind Kind { get; set; } = ProductKind.Menu;
    public Guid CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    public string? Description { get; set; }
    public string? ImageUrl { get; set; }
    public string? Station { get; set; }        // overrides category station
    public bool TrackStock { get; set; }
    public bool TaxExempt { get; set; }
    /// <summary>Sprint 5.3 — priced per kilogram; the till weighs it on the scale (or the weight is typed in).</summary>
    public bool SoldByWeight { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsSoldOut { get; set; }
    public int SortOrder { get; set; }
    public List<string> Barcodes { get; set; } = new();
    /// <summary>Empty = available in all outlets of the company.</summary>
    public List<Guid> OutletIds { get; set; } = new();
    public List<Price> Prices { get; set; } = new();
    public List<ProductModifierGroup> ModifierGroups { get; set; } = new();
}

public sealed class Price : Entity
{
    public Guid ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public PriceLevel Level { get; set; } = PriceLevel.Regular;
    /// <summary>Null = all outlets. Outlet-specific prices win over general ones.</summary>
    public Guid? OutletId { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Time window (happy hour). Null = all day.</summary>
    public TimeOnly? FromTime { get; set; }
    public TimeOnly? ToTime { get; set; }
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
}

public sealed class ModifierGroup : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int MinSelect { get; set; }
    public int MaxSelect { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public List<Modifier> Modifiers { get; set; } = new();
}

public sealed class Modifier : Entity
{
    public Guid GroupId { get; set; }
    public ModifierGroup Group { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public decimal PriceDelta { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

public sealed class ProductModifierGroup
{
    public Guid ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public Guid GroupId { get; set; }
    public ModifierGroup Group { get; set; } = null!;
    public int SortOrder { get; set; }
}
