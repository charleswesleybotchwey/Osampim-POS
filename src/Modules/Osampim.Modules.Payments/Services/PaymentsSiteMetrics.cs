using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Payments.Domain;
using Osampim.Modules.Payments.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Payments.Services;

/// <summary>Sprint 4.5 — gateway money for the owners' dashboard: collected that day, and right now money paid but not yet recorded anywhere.</summary>
public sealed class PaymentsSiteMetrics : ISiteMetricsSource
{
    private readonly PaymentsDbContext _db;
    public PaymentsSiteMetrics(PaymentsDbContext db) { _db = db; }

    public async Task CollectAsync(SiteMetricsRequest r, SiteMetricsResult into, CancellationToken ct)
    {
        var paid = await _db.Charges.AsNoTracking().Where(c => c.CompanyId == r.CompanyId && c.BranchId == r.BranchId && c.PaidAt >= r.FromUtc && c.PaidAt < r.ToUtc
            && (c.Status == ChargeStatus.Succeeded || c.Status == ChargeStatus.Refunded || c.Status == ChargeStatus.PartRefunded)).Select(c => new { c.Amount, c.Fee }).ToListAsync(ct);
        into.Set("payments.gateway", paid.Sum(c => c.Amount)).Set("payments.gateway_fees", paid.Sum(c => c.Fee)).Set("payments.gateway_count", paid.Count);
        if (r.IsToday)
            into.Set("now.gateway_unapplied", await _db.Charges.AsNoTracking().CountAsync(c => c.CompanyId == r.CompanyId && c.BranchId == r.BranchId
                && c.Status == ChargeStatus.Succeeded && c.ClaimedBy == null, ct));
    }
}
