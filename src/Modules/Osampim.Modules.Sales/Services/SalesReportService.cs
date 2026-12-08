using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Dtos;
using Osampim.Modules.Sales.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Reporting;

namespace Osampim.Modules.Sales.Services;

/// <summary>
/// Read-only sales reports. A bill belongs to the business day it was closed (paid) on; refunds and payments to the day
/// they happened; voids to the day they were voided. Users signed in on a terminal see their branch; others see the company.
/// </summary>
public sealed class SalesReportService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SalesDbContext _db;
    private readonly ICurrentUser _user;
    private readonly ICatalogueReader _catalogue;
    private readonly IBranchDirectory _branches;
    private readonly IUserDirectory _users;
    private readonly IWastageLedger _wastage;
    private readonly IOutletScope _scope;

    /// <summary>Vendor users report only on their own outlets: an outlet outside their scope (or none) becomes their first outlet.</summary>
    private async Task<Guid?> ScopeAsync(Guid? outletId, CancellationToken ct)
    {
        if (await _scope.RestrictedToAsync(ct) is not { } only) return outletId;
        if (outletId is { } o && only.Contains(o)) return o;
        return only.Count > 0 ? only.OrderBy(x => x).First() : Guid.Empty;
    }

    public SalesReportService(SalesDbContext db, ICurrentUser user, ICatalogueReader catalogue, IBranchDirectory branches, IUserDirectory users, IWastageLedger wastage, IOutletScope scope)
    {
        _scope = scope;
        _db = db; _user = user; _catalogue = catalogue; _branches = branches; _users = users; _wastage = wastage;
    }

    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");

    private sealed record BillRow(Guid Id, Guid OutletId, Guid? CashierId, OrderType Type, int Covers, DateTimeOffset ClosedAt, decimal Subtotal, decimal DiscountAmount,
        decimal ServiceChargeAmount, decimal TaxTotal, bool PricesIncludeTax, decimal Total, string TaxLinesJson, bool Offline);
    private sealed record LineRow(Guid OrderId, Guid ProductId, string Sku, string Name, Guid CategoryId, decimal Qty, decimal LineTotal, decimal DiscountAmount, bool TaxExempt);
    private sealed record TaxJson(string Code, string Name, decimal Rate, decimal Amount);

    private IQueryable<Order> Orders(Guid? outletId)
    {
        var q = _db.Orders.AsNoTracking().Where(o => o.CompanyId == CompanyId);
        if (_user.BranchId is { } b) q = q.Where(o => o.BranchId == b);
        if (outletId is { } outlet) q = q.Where(o => o.OutletId == outlet);
        return q;
    }

    private async Task<(List<BillRow> Bills, List<LineRow> Lines)> LoadBillsAsync(ReportPeriod p, Guid? outletId, CancellationToken ct)
    {
        var closed = Orders(outletId).Where(o => o.Status == OrderStatus.Closed && o.ClosedAt >= p.StartUtc && o.ClosedAt < p.EndUtc);
        var bills = await closed.Select(o => new BillRow(o.Id, o.OutletId, o.CashierId, o.Type, o.Covers, o.ClosedAt!.Value, o.Subtotal, o.DiscountAmount,
            o.ServiceChargeAmount, o.TaxTotal, o.PricesIncludeTax, o.Total, o.TaxLinesJson, o.CapturedOfflineAt != null)).ToListAsync(ct);
        var lines = await closed.SelectMany(o => o.Lines.Where(l => !l.IsVoided))
            .Select(l => new LineRow(l.OrderId, l.ProductId, l.Sku, l.Name, l.CategoryId, l.Qty, l.LineTotal, l.DiscountAmount, l.TaxExempt)).ToListAsync(ct);
        return (bills, lines);
    }

    /// <summary>Per-line figures with the bill's discount and tax shared out (see <see cref="ReportMath"/>).</summary>
    private static IEnumerable<(LineRow Line, ReportMath.LineAmounts Amounts)> Allocate(List<BillRow> bills, List<LineRow> lines)
    {
        var byOrder = lines.GroupBy(l => l.OrderId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var b in bills)
        {
            if (!byOrder.TryGetValue(b.Id, out var ls)) continue;
            var amounts = ReportMath.Allocate(new ReportMath.OrderFigures(b.Subtotal, b.DiscountAmount, b.TaxTotal, b.PricesIncludeTax),
                ls.Select(l => new ReportMath.LineFigures(l.LineTotal, l.DiscountAmount, l.TaxExempt)).ToList());
            for (var i = 0; i < ls.Count; i++) yield return (ls[i], amounts[i]);
        }
    }

    private static decimal Net(BillRow b) => ReportMath.OrderNet(new ReportMath.OrderFigures(b.Subtotal, b.DiscountAmount, b.TaxTotal, b.PricesIncludeTax));

    public async Task<SalesSummaryDto> SummaryAsync(ReportPeriod p, Guid? outletId, CancellationToken ct)
    {
        outletId = await ScopeAsync(outletId, ct);
        var (bills, lines) = await LoadBillsAsync(p, outletId, ct);
        var allocated = Allocate(bills, lines).ToList();

        var lineDiscounts = lines.Sum(l => l.DiscountAmount);
        var gross = lines.Sum(l => l.LineTotal + l.DiscountAmount);
        var discounts = lineDiscounts + bills.Sum(b => b.DiscountAmount);
        var net = bills.Sum(Net);
        var total = bills.Sum(b => b.Total);

        var taxLines = bills.SelectMany(b => JsonSerializer.Deserialize<List<TaxJson>>(b.TaxLinesJson, Json) ?? new())
            .GroupBy(t => t.Code).Select(g => new TaxTotalRow(g.Key, g.First().Name, R2(g.Sum(t => t.Amount)))).OrderBy(t => t.Code).ToList();

        // Payments and refunds by when they happened.
        var payQ = _db.Payments.AsNoTracking().Where(x => x.CompanyId == CompanyId && x.ReceivedAt >= p.StartUtc && x.ReceivedAt < p.EndUtc
            && (x.Status == PaymentStatus.Confirmed || x.Status == PaymentStatus.Reversed || x.Status == PaymentStatus.Refunded));
        if (_user.BranchId is { } br) payQ = payQ.Where(x => x.BranchId == br);
        if (outletId is { } o1) payQ = payQ.Where(x => x.Order.OutletId == o1);
        var pays = await payQ.Select(x => new { x.Method, x.Amount, x.RefundId, x.ReversalOfId }).ToListAsync(ct);
        var methods = pays.GroupBy(x => x.Method).Select(g =>
        {
            var received = g.Where(x => x.RefundId == null && x.ReversalOfId == null).ToList();
            var returned = g.Where(x => x.RefundId != null || x.ReversalOfId != null).Sum(x => x.Amount);
            return new PaymentMethodRow(g.Key, received.Count, R2(received.Sum(x => x.Amount)), R2(returned), R2(received.Sum(x => x.Amount) + returned));
        }).OrderBy(r => r.Method).ToList();

        var refundQ = _db.Refunds.AsNoTracking().Where(r => r.CompanyId == CompanyId && r.RefundedAt >= p.StartUtc && r.RefundedAt < p.EndUtc);
        if (_user.BranchId is { } br2) refundQ = refundQ.Where(r => r.BranchId == br2);
        if (outletId is { } o2) refundQ = refundQ.Where(r => r.Order.OutletId == o2);
        var refunds = await refundQ.Select(r => r.Amount).ToListAsync(ct);

        var voids = await Orders(outletId).Where(o => o.Status == OrderStatus.Void && o.ClosedAt >= p.StartUtc && o.ClosedAt < p.EndUtc).Select(o => o.Total).ToListAsync(ct);

        var days = new List<SalesDayRow>();
        var byDay = bills.GroupBy(b => p.DayOf(b.ClosedAt)).ToDictionary(g => g.Key, g => g.ToList());
        for (var d = p.From; d <= p.To; d = d.AddDays(1))
        {
            var list = byDay.GetValueOrDefault(d) ?? new();
            days.Add(new SalesDayRow(d, list.Count, R2(list.Sum(Net)), R2(list.Sum(b => b.Total))));
        }
        var hours = Enumerable.Range(0, 24).Select(h =>
        {
            var list = bills.Where(b => p.HourOf(b.ClosedAt) == h).ToList();
            return new SalesHourRow(h, list.Count, R2(list.Sum(b => b.Total)));
        }).ToList();

        var outletNames = (await _branches.ListOutletsAsync(_user.BranchId, ct)).ToDictionary(o => o.OutletId, o => o.Name);
        var outlets = bills.GroupBy(b => b.OutletId).Select(g => new SalesGroupRow(g.Key.ToString(), outletNames.GetValueOrDefault(g.Key, "Unknown outlet"), g.Count(), R2(g.Sum(Net)), R2(g.Sum(b => b.Total))))
            .OrderByDescending(r => r.Total).ToList();
        var types = bills.GroupBy(b => b.Type).Select(g => new SalesGroupRow(g.Key.ToString(), TypeLabel(g.Key), g.Count(), R2(g.Sum(Net)), R2(g.Sum(b => b.Total))))
            .OrderByDescending(r => r.Total).ToList();

        var categoryNames = (await _catalogue.ListProductsAsync(CompanyId, ct)).GroupBy(x => x.CategoryId).ToDictionary(g => g.Key, g => g.First().CategoryName);
        var categories = allocated.GroupBy(x => x.Line.CategoryId).Select(g => new SalesGroupRow(g.Key.ToString(), categoryNames.GetValueOrDefault(g.Key, "Other"),
                g.Select(x => x.Line.OrderId).Distinct().Count(), R2(g.Sum(x => x.Amounts.Net)), R2(g.Sum(x => x.Amounts.Net + x.Amounts.Tax))))
            .OrderByDescending(r => r.NetSales).ToList();

        var comp = pays.Where(x => x.Method == PaymentMethod.Complimentary && x.RefundId == null && x.ReversalOfId == null).Sum(x => x.Amount)
                   + pays.Where(x => x.Method == PaymentMethod.Complimentary && x.ReversalOfId != null).Sum(x => x.Amount);

        return new SalesSummaryDto(p.From, p.To, outletId, bills.Count, bills.Sum(b => b.Covers), R2(gross), R2(discounts), R2(net), R2(bills.Sum(b => b.ServiceChargeAmount)),
            R2(bills.Sum(b => b.TaxTotal)), R2(total), bills.Count == 0 ? 0m : R2(total / bills.Count), bills.Count(b => b.Offline),
            refunds.Count, R2(refunds.Sum()), voids.Count, R2(voids.Sum()), R2(comp),
            taxLines, methods, days, hours, outlets, types, categories);
    }

    public async Task<ProductSalesDto> ProductsAsync(ReportPeriod p, Guid? outletId, CancellationToken ct)
    {
        outletId = await ScopeAsync(outletId, ct);
        var (bills, lines) = await LoadBillsAsync(p, outletId, ct);
        var sold = Allocate(bills, lines).GroupBy(x => x.Line.ProductId).ToDictionary(g => g.Key, g => g.ToList());

        var refundQ = _db.Refunds.AsNoTracking().Where(r => r.CompanyId == CompanyId && r.RefundedAt >= p.StartUtc && r.RefundedAt < p.EndUtc);
        if (_user.BranchId is { } br) refundQ = refundQ.Where(r => r.BranchId == br);
        if (outletId is { } o) refundQ = refundQ.Where(r => r.Order.OutletId == o);
        var refunded = (await refundQ.SelectMany(r => r.Lines).Select(l => new { l.ProductId, l.Qty, l.Amount }).ToListAsync(ct))
            .GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => (Qty: g.Sum(x => x.Qty), Amount: g.Sum(x => x.Amount)));

        var catalogue = (await _catalogue.ListProductsAsync(CompanyId, ct)).ToDictionary(x => x.ProductId);
        var ids = catalogue.Keys.Where(id => catalogue[id].IsActive).Union(sold.Keys).Union(refunded.Keys).ToList();
        var rows = ids.Select(id =>
        {
            catalogue.TryGetValue(id, out var info);
            var s = sold.GetValueOrDefault(id) ?? new();
            var r = refunded.GetValueOrDefault(id);
            var last = s.LastOrDefault().Line;
            return new ProductSalesRow(id, info?.Sku ?? last?.Sku ?? "", info?.Name ?? last?.Name ?? "Deleted product", info?.CategoryId ?? last?.CategoryId ?? Guid.Empty,
                info?.CategoryName ?? "Other", info?.IsActive ?? false,
                s.Sum(x => x.Line.Qty), s.Select(x => x.Line.OrderId).Distinct().Count(), R2(s.Sum(x => x.Amounts.Gross)), R2(s.Sum(x => x.Amounts.Discount)),
                R2(s.Sum(x => x.Amounts.Net)), R2(s.Sum(x => x.Amounts.Tax)), r.Qty, R2(r.Amount));
        }).OrderByDescending(x => x.NetSales).ThenBy(x => x.Name).ToList();
        return new ProductSalesDto(p.From, p.To, outletId, rows);
    }

    public async Task<CashierReportDto> CashiersAsync(ReportPeriod p, Guid? outletId, CancellationToken ct)
    {
        outletId = await ScopeAsync(outletId, ct);
        var (bills, lines) = await LoadBillsAsync(p, outletId, ct);
        var lineDiscounts = lines.GroupBy(l => l.OrderId).ToDictionary(g => g.Key, g => g.Sum(l => l.DiscountAmount));

        var voids = await Orders(outletId).Where(o => o.Status == OrderStatus.Void && o.ClosedAt >= p.StartUtc && o.ClosedAt < p.EndUtc)
            .Select(o => new { o.VoidedBy, o.Total }).ToListAsync(ct);
        var refundQ = _db.Refunds.AsNoTracking().Where(r => r.CompanyId == CompanyId && r.RefundedAt >= p.StartUtc && r.RefundedAt < p.EndUtc);
        if (_user.BranchId is { } br) refundQ = refundQ.Where(r => r.BranchId == br);
        if (outletId is { } o1) refundQ = refundQ.Where(r => r.Order.OutletId == o1);
        var refunds = await refundQ.Select(r => new { r.RefundedBy, r.Amount }).ToListAsync(ct);
        var compQ = _db.Payments.AsNoTracking().Where(x => x.CompanyId == CompanyId && x.Method == PaymentMethod.Complimentary && x.ReceivedAt >= p.StartUtc && x.ReceivedAt < p.EndUtc
            && x.RefundId == null && x.ReversalOfId == null && x.Status == PaymentStatus.Confirmed);
        if (_user.BranchId is { } br2) compQ = compQ.Where(x => x.BranchId == br2);
        if (outletId is { } o2) compQ = compQ.Where(x => x.Order.OutletId == o2);
        var comps = await compQ.Select(x => new { x.ReceivedBy, x.Amount }).ToListAsync(ct);
        var sessionQ = _db.CashSessions.AsNoTracking().Where(s => s.CompanyId == CompanyId && s.Status == CashSessionStatus.Closed && s.ClosedAt >= p.StartUtc && s.ClosedAt < p.EndUtc);
        if (_user.BranchId is { } br3) sessionQ = sessionQ.Where(s => s.BranchId == br3);
        if (outletId is { } o3) sessionQ = sessionQ.Where(s => s.OutletId == o3);
        var sessions = await sessionQ.Select(s => new { s.CashierId, s.CashierName, s.Variance }).ToListAsync(ct);

        var ids = bills.Select(b => b.CashierId).Concat(voids.Select(v => v.VoidedBy)).Concat(refunds.Select(r => r.RefundedBy)).Concat(comps.Select(c => c.ReceivedBy))
            .Concat(sessions.Select(s => (Guid?)s.CashierId)).Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();
        var names = await _users.GetNamesAsync(ids, ct);

        var rows = ids.Select(id =>
        {
            var b = bills.Where(x => x.CashierId == id).ToList();
            var total = b.Sum(x => x.Total);
            var v = voids.Where(x => x.VoidedBy == id).ToList();
            var r = refunds.Where(x => x.RefundedBy == id).ToList();
            var s = sessions.Where(x => x.CashierId == id).ToList();
            var name = names.GetValueOrDefault(id) ?? s.FirstOrDefault()?.CashierName ?? "Unknown user";
            return new CashierRow(id, name, b.Count, R2(b.Sum(Net)), R2(total), b.Count == 0 ? 0m : R2(total / b.Count),
                R2(b.Sum(x => x.DiscountAmount + lineDiscounts.GetValueOrDefault(x.Id))), v.Count, R2(v.Sum(x => x.Total)), r.Count, R2(r.Sum(x => x.Amount)),
                R2(comps.Where(x => x.ReceivedBy == id).Sum(x => x.Amount)), s.Count, R2(s.Sum(x => x.Variance)));
        }).OrderByDescending(x => x.Total).ToList();
        return new CashierReportDto(p.From, p.To, outletId, rows);
    }

    private static string TypeLabel(OrderType t) => t switch
    {
        OrderType.Retail => "Counter", OrderType.DineIn => "Dine-in", OrderType.Takeaway => "Takeaway", OrderType.Delivery => "Delivery", OrderType.RoomService => "Room service", _ => t.ToString()
    };

    private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Waiters and bartenders: bills closed (credited to the bill's waiter, else its cashier), items, net sales, comps given
    /// (value before the comp), lines voided, tips, and stock written off by them.
    /// </summary>
    public async Task<IReadOnlyList<StaffPerformanceDto>> StaffAsync(ReportPeriod p, Guid? outletId, CancellationToken ct)
    {
        outletId = await ScopeAsync(outletId, ct);
        var bills = await Orders(outletId).Where(o => o.Status == OrderStatus.Closed && o.ClosedAt >= p.StartUtc && o.ClosedAt < p.EndUtc)
            .Select(o => new { o.Id, User = o.WaiterId ?? o.CashierId, o.Total, o.TipTotal }).ToListAsync(ct);
        var ids = bills.Select(b => b.Id).ToList();
        var lines = await _db.OrderLines.AsNoTracking().Where(l => ids.Contains(l.OrderId))
            .Select(l => new { l.OrderId, l.Qty, l.IsVoided, l.UnitPrice, l.ModifiersTotal, l.CompReason, l.CompBy }).ToListAsync(ct);
        var byOrder = bills.ToDictionary(b => b.Id, b => b.User);
        var voidedOpen = await Orders(outletId).Where(o => o.Status == OrderStatus.Void && o.ClosedAt >= p.StartUtc && o.ClosedAt < p.EndUtc)
            .SelectMany(o => o.Lines.Select(l => new { User = o.WaiterId ?? o.VoidedBy, l.Qty, l.UnitPrice, l.ModifiersTotal })).ToListAsync(ct);
        var wastage = await _wastage.ByUserAsync(CompanyId, p.StartUtc, p.EndUtc, outletId, ct);

        var users = bills.Select(b => b.User).Concat(lines.Where(l => l.CompBy != null).Select(l => l.CompBy)).Concat(voidedOpen.Select(v => v.User)).Concat(wastage.Select(w => w.UserId)).Distinct().ToList();
        var names = await _users.GetNamesAsync(users.Where(u => u != null).Select(u => u!.Value), ct);
        return users.Select(u =>
        {
            var mine = bills.Where(b => b.User == u).ToList();
            var myLines = lines.Where(l => byOrder.GetValueOrDefault(l.OrderId) == u).ToList();
            var comps = lines.Where(l => l.CompReason != null && !l.IsVoided && (l.CompBy ?? byOrder.GetValueOrDefault(l.OrderId)) == u).ToList();
            var voided = myLines.Where(l => l.IsVoided).Select(l => l.Qty * (l.UnitPrice + l.ModifiersTotal))
                .Concat(voidedOpen.Where(v => v.User == u).Select(v => v.Qty * (v.UnitPrice + v.ModifiersTotal))).ToList();
            var w = wastage.FirstOrDefault(x => x.UserId == u);
            var net = Math.Round(mine.Sum(b => b.Total), 2);
            return new StaffPerformanceDto(u, u is { } id ? names.GetValueOrDefault(id) ?? "Unknown" : "Not recorded", mine.Count, myLines.Where(l => !l.IsVoided).Sum(l => l.Qty), net,
                mine.Count == 0 ? 0 : Math.Round(net / mine.Count, 2), comps.Count, Math.Round(comps.Sum(l => l.Qty * (l.UnitPrice + l.ModifiersTotal)), 2), voided.Count,
                Math.Round(voided.Sum(), 2), Math.Round(mine.Sum(b => b.TipTotal), 2), w?.Entries ?? 0, w?.Value ?? 0m);
        }).Where(x => x.Bills > 0 || x.Comps > 0 || x.VoidedLines > 0 || x.WastageEntries > 0).OrderByDescending(x => x.NetSales).ToList();
    }
}
