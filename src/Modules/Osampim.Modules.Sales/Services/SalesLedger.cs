using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Events;
using Osampim.Modules.Sales.Persistence;

namespace Osampim.Modules.Sales.Services;

/// <summary>Closed bills and refunds in the shape the sales journal needs (taxes by code, revenue by category, payments by method).</summary>
public sealed class SalesLedger : ISalesLedger
{
    private readonly SalesDbContext _db;
    public SalesLedger(SalesDbContext db) => _db = db;

    private sealed record TaxJson(string Code, string Name, decimal Rate, decimal Amount);

    internal static IReadOnlyList<LedgerTax> Taxes(string json)
    {
        try { return (JsonSerializer.Deserialize<List<TaxJson>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new()).Select(t => new LedgerTax(t.Code, t.Name, t.Amount)).ToList(); }
        catch (JsonException) { return Array.Empty<LedgerTax>(); }
    }

    private static IReadOnlyList<LedgerRevenue> Revenue(IEnumerable<OrderLine> lines) =>
        lines.Where(l => !l.IsVoided).GroupBy(l => (Guid?)l.CategoryId).Select(g => new LedgerRevenue(g.Key, g.Sum(l => l.LineTotal))).ToList();

    public async Task<SaleLedgerData?> OrderAsync(Guid orderId, CancellationToken ct)
    {
        var o = await _db.Orders.AsNoTracking().Include(x => x.Lines).Include(x => x.Payments).FirstOrDefaultAsync(x => x.Id == orderId, ct);
        if (o is null || o.Status != OrderStatus.Closed || o.ClosedAt is null) return null;
        var reversed = o.Payments.Where(p => p.ReversalOfId != null).Select(p => p.ReversalOfId!.Value).ToHashSet();
        var payments = o.Payments.Where(p => p.Status == PaymentStatus.Confirmed && p.ReversalOfId == null && p.RefundId == null && !reversed.Contains(p.Id))
            .Select(p => new LedgerPayment(p.Method.ToString(), p.Amount, p.Tip, p.Provider)).ToList();
        return new SaleLedgerData(o.Id, o.Number, o.CompanyId, o.BranchId, o.OutletId, "", o.ClosedAt.Value, o.Total, o.TaxTotal, o.ServiceChargeAmount,
            Taxes(o.TaxLinesJson), Revenue(o.Lines), payments);
    }

    public async Task<RefundLedgerData?> RefundAsync(Guid refundId, CancellationToken ct)
    {
        var r = await _db.Refunds.AsNoTracking().FirstOrDefaultAsync(x => x.Id == refundId, ct);
        if (r is null) return null;
        var o = await _db.Orders.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.Id == r.OrderId, ct);
        return new RefundLedgerData(r.Id, r.Number, o.Number, o.CompanyId, o.BranchId, o.OutletId, r.RefundedAt, r.Amount, r.Method.ToString(),
            o.Total, o.TaxTotal, o.ServiceChargeAmount, Taxes(o.TaxLinesJson), Revenue(o.Lines));
    }
}
