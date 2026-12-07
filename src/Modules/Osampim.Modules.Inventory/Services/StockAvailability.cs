using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Inventory.Handlers;
using Osampim.Modules.Inventory.Persistence;

namespace Osampim.Modules.Inventory.Services;

/// <summary>Portions an outlet can still sell: stock at the outlet's location, less what open bills will consume, divided by the recipe.</summary>
public sealed class StockAvailability : IStockAvailability
{
    private readonly InventoryDbContext _db;
    public StockAvailability(InventoryDbContext db) => _db = db;

    public async Task<IReadOnlyDictionary<Guid, decimal>> PortionsAsync(Guid companyId, Guid branchId, Guid outletId, IReadOnlyList<Guid> productIds,
        IReadOnlyList<PendingSale> pending, CancellationToken ct)
    {
        var location = await _db.Locations.AsNoTracking().FirstOrDefaultAsync(l => l.CompanyId == companyId && l.OutletId == outletId && l.IsActive, ct)
            ?? await _db.Locations.AsNoTracking().FirstOrDefaultAsync(l => l.CompanyId == companyId && l.BranchId == branchId && l.IsDefault && l.IsActive, ct);
        if (location is null) return new Dictionary<Guid, decimal>();

        var allProducts = productIds.Concat(pending.Select(p => p.ProductId)).Distinct().ToList();
        var modifierIds = pending.SelectMany(p => p.ModifierIds).Distinct().ToList();
        var recipes = await _db.RecipeLines.AsNoTracking()
            .Where(r => r.CompanyId == companyId && ((r.ProductId != null && allProducts.Contains(r.ProductId.Value)) || (r.ModifierId != null && modifierIds.Contains(r.ModifierId.Value))))
            .ToListAsync(ct);
        var linked = (await _db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && i.ProductId != null && allProducts.Contains(i.ProductId.Value))
            .Select(i => new { i.Id, ProductId = i.ProductId!.Value }).ToListAsync(ct)).Select(l => (l.Id, l.ProductId)).ToList();

        // One unit of each product (stock-tracked when it has a linked item); then what the open bills need.
        var unit = SaleStockHandler.Requirements(productIds.Select(p => (p, 1m, true, (IReadOnlyList<Guid>)Array.Empty<Guid>())).ToList(), recipes, linked);
        var reserved = SaleStockHandler.Requirements(pending.Select(p => (p.ProductId, p.Qty, true, p.ModifierIds)).ToList(), recipes, linked);
        var itemIds = unit.Select(n => n.ItemId).Concat(reserved.Select(n => n.ItemId)).Distinct().ToList();
        var stock = await _db.StockLevels.AsNoTracking().Where(s => s.CompanyId == companyId && s.LocationId == location.Id && itemIds.Contains(s.ItemId))
            .ToDictionaryAsync(s => s.ItemId, s => s.Qty, ct);
        return Portions(stock, unit.Select(n => (n.ProductId, n.ItemId, n.ItemQty)).ToList(), reserved.Select(n => (n.ItemId, n.ItemQty)).ToList());
    }

    /// <summary>Whole portions per product: for each ingredient, (stock − reserved) ÷ need per portion; the scarcest ingredient decides. Never negative.</summary>
    public static IReadOnlyDictionary<Guid, decimal> Portions(IReadOnlyDictionary<Guid, decimal> stock, IReadOnlyList<(Guid ProductId, Guid ItemId, decimal PerUnit)> unitNeeds,
        IReadOnlyList<(Guid ItemId, decimal Qty)> reserved)
    {
        var free = stock.ToDictionary(k => k.Key, v => v.Value);
        foreach (var r in reserved) free[r.ItemId] = free.GetValueOrDefault(r.ItemId) - r.Qty;
        return unitNeeds.Where(n => n.PerUnit > 0).GroupBy(n => n.ProductId).ToDictionary(g => g.Key,
            g => Math.Max(0m, g.GroupBy(n => n.ItemId).Min(i => Math.Floor(free.GetValueOrDefault(i.Key) / i.Sum(x => x.PerUnit)))));
    }
}
