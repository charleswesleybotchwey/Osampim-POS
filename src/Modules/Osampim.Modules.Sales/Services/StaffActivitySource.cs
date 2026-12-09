using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Events;
using Osampim.Modules.Sales.Persistence;

namespace Osampim.Modules.Sales.Services;

/// <summary>Sprint 5.2 — per-person till activity for the fraud flags (bills, discounts, voids, refunds, comps, hand-recorded MoMo, till counts).</summary>
public sealed class StaffActivitySource : IStaffActivitySource
{
    private readonly SalesDbContext _db;
    public StaffActivitySource(SalesDbContext db) { _db = db; }

    public async Task<IReadOnlyList<StaffActivity>> ActivityAsync(Guid companyId, Guid branchId, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken ct)
    {
        var orders = _db.Orders.AsNoTracking().Where(o => o.CompanyId == companyId && o.BranchId == branchId && o.ClosedAt >= fromUtc && o.ClosedAt < toUtc);
        var bills = await orders.Where(o => o.Status == OrderStatus.Closed)
            .Select(o => new { o.Id, o.CashierId, o.WaiterId, o.Total, o.DiscountAmount }).ToListAsync(ct);
        var billIds = bills.Select(b => b.Id).ToList();
        var lines = await _db.OrderLines.AsNoTracking().Where(l => billIds.Contains(l.OrderId))
            .Select(l => new { l.OrderId, l.Qty, l.UnitPrice, l.ModifiersTotal, l.DiscountAmount, l.IsVoided, l.CompReason, l.CompBy }).ToListAsync(ct);
        var voidedBills = await orders.Where(o => o.Status == OrderStatus.Void).Select(o => new { User = o.VoidedBy ?? o.CashierId, o.Total }).ToListAsync(ct);
        var refunds = await _db.Refunds.AsNoTracking().Where(r => r.CompanyId == companyId && r.BranchId == branchId && r.RefundedAt >= fromUtc && r.RefundedAt < toUtc)
            .Select(r => new { r.RefundedBy, r.Amount }).ToListAsync(ct);
        var momo = await _db.Payments.AsNoTracking().Where(p => p.CompanyId == companyId && p.BranchId == branchId && p.ReceivedAt >= fromUtc && p.ReceivedAt < toUtc
                && p.Method == PaymentMethod.MobileMoney && p.GatewayChargeId == null && p.RefundId == null && p.ReversalOfId == null && p.Status == PaymentStatus.Confirmed && p.Amount > 0)
            .Select(p => new { p.ReceivedBy, p.Amount }).ToListAsync(ct);
        var sessions = await _db.CashSessions.AsNoTracking().Where(s => s.CompanyId == companyId && s.BranchId == branchId && s.Status == CashSessionStatus.Closed
                && s.ClosedAt >= fromUtc && s.ClosedAt < toUtc)
            .Select(s => new { s.CashierId, s.Variance }).ToListAsync(ct);

        var owner = bills.ToDictionary(b => b.Id, b => b.WaiterId ?? b.CashierId);
        var users = bills.Select(b => b.CashierId).Concat(bills.Select(b => b.WaiterId)).Concat(voidedBills.Select(v => v.User)).Concat(refunds.Select(r => r.RefundedBy))
            .Concat(momo.Select(m => m.ReceivedBy)).Concat(lines.Select(l => l.CompBy)).Concat(sessions.Select(s => (Guid?)s.CashierId))
            .Where(u => u is not null).Select(u => u!.Value).Distinct().ToList();
        static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
        return users.Select(u =>
        {
            var mine = bills.Where(b => b.CashierId == u).ToList();
            var lineDiscounts = lines.Where(l => mine.Any(b => b.Id == l.OrderId)).Sum(l => l.DiscountAmount);
            var voidLines = lines.Where(l => l.IsVoided && owner.GetValueOrDefault(l.OrderId) == u).Select(l => l.Qty * (l.UnitPrice + l.ModifiersTotal)).ToList();
            var voids = voidedBills.Where(v => v.User == u).Select(v => v.Total).Concat(voidLines).ToList();
            var comps = lines.Where(l => l.CompReason != null && !l.IsVoided && (l.CompBy ?? owner.GetValueOrDefault(l.OrderId)) == u).Select(l => l.Qty * (l.UnitPrice + l.ModifiersTotal)).ToList();
            var r = refunds.Where(x => x.RefundedBy == u).ToList();
            var m = momo.Where(x => x.ReceivedBy == u).ToList();
            var s = sessions.Where(x => x.CashierId == u).ToList();
            return new StaffActivity(u, mine.Count, R2(mine.Sum(b => b.Total)), R2(mine.Sum(b => b.DiscountAmount) + lineDiscounts), voids.Count, R2(voids.Sum()), r.Count, R2(r.Sum(x => x.Amount)),
                comps.Count, R2(comps.Sum()), m.Count, R2(m.Sum(x => x.Amount)), s.Count, R2(s.Sum(x => x.Variance)), s.Count == 0 ? 0 : R2(Math.Min(0, s.Min(x => x.Variance))));
        }).ToList();
    }
}
