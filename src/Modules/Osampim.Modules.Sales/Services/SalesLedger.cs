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
            .Select(p => new LedgerPayment(p.GatewayChargeId is null ? p.Method.ToString() : "Gateway", p.Amount, p.Tip, p.Provider)).ToList();
        return new SaleLedgerData(o.Id, o.Number, o.CompanyId, o.BranchId, o.OutletId, "", o.ClosedAt.Value, o.Total, o.TaxTotal, o.ServiceChargeAmount,
            Taxes(o.TaxLinesJson), Revenue(o.Lines), payments);
    }

    public async Task<RefundLedgerData?> RefundAsync(Guid refundId, CancellationToken ct)
    {
        var r = await _db.Refunds.AsNoTracking().FirstOrDefaultAsync(x => x.Id == refundId, ct);
        if (r is null) return null;
        var o = await _db.Orders.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.Id == r.OrderId, ct);
        return new RefundLedgerData(r.Id, r.Number, o.Number, o.CompanyId, o.BranchId, o.OutletId, r.RefundedAt, r.Amount, r.GatewayChargeId is null ? r.Method.ToString() : "Gateway",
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

/// <summary>Bills and refunds with lines and taxes, for GRA E-VAT signing.</summary>
public sealed class SalesDocuments : ISalesDocuments
{
    private readonly SalesDbContext _db;
    public SalesDocuments(SalesDbContext db) { _db = db; }

    public async Task<FiscalDocument?> InvoiceAsync(Guid orderId, CancellationToken ct)
    {
        var o = await _db.Orders.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == orderId, ct);
        if (o is null || o.Status != OrderStatus.Closed || o.ClosedAt is null) return null;
        var lines = o.Lines.Where(l => !l.IsVoided && l.Qty > 0).OrderBy(l => l.SortOrder)
            .Select(l => new FiscalLine(l.Sku, l.Name, l.Qty, l.UnitPrice + l.ModifiersTotal, l.DiscountAmount, l.LineTotal, l.TaxExempt)).ToList();
        return new FiscalDocument("Invoice", o.Id, o.CompanyId, o.BranchId, o.Number, null, o.ClosedAt.Value, o.CustomerName, null, o.PricesIncludeTax,
            o.Total, o.DiscountAmount, lines, SalesLedger.Taxes(o.TaxLinesJson));
    }

    public async Task<FiscalDocument?> RefundAsync(Guid refundId, CancellationToken ct)
    {
        var r = await _db.Refunds.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == refundId, ct);
        if (r is null) return null;
        var o = await _db.Orders.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.Id == r.OrderId, ct);
        var share = o.Total == 0 ? 0m : r.Amount / o.Total;
        var byLine = o.Lines.ToDictionary(l => l.Id);
        var lines = r.Lines.Count > 0
            ? r.Lines.Select(l => byLine.TryGetValue(l.OrderLineId, out var ol)
                ? new FiscalLine(ol.Sku, l.Name, l.Qty, l.Qty == 0 ? 0 : Math.Round(l.Amount / l.Qty, 4), 0, l.Amount, ol.TaxExempt)
                : new FiscalLine("REFUND", l.Name, l.Qty, l.Qty == 0 ? 0 : Math.Round(l.Amount / l.Qty, 4), 0, l.Amount, false)).ToList()
            : new List<FiscalLine> { new("REFUND", $"Refund on {o.Number}", 1, r.Amount, 0, r.Amount, false) };
        var taxes = SalesLedger.Taxes(o.TaxLinesJson).Select(t => new LedgerTax(t.Code, t.Name, Math.Round(t.Amount * share, 2))).ToList();
        return new FiscalDocument("Refund", r.Id, o.CompanyId, o.BranchId, r.Number, o.Number, r.RefundedAt, o.CustomerName, null, o.PricesIncludeTax,
            r.Amount, 0, lines, taxes);
    }
}
