using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Sales.Services;

/// <summary>Sprint 4.5 — the day's takings for the owners' cloud dashboard: bills, sales by outlet and payment method, refunds, voids, till variances.</summary>
public sealed class SalesSiteMetrics : ISiteMetricsSource
{
    private readonly SalesDbContext _db;
    private readonly IBranchDirectory _branches;
    public SalesSiteMetrics(SalesDbContext db, IBranchDirectory branches) { _db = db; _branches = branches; }

    public static string MethodLabel(PaymentMethod m) => m switch
    {
        PaymentMethod.MobileMoney => "Mobile money", PaymentMethod.BankTransfer => "Bank transfer", PaymentMethod.RoomCharge => "Room charge",
        PaymentMethod.CustomerCredit => "Customer account", PaymentMethod.Points => "Loyalty points", _ => m.ToString()
    };

    public async Task CollectAsync(SiteMetricsRequest r, SiteMetricsResult into, CancellationToken ct)
    {
        var bills = await _db.Orders.AsNoTracking()
            .Where(o => o.CompanyId == r.CompanyId && o.BranchId == r.BranchId && o.Status == OrderStatus.Closed && o.ClosedAt >= r.FromUtc && o.ClosedAt < r.ToUtc)
            .Select(o => new { o.OutletId, o.Total, o.TaxTotal, o.DiscountAmount, o.Covers }).ToListAsync(ct);
        into.Set("sales.bills", bills.Count).Set("sales.covers", bills.Sum(b => b.Covers)).Set("sales.total", bills.Sum(b => b.Total))
            .Set("sales.tax", bills.Sum(b => b.TaxTotal)).Set("sales.discounts", bills.Sum(b => b.DiscountAmount));
        var outlets = (await _branches.ListOutletsAsync(r.BranchId, ct)).ToDictionary(o => o.OutletId, o => o.Name);
        foreach (var g in bills.GroupBy(b => b.OutletId).OrderByDescending(g => g.Sum(b => b.Total)))
            into.Add("sales.outlet", outlets.GetValueOrDefault(g.Key) ?? "Other outlet", g.Sum(b => b.Total));

        var pays = await _db.Payments.AsNoTracking()
            .Where(p => p.CompanyId == r.CompanyId && p.BranchId == r.BranchId && (p.Status == PaymentStatus.Confirmed || p.Status == PaymentStatus.Reversed || p.Status == PaymentStatus.Refunded) && p.ReceivedAt >= r.FromUtc && p.ReceivedAt < r.ToUtc)
            .Select(p => new { p.Method, p.Amount }).ToListAsync(ct);
        foreach (var g in pays.GroupBy(p => p.Method).OrderByDescending(g => g.Sum(p => p.Amount)))
            into.Add("sales.method", MethodLabel(g.Key), g.Sum(p => p.Amount));

        var refunds = await _db.Refunds.AsNoTracking()
            .Where(x => x.CompanyId == r.CompanyId && x.BranchId == r.BranchId && x.RefundedAt >= r.FromUtc && x.RefundedAt < r.ToUtc).Select(x => x.Amount).ToListAsync(ct);
        into.Set("sales.refunds", refunds.Sum()).Set("sales.refund_count", refunds.Count);

        var voids = await _db.Orders.AsNoTracking()
            .Where(o => o.CompanyId == r.CompanyId && o.BranchId == r.BranchId && o.Status == OrderStatus.Void && o.OpenedAt >= r.FromUtc && o.OpenedAt < r.ToUtc)
            .Select(o => o.Total).ToListAsync(ct);
        into.Set("sales.voids", voids.Count).Set("sales.void_total", voids.Sum());

        var tills = await _db.CashSessions.AsNoTracking()
            .Where(s => s.CompanyId == r.CompanyId && s.BranchId == r.BranchId && s.Status == CashSessionStatus.Closed && s.ClosedAt >= r.FromUtc && s.ClosedAt < r.ToUtc)
            .Select(s => s.Variance).ToListAsync(ct);
        into.Set("cash.variance", tills.Sum()).Set("cash.short_sessions", tills.Count(v => v < 0)).Set("cash.sessions", tills.Count);

        if (r.IsToday)
            into.Set("now.open_bills", await _db.Orders.AsNoTracking().CountAsync(o => o.CompanyId == r.CompanyId && o.BranchId == r.BranchId
                && (o.Status == OrderStatus.Open || o.Status == OrderStatus.Held), ct));
    }
}
