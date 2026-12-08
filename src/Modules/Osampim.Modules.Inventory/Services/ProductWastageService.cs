using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Dtos;
using Osampim.Modules.Inventory.Handlers;
using Osampim.Modules.Inventory.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Inventory.Services;

/// <summary>A sellable product to write off: a dropped cocktail, a broken bottle, a burnt plate. Its recipe (or linked stock item)
/// is taken out of the outlet's stock as a loss document, with the reason and who recorded it.</summary>
public sealed record ProductWastageRequest(Guid Id, Guid OutletId, Guid ProductId, string ProductName, decimal Qty, MovementKind Kind, string Reason);

public sealed class ProductWastageService : IWastageLedger
{
    private static readonly MovementKind[] Loss = { MovementKind.Wastage, MovementKind.Damage, MovementKind.Expiry, MovementKind.Breakage };
    private readonly InventoryDbContext _db;
    private readonly InventoryService _inventory;
    private readonly ICurrentUser _user;

    public ProductWastageService(InventoryDbContext db, InventoryService inventory, ICurrentUser user) { _db = db; _inventory = inventory; _user = user; }

    public async Task<Result<StockDocumentDto>> RecordAsync(ProductWastageRequest r, CancellationToken ct)
    {
        var companyId = _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
        if (r.Qty <= 0) return Error.Validation("Enter how many were lost.");
        if (!Loss.Contains(r.Kind)) return Error.Validation("Choose wastage, breakage, damage or expiry.");
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("A reason is required.");
        if (await _db.Documents.AnyAsync(d => d.Id == r.Id, ct)) return await _inventory.DocumentAsync(r.Id, ct);
        var location = await _db.Locations.AsNoTracking().FirstOrDefaultAsync(l => l.CompanyId == companyId && l.OutletId == r.OutletId && l.IsActive, ct);
        if (location is null) return Error.Validation("This outlet has no stock location. Link one under Inventory → Locations.");
        var recipes = await _db.RecipeLines.AsNoTracking().Where(x => x.CompanyId == companyId && x.ProductId == r.ProductId).ToListAsync(ct);
        var linked = (await _db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && i.ProductId == r.ProductId).Select(i => new { i.Id, ProductId = i.ProductId!.Value }).ToListAsync(ct))
            .Select(l => (l.Id, l.ProductId)).ToList();
        var needs = SaleStockHandler.Requirements(new List<(Guid, decimal, bool, IReadOnlyList<Guid>)> { (r.ProductId, r.Qty, true, Array.Empty<Guid>()) }, recipes, linked);
        if (needs.Count == 0) return Error.Validation($"{r.ProductName} has no recipe or stock item, so there is nothing to take out of stock.");
        var lines = needs.GroupBy(n => n.ItemId).Select(g => new StockLineRequest(g.Key, Math.Round(g.Sum(n => n.ItemQty), 4), null, null, null, null)).ToList();
        return await _inventory.AdjustAsync(new AdjustmentRequest(r.Id, location.Id, r.Kind, r.Reason.Trim(), $"{r.Qty:0.##} × {r.ProductName}", lines), ct);
    }

    public async Task<IReadOnlyList<WastageByUser>> ByUserAsync(Guid companyId, DateTimeOffset from, DateTimeOffset to, Guid? outletId, CancellationToken ct)
    {
        var q = _db.Documents.AsNoTracking().Where(d => d.CompanyId == companyId && d.Type == DocumentType.Adjustment && Loss.Contains(d.Kind) && d.PostedAt >= from && d.PostedAt < to);
        if (outletId is not null)
        {
            var locations = await _db.Locations.AsNoTracking().Where(l => l.OutletId == outletId).Select(l => l.Id).ToListAsync(ct);
            q = q.Where(d => locations.Contains(d.LocationId));
        }
        var rows = await q.Select(d => new { d.PostedBy, d.TotalValue }).ToListAsync(ct);
        return rows.GroupBy(x => x.PostedBy).Select(g => new WastageByUser(g.Key, g.Count(), Math.Round(Math.Abs(g.Sum(x => x.TotalValue)), 2))).ToList();
    }
}
