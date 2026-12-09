using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Dtos;
using Osampim.Modules.Inventory.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Reporting;

namespace Osampim.Modules.Inventory.Services;

/// <summary>Read-only stock reports built from the movement ledger (the single source of truth for quantities and values).</summary>
public sealed class StockReportService
{
    private readonly InventoryDbContext _db;
    private readonly ICurrentUser _user;

    public StockReportService(InventoryDbContext db, ICurrentUser user) { _db = db; _user = user; }

    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");

    private IQueryable<StockMovement> Movements(Guid? locationId)
    {
        var q = _db.StockMovements.AsNoTracking().Where(m => m.CompanyId == CompanyId);
        if (_user.BranchId is { } b) q = q.Where(m => m.BranchId == b);
        if (locationId is { } l) q = q.Where(m => m.LocationId == l);
        return q;
    }

    public static string Bucket(MovementKind k) => k switch
    {
        MovementKind.Opening or MovementKind.Receipt => "received",
        MovementKind.TransferIn or MovementKind.BranchIn => "transferIn",
        MovementKind.TransferOut or MovementKind.BranchOut => "transferOut",
        MovementKind.Sale => "sold",
        MovementKind.SaleReturn => "returned",
        MovementKind.Wastage or MovementKind.Damage or MovementKind.Expiry or MovementKind.Breakage => "wasted",
        _ => "adjusted" // Adjustment, Issue, CountVariance
    };

    public async Task<StockMovementSummaryDto> MovementSummaryAsync(ReportPeriod p, Guid? locationId, CancellationToken ct)
    {
        var opening = await Movements(locationId).Where(m => m.At < p.StartUtc).GroupBy(m => m.ItemId)
            .Select(g => new { ItemId = g.Key, Qty = g.Sum(m => m.Qty), Value = g.Sum(m => m.Value) }).ToListAsync(ct);
        var period = await Movements(locationId).Where(m => m.At >= p.StartUtc && m.At < p.EndUtc).GroupBy(m => new { m.ItemId, m.Kind })
            .Select(g => new { g.Key.ItemId, g.Key.Kind, Qty = g.Sum(m => m.Qty), Value = g.Sum(m => m.Value) }).ToListAsync(ct);

        var ids = opening.Select(o => o.ItemId).Union(period.Select(x => x.ItemId)).ToList();
        var items = await _db.Items.IgnoreQueryFilters().AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var rows = new List<StockMovementSummaryRow>();
        foreach (var id in ids)
        {
            var o = opening.FirstOrDefault(x => x.ItemId == id);
            var open = new QtyValue(R4(o?.Qty ?? 0), R2(o?.Value ?? 0));
            var mine = period.Where(x => x.ItemId == id).ToList();
            QtyValue B(string bucket) { var l = mine.Where(x => Bucket(x.Kind) == bucket).ToList(); return new QtyValue(R4(l.Sum(x => x.Qty)), R2(l.Sum(x => x.Value))); }
            var close = new QtyValue(R4(open.Qty + mine.Sum(x => x.Qty)), R2(open.Value + mine.Sum(x => x.Value)));
            if (open.Qty == 0 && open.Value == 0 && mine.Count == 0) continue;
            items.TryGetValue(id, out var item);
            rows.Add(new StockMovementSummaryRow(id, item?.Sku ?? "", item?.Name ?? "Unknown item", item?.Group, item?.BaseUnit ?? "",
                open, B("received"), B("transferIn"), B("transferOut"), B("sold"), B("returned"), B("adjusted"), B("wasted"), close));
        }
        return new StockMovementSummaryDto(p.From, p.To, locationId, rows.OrderBy(r => r.Group).ThenBy(r => r.Name).ToList());
    }

    public async Task<CostOfSalesDto> CostOfSalesAsync(ReportPeriod p, Guid? outletId, CancellationToken ct)
    {
        var q = _db.SaleCosts.AsNoTracking().Where(c => c.CompanyId == CompanyId && c.At >= p.StartUtc && c.At < p.EndUtc);
        if (_user.BranchId is { } b) q = q.Where(c => c.BranchId == b);
        if (outletId is { } o) q = q.Where(c => c.OutletId == o);
        var products = await q.GroupBy(c => c.ProductId).Select(g => new ProductCostRow(g.Key, g.Sum(c => c.Qty), g.Sum(c => c.Cost))).ToListAsync(ct);

        var mq = Movements(null).Where(m => m.At >= p.StartUtc && m.At < p.EndUtc && (m.Kind == MovementKind.Sale || m.Kind == MovementKind.SaleReturn));
        if (outletId is { } o2)
        {
            var locations = await _db.Locations.AsNoTracking().Where(l => l.OutletId == o2).Select(l => l.Id).ToListAsync(ct);
            mq = mq.Where(m => locations.Contains(m.LocationId));
        }
        var issued = -(await mq.SumAsync(m => (decimal?)m.Value, ct) ?? 0m);
        return new CostOfSalesDto(p.From, p.To, outletId, R2(products.Sum(x => x.Cost)), R2(issued),
            products.Select(x => x with { Qty = R4(x.Qty), Cost = R2(x.Cost) }).OrderByDescending(x => x.Cost).ToList());
    }

    private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    private static decimal R4(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);
}
