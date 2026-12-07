using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Persistence;
using Osampim.Modules.Inventory.Services;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Domain;

namespace Osampim.Modules.Inventory.Handlers;

/// <summary>
/// Deducts stock when a bill closes and returns it when a refund asks for restocking. Runs from the outbox
/// (at-least-once), so it checks the ledger for the reference first and does nothing on a replay.
/// Sales are never blocked by stock: the bill is already paid, so negative stock is allowed here and shows up in alerts.
/// </summary>
public sealed class SaleStockHandler : IDomainEventHandler<OrderClosed>, IDomainEventHandler<OrderRefunded>
{
    private readonly InventoryDbContext _db;
    private readonly StockLedger _ledger;
    private readonly ILogger<SaleStockHandler> _log;

    public SaleStockHandler(InventoryDbContext db, StockLedger ledger, ILogger<SaleStockHandler> log) { _db = db; _ledger = ledger; _log = log; }

    public async Task HandleAsync(OrderClosed e, CancellationToken ct)
    {
        if (await _db.StockMovements.AnyAsync(m => m.RefType == "sale" && m.RefId == e.OrderId, ct)) return;
        var location = await LocationForOutletAsync(e.CompanyId, e.BranchId, e.OutletId, ct);
        if (location is null) { _log.LogWarning("No stock location for outlet {Outlet}; sale {Order} not deducted", e.OutletId, e.Number); return; }

        var needs = await RequirementsAsync(e.CompanyId, e.Lines.Select(l => (l.ProductId, l.Qty, l.TrackStock, (IReadOnlyList<Guid>)l.ModifierIds)).ToList(), ct);
        if (needs.Count == 0) return;
        var itemIds = needs.Keys.ToList();
        var items = await _db.Items.Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var r = new PostRef(e.CompanyId, e.BranchId, "sale", e.OrderId, e.Number, "Sale");
        foreach (var (itemId, qty) in needs)
            if (items.TryGetValue(itemId, out var item) && qty > 0)
                await _ledger.IssueAsync(r, item, location.Id, CostingEngine.R4(qty), MovementKind.Sale, allowNegative: true, ct);
        await _db.SaveChangesAsync(ct);
    }

    public async Task HandleAsync(OrderRefunded e, CancellationToken ct)
    {
        if (!e.RestockItems || e.Lines.Count == 0) return;
        if (await _db.StockMovements.AnyAsync(m => m.RefType == "refund" && m.RefId == e.RefundId, ct)) return;
        var location = await LocationForOutletAsync(e.CompanyId, e.BranchId, e.OutletId, ct);
        if (location is null) return;

        var needs = await RequirementsAsync(e.CompanyId, e.Lines.Select(l => (l.ProductId, l.Qty, true, (IReadOnlyList<Guid>)Array.Empty<Guid>())).ToList(), ct);
        if (needs.Count == 0) return;
        var itemIds = needs.Keys.ToList();
        var items = await _db.Items.Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var r = new PostRef(e.CompanyId, e.BranchId, "refund", e.RefundId, e.RefundNumber, $"Refund of {e.OrderNumber}");
        foreach (var (itemId, qty) in needs)
        {
            if (!items.TryGetValue(itemId, out var item) || qty <= 0) continue;
            var level = await _ledger.LevelAsync(e.CompanyId, e.BranchId, itemId, location.Id, ct);
            var cost = level.AvgCost > 0 ? level.AvgCost : item.LastCost;
            await _ledger.ReceiveAsync(r, item, location.Id, CostingEngine.R4(qty), cost, null, null, MovementKind.SaleReturn, ct);
        }
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Recipe lines win; otherwise a stock-tracked product consumes 1 base unit of its linked item per unit sold. Modifier recipes add on top.</summary>
    private async Task<Dictionary<Guid, decimal>> RequirementsAsync(Guid companyId, IReadOnlyList<(Guid ProductId, decimal Qty, bool TrackStock, IReadOnlyList<Guid> ModifierIds)> lines, CancellationToken ct)
    {
        var productIds = lines.Select(l => l.ProductId).Distinct().ToList();
        var modifierIds = lines.SelectMany(l => l.ModifierIds).Distinct().ToList();
        var recipes = await _db.RecipeLines.AsNoTracking()
            .Where(r => r.CompanyId == companyId && ((r.ProductId != null && productIds.Contains(r.ProductId.Value)) || (r.ModifierId != null && modifierIds.Contains(r.ModifierId.Value))))
            .ToListAsync(ct);
        var linked = await _db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && i.ProductId != null && productIds.Contains(i.ProductId.Value))
            .Select(i => new { i.Id, ProductId = i.ProductId!.Value }).ToListAsync(ct);

        var needs = new Dictionary<Guid, decimal>();
        void Add(Guid item, decimal q) => needs[item] = needs.GetValueOrDefault(item) + q;
        foreach (var line in lines)
        {
            var productRecipe = recipes.Where(r => r.ProductId == line.ProductId).ToList();
            if (productRecipe.Count > 0)
                foreach (var r in productRecipe) Add(r.ItemId, line.Qty * r.Qty / (r.YieldPct / 100m));
            else if (line.TrackStock && linked.FirstOrDefault(i => i.ProductId == line.ProductId) is { } item)
                Add(item.Id, line.Qty);
            foreach (var mid in line.ModifierIds)
                foreach (var r in recipes.Where(r => r.ModifierId == mid)) Add(r.ItemId, line.Qty * r.Qty / (r.YieldPct / 100m));
        }
        return needs;
    }

    private async Task<Location?> LocationForOutletAsync(Guid companyId, Guid branchId, Guid outletId, CancellationToken ct) =>
        await _db.Locations.AsNoTracking().FirstOrDefaultAsync(l => l.CompanyId == companyId && l.OutletId == outletId && l.IsActive, ct)
        ?? await _db.Locations.AsNoTracking().FirstOrDefaultAsync(l => l.CompanyId == companyId && l.BranchId == branchId && l.IsDefault && l.IsActive, ct);
}
