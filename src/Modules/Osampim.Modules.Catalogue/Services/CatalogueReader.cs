using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Catalogue.Domain;
using Osampim.Modules.Catalogue.Persistence;

namespace Osampim.Modules.Catalogue.Services;

public sealed class CatalogueReader : ICatalogueReader
{
    private readonly CatalogueDbContext _db;
    public CatalogueReader(CatalogueDbContext db) => _db = db;

    public async Task<IReadOnlyList<ProductSummary>> ListProductsAsync(Guid companyId, CancellationToken ct) =>
        await _db.Products.AsNoTracking().Where(p => p.CompanyId == companyId).OrderBy(p => p.Name)
            .Select(p => new ProductSummary(p.Id, p.Sku, p.Name, p.CategoryId, p.Category.Name, p.IsActive, p.TrackStock)).ToListAsync(ct);

    public async Task<ProductPricing?> GetPricingAsync(Guid productId, Guid companyId, Guid outletId, PriceLevel level, DateTimeOffset at, CancellationToken ct)
    {
        var map = await GetPricingAsync(new[] { productId }, companyId, outletId, level, at, ct);
        return map.TryGetValue(productId, out var p) ? p : null;
    }

    public async Task<IReadOnlyDictionary<Guid, ProductPricing>> GetPricingAsync(IEnumerable<Guid> productIds, Guid companyId, Guid outletId, PriceLevel level, DateTimeOffset at, CancellationToken ct)
    {
        var ids = productIds.Distinct().ToList();
        var products = await _db.Products.AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.Prices)
            .Include(p => p.ModifierGroups).ThenInclude(g => g.Group).ThenInclude(g => g.Modifiers)
            .Where(p => p.CompanyId == companyId && ids.Contains(p.Id))
            .ToListAsync(ct);

        var result = new Dictionary<Guid, ProductPricing>();
        foreach (var p in products)
        {
            if (p.OutletIds.Count > 0 && !p.OutletIds.Contains(outletId)) continue;
            var price = PriceResolver.Resolve(p.Prices, outletId, level, at);
            if (price is null) continue;
            var modifiers = p.ModifierGroups.Where(g => g.Group.IsActive).OrderBy(g => g.SortOrder)
                .SelectMany(g => g.Group.Modifiers.Where(m => m.IsActive).Select(m => new ModifierOption(m.Id, g.GroupId, m.Name, m.PriceDelta)))
                .ToList();
            result[p.Id] = new ProductPricing(p.Id, p.Sku, p.ShortName ?? p.Name, p.CategoryId, p.Category.Name, p.Station ?? p.Category.Station,
                price.Value.amount, price.Value.levelUsed, p.TaxExempt, p.TrackStock, p.IsActive && !p.IsSoldOut, modifiers);
        }
        return result;
    }
}
