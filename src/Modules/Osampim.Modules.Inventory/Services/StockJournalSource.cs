using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Inventory.Persistence;

namespace Osampim.Modules.Inventory.Services;

/// <summary>Stock value moved per movement kind, for the inventory journal.</summary>
public sealed class StockJournalSource : IStockLedger
{
    private readonly InventoryDbContext _db;
    public StockJournalSource(InventoryDbContext db) => _db = db;

    public async Task<IReadOnlyList<StockValueByKind>> ValuesAsync(Guid companyId, Guid branchId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var rows = await _db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.BranchId == branchId && m.At >= from && m.At < to)
            .GroupBy(m => m.Kind).Select(g => new { Kind = g.Key, Value = g.Sum(m => m.Value) }).ToListAsync(ct);
        return rows.Where(r => r.Value != 0).Select(r => new StockValueByKind(r.Kind.ToString(), Math.Round(r.Value, 2))).ToList();
    }

    public async Task<DateTimeOffset?> FirstMovementAsync(Guid companyId, Guid branchId, CancellationToken ct) =>
        await _db.StockMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.BranchId == branchId).OrderBy(m => m.At).Select(m => (DateTimeOffset?)m.At).FirstOrDefaultAsync(ct);
}
