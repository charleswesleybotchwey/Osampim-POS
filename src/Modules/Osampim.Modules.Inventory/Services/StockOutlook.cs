using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Persistence;

namespace Osampim.Modules.Inventory.Services;

/// <summary>Sprint 5.2 — stock on hand, recent usage and orders in transit, for purchasing suggestions.</summary>
public sealed class StockOutlook : IStockOutlook
{
    private static readonly MovementKind[] Usage =
        { MovementKind.Sale, MovementKind.SaleReturn, MovementKind.Issue, MovementKind.Wastage, MovementKind.Damage, MovementKind.Expiry, MovementKind.Breakage };
    private readonly InventoryDbContext _db;
    private readonly IEnumerable<IOpenOrders> _orders;
    public StockOutlook(InventoryDbContext db, IEnumerable<IOpenOrders> orders) { _db = db; _orders = orders; }

    public async Task<IReadOnlyList<StockOutlookItem>> OutlookAsync(Guid companyId, Guid branchId, DateTimeOffset nowUtc, int windowDays, CancellationToken ct)
    {
        var since = nowUtc.AddDays(-windowDays);
        var items = await _db.Items.AsNoTracking().Include(i => i.Units).Include(i => i.ReorderLevels).Where(i => i.CompanyId == companyId && i.IsActive).ToListAsync(ct);
        var locations = await _db.Locations.AsNoTracking().Where(l => l.BranchId == branchId).Select(l => l.Id).ToListAsync(ct);
        var onHand = await _db.StockLevels.AsNoTracking().Where(s => s.BranchId == branchId).GroupBy(s => s.ItemId)
            .Select(g => new { g.Key, Qty = g.Sum(x => x.Qty) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
        var used = await _db.StockMovements.AsNoTracking().Where(m => m.BranchId == branchId && m.At >= since && m.At < nowUtc && Usage.Contains(m.Kind))
            .GroupBy(m => m.ItemId).Select(g => new { g.Key, Qty = -g.Sum(x => x.Qty) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
        var open = new List<OpenOrderLine>();
        foreach (var o in _orders) open.AddRange(await o.OpenLinesAsync(companyId, branchId, ct));
        var result = new List<StockOutlookItem>();
        foreach (var i in items)
        {
            var reorder = i.ReorderLevels.Where(r => locations.Contains(r.LocationId)).ToList();
            decimal Factor(string unit) => string.Equals(unit, i.BaseUnit, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(unit) ? 1m
                : i.Units.FirstOrDefault(u => string.Equals(u.Name, unit, StringComparison.OrdinalIgnoreCase))?.Factor ?? 1m;
            var onOrder = open.Where(l => l.ItemId == i.Id).Sum(l => l.QtyOutstanding * Factor(l.Unit));
            var qty = onHand.GetValueOrDefault(i.Id);
            var usedQty = Math.Max(0, used.GetValueOrDefault(i.Id));
            if (qty == 0 && usedQty == 0 && onOrder == 0 && reorder.Count == 0) continue;
            result.Add(new StockOutlookItem(i.Id, i.Sku, i.Name, i.Group, i.BaseUnit, qty, usedQty, windowDays, reorder.Sum(r => r.Reorder), reorder.Sum(r => r.Max), onOrder, i.LastCost));
        }
        return result;
    }
}
