using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Catalogue.Domain;
using Osampim.Modules.Catalogue.Persistence;

namespace Osampim.Modules.Catalogue.Services;

/// <summary>The public menu for QR ordering: active menu and retail products sold in the outlet, with the price a guest would pay now.</summary>
public sealed class MenuReader : IMenuReader
{
    private readonly CatalogueDbContext _db;
    public MenuReader(CatalogueDbContext db) => _db = db;

    public async Task<PublicMenu> MenuAsync(Guid companyId, Guid outletId, bool vendorOutlet, DateTimeOffset at, CancellationToken ct)
    {
        var products = await _db.Products.AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.Prices)
            .Include(p => p.ModifierGroups).ThenInclude(g => g.Group).ThenInclude(g => g.Modifiers)
            .Where(p => p.CompanyId == companyId && p.IsActive && p.Kind != ProductKind.Service && p.Category.IsActive)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .ToListAsync(ct);
        var items = new List<MenuItem>();
        foreach (var p in products)
        {
            // A vendor's outlet sells only the vendor's own products, never the hotel's all-outlet menu.
            if (p.OutletIds.Count > 0 ? !p.OutletIds.Contains(outletId) : vendorOutlet) continue;
            var price = PriceResolver.Resolve(p.Prices, outletId, PriceLevel.Regular, at);
            if (price is null) continue;
            var groups = p.ModifierGroups.Where(g => g.Group.IsActive).OrderBy(g => g.SortOrder)
                .Select(g => new MenuOptionGroup(g.GroupId, g.Group.Name, g.Group.MinSelect, g.Group.MaxSelect,
                    g.Group.Modifiers.Where(m => m.IsActive).OrderBy(m => m.SortOrder).ThenBy(m => m.Name).Select(m => new MenuOption(m.Id, m.Name, m.PriceDelta)).ToList()))
                .Where(g => g.Options.Count > 0)
                .ToList();
            items.Add(new MenuItem(p.Id, p.CategoryId, p.Name, p.Description, p.ImageUrl ?? p.Category.ImageUrl, price.Value.amount, p.IsSoldOut, groups));
        }
        var used = items.Select(i => i.CategoryId).ToHashSet();
        var categories = products.Select(p => p.Category).Where(c => used.Contains(c.Id)).DistinctBy(c => c.Id)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).Select(c => new MenuCategory(c.Id, c.Name, c.ImageUrl, c.SortOrder)).ToList();
        return new PublicMenu(categories, items);
    }
}
