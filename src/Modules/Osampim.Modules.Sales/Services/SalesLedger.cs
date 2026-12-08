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
    private readonly Osampim.Shared.Abstractions.IClock _clock;
    public SalesLedger(SalesDbContext db, Osampim.Shared.Abstractions.IClock clock) { _db = db; _clock = clock; }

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

    public async Task<IReadOnlyList<OutletSalesDay>> OutletSalesAsync(IReadOnlyCollection<Guid> outletIds, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var ids = outletIds.ToList();
        if (ids.Count == 0) return Array.Empty<OutletSalesDay>();
        var tz = _clock.TimeZone;
        DateTimeOffset Utc(DateOnly d) { var local = d.ToDateTime(TimeOnly.MinValue); return new DateTimeOffset(local, tz.GetUtcOffset(local)).ToUniversalTime(); }
        var start = Utc(from); var end = Utc(to.AddDays(1));
        var bills = await _db.Orders.AsNoTracking().Where(o => ids.Contains(o.OutletId) && o.Status == OrderStatus.Closed && o.ClosedAt >= start && o.ClosedAt < end)
            .Select(o => new { o.OutletId, At = o.ClosedAt!.Value, o.Total, o.TaxTotal, o.ServiceChargeAmount }).ToListAsync(ct);
        var refunds = await _db.Refunds.AsNoTracking().Where(r => ids.Contains(r.Order.OutletId) && r.RefundedAt >= start && r.RefundedAt < end)
            .Select(r => new { r.Order.OutletId, At = r.RefundedAt, r.Amount, r.Order.Total, r.Order.TaxTotal }).ToListAsync(ct);
        DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, tz).DateTime);
        var keys = bills.Select(b => (b.OutletId, Day(b.At))).Concat(refunds.Select(r => (r.OutletId, Day(r.At)))).Distinct();
        return keys.Select(k =>
        {
            var bs = bills.Where(b => b.OutletId == k.OutletId && Day(b.At) == k.Item2).ToList();
            var rs = refunds.Where(r => r.OutletId == k.OutletId && Day(r.At) == k.Item2).ToList();
            return new OutletSalesDay(k.OutletId, k.Item2, bs.Count, bs.Sum(b => b.Total), bs.Sum(b => b.TaxTotal), bs.Sum(b => b.ServiceChargeAmount),
                rs.Sum(r => r.Amount), rs.Sum(r => r.Total == 0 ? 0 : Math.Round(r.Amount * r.TaxTotal / r.Total, 2)));
        }).OrderBy(x => x.Date).ToList();
    }
}
