using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Dtos;
using Osampim.Modules.Inventory.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Inventory.Services;

/// <summary>Procurement's way into the stock ledger: GRNs become receipts, supplier returns become PurchaseReturn issues.</summary>
public sealed class PurchaseStock : IPurchaseStock
{
    private readonly InventoryDbContext _db;
    private readonly InventoryService _inventory;
    private readonly ICurrentUser _user;

    public PurchaseStock(InventoryDbContext db, InventoryService inventory, ICurrentUser user) { _db = db; _inventory = inventory; _user = user; }

    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");

    private static PurchaseItemInfo Info(Item i) => new(i.Id, i.Sku, i.Name, i.BaseUnit, i.LastCost, i.Group, i.TrackBatches, i.TrackExpiry, i.IsActive);

    public async Task<IReadOnlyDictionary<Guid, PurchaseItemInfo>> ItemsAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return new Dictionary<Guid, PurchaseItemInfo>();
        var items = await _db.Items.AsNoTracking().Where(i => i.CompanyId == CompanyId && list.Contains(i.Id)).ToListAsync(ct);
        return items.ToDictionary(i => i.Id, Info);
    }

    public async Task<IReadOnlyList<PurchaseItemInfo>> SearchAsync(string? search, int take, CancellationToken ct)
    {
        var q = _db.Items.AsNoTracking().Where(i => i.CompanyId == CompanyId && i.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = $"%{search.Trim()}%";
            q = q.Where(i => EF.Functions.ILike(i.Name, s) || EF.Functions.ILike(i.Sku, s));
        }
        return (await q.OrderBy(i => i.Name).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct)).Select(Info).ToList();
    }

    public async Task<PurchaseLocationInfo?> LocationAsync(Guid id, CancellationToken ct) =>
        await _db.Locations.AsNoTracking().Where(l => l.Id == id && l.CompanyId == CompanyId && l.IsActive)
            .Select(l => new PurchaseLocationInfo(l.Id, l.BranchId, l.Code, l.Name, l.Kind.ToString(), l.IsDefault)).FirstOrDefaultAsync(ct);

    private static Result<PurchaseStockResult> Map(Result<StockDocumentDto> r) =>
        r.IsSuccess ? new PurchaseStockResult(r.Value.Id, r.Value.Number, r.Value.TotalValue) : r.Error;

    public async Task<Result<PurchaseStockResult>> ReceiveAsync(Guid documentId, Guid locationId, string supplier, string reference, IReadOnlyList<PurchaseStockLine> lines, CancellationToken ct) =>
        Map(await _inventory.ReceiveAsync(new ReceiptRequest(documentId, locationId, supplier, reference, null,
            lines.Select(l => new StockLineRequest(l.ItemId, l.Qty, null, l.UnitCost, l.Lot, l.Expiry)).ToList()), ct));

    public async Task<Result<PurchaseStockResult>> ReturnAsync(Guid documentId, Guid locationId, string reason, IReadOnlyList<PurchaseStockLine> lines, CancellationToken ct) =>
        Map(await _inventory.AdjustAsync(new AdjustmentRequest(documentId, locationId, MovementKind.PurchaseReturn, reason, null,
            lines.Select(l => new StockLineRequest(l.ItemId, l.Qty, null, null, l.Lot, l.Expiry)).ToList()), ct));

    /// <summary>Stock taken out for a department (e.g. maintenance spares). Value is the cost of the goods issued, as a positive amount.</summary>
    public async Task<Result<PurchaseStockResult>> IssueAsync(Guid documentId, Guid locationId, string reason, IReadOnlyList<PurchaseStockLine> lines, CancellationToken ct)
    {
        var r = Map(await _inventory.AdjustAsync(new AdjustmentRequest(documentId, locationId, MovementKind.Issue, reason, null,
            lines.Select(l => new StockLineRequest(l.ItemId, l.Qty, null, null, l.Lot, l.Expiry)).ToList()), ct));
        return r.IsSuccess ? r.Value with { Value = Math.Abs(r.Value.Value) } : r;
    }

    public async Task<IReadOnlyList<PurchaseLocationInfo>> LocationsAsync(Guid branchId, CancellationToken ct) =>
        await _db.Locations.AsNoTracking().Where(l => l.CompanyId == CompanyId && l.BranchId == branchId && l.IsActive).OrderByDescending(l => l.IsDefault).ThenBy(l => l.Name)
            .Select(l => new PurchaseLocationInfo(l.Id, l.BranchId, l.Code, l.Name, l.Kind.ToString(), l.IsDefault)).ToListAsync(ct);
}
