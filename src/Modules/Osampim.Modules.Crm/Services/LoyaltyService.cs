using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Crm.Domain;
using Osampim.Modules.Crm.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Crm.Services;

/// <summary>Programme set-up (tiers) and the loyalty overview.</summary>
public sealed class LoyaltyService
{
    private readonly CrmDbContext _db;
    private readonly CrmContext _ctx;
    private readonly LoyaltyEngine _loyalty;
    private readonly ProfileService _profiles;
    public LoyaltyService(CrmDbContext db, CrmContext ctx, LoyaltyEngine loyalty, ProfileService profiles) { _db = db; _ctx = ctx; _loyalty = loyalty; _profiles = profiles; }
    private Guid CompanyId => _ctx.CompanyId;

    public async Task<IReadOnlyList<TierDto>> TiersAsync(CancellationToken ct)
    {
        var members = await _db.Profiles.AsNoTracking().Where(p => p.CompanyId == CompanyId && p.TierId != null).GroupBy(p => p.TierId!.Value).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return (await _db.Tiers.AsNoTracking().Where(t => t.CompanyId == CompanyId).OrderBy(t => t.Rank).ThenBy(t => t.MinSpend).ToListAsync(ct))
            .Select(t => new TierDto(t.Id, t.Name, t.Rank, t.MinSpend, t.EarnMultiplier, t.IsVip, t.Benefits, t.Color, t.IsActive, members.GetValueOrDefault(t.Id))).ToList();
    }

    public async Task<Result<TierDto>> SaveTierAsync(Guid? id, SaveTierRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the tier.");
        if (r.MinSpend < 0 || r.EarnMultiplier <= 0 || r.EarnMultiplier > 10) return Error.Validation("The minimum spend cannot be negative and the multiplier is between 0 and 10.");
        var name = r.Name.Trim();
        if (await _db.Tiers.AnyAsync(t => t.CompanyId == CompanyId && t.Name == name && t.Id != id, ct)) return Error.Conflict($"There is already a {name} tier.");
        if (await _db.Tiers.AnyAsync(t => t.CompanyId == CompanyId && t.IsActive && r.IsActive && t.Id != id && t.Rank == r.Rank, ct)) return Error.Conflict("Another active tier has that rank.");
        var t = id is null ? new Tier { CompanyId = CompanyId } : await _db.Tiers.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (t is null) return Error.NotFound("Tier");
        if (id is null) _db.Tiers.Add(t);
        t.Name = LoyaltyEngine.Cut(name, 32); t.Rank = r.Rank; t.MinSpend = CrmMath.R2(r.MinSpend); t.EarnMultiplier = Math.Round(r.EarnMultiplier, 2); t.IsVip = r.IsVip;
        t.Benefits = string.IsNullOrWhiteSpace(r.Benefits) ? null : LoyaltyEngine.Cut(r.Benefits.Trim(), 512); t.Color = string.IsNullOrWhiteSpace(r.Color) ? null : LoyaltyEngine.Cut(r.Color.Trim(), 16);
        t.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        return (await TiersAsync(ct)).First(x => x.Id == t.Id);
    }

    public async Task<LoyaltyDashboardDto> DashboardAsync(CancellationToken ct)
    {
        var cfg = await _loyalty.SettingsAsync(ct);
        var now = _ctx.Now; var since = now.AddDays(-30); var today = _ctx.Today;
        var members = await _db.Profiles.AsNoTracking().Where(p => p.CompanyId == CompanyId && p.MembershipNumber != null).ToListAsync(ct);
        var outstanding = members.Sum(p => p.PointsBalance);
        var recent = await _db.Points.AsNoTracking().Where(x => x.CompanyId == CompanyId && x.At >= since).ToListAsync(ct);
        var soon = today.AddDays(60);
        var expiring = await _db.Points.AsNoTracking().Where(x => x.CompanyId == CompanyId && x.Remaining > 0 && x.ExpiresOn != null && x.ExpiresOn <= soon).SumAsync(x => (decimal?)x.Remaining, ct) ?? 0;
        var profiles = await _db.Profiles.AsNoTracking().Where(p => p.CompanyId == CompanyId && p.Visits > 0).Select(p => p.Visits).ToListAsync(ct);
        var top = await _db.Profiles.AsNoTracking().Where(p => p.CompanyId == CompanyId).OrderByDescending(p => p.TotalSpend).Take(10).ToListAsync(ct);
        var dated = await _db.Profiles.AsNoTracking().Where(p => p.CompanyId == CompanyId && (p.Birthday != null || p.Anniversary != null)).ToListAsync(ct);
        var upcoming = dated.SelectMany(p => new[] { ("Birthday", p.Birthday), ("Anniversary", p.Anniversary) }.Where(x => x.Item2 != null)
            .Select(x => (P: p, Kind: x.Item1, In: CrmMath.DaysUntil(x.Item2!.Value, today)))).Where(x => x.In <= 14).OrderBy(x => x.In).Take(20).ToList();
        var ids = top.Select(p => p.Id).Concat(upcoming.Select(u => u.P.Id)).Distinct().ToList();
        var guests = await _ctx.Guests.GetAsync(CompanyId, ids, ct);
        var tiers = await _db.Tiers.AsNoTracking().Where(t => t.CompanyId == CompanyId).ToDictionaryAsync(t => t.Id, ct);
        return new LoyaltyDashboardDto(members.Count, members.Count(p => p.EnrolledAt >= since), outstanding, CrmMath.ValueOf(outstanding, cfg.PointValue),
            recent.Where(x => x.Points > 0 && x.Kind is PointsKind.Earn or PointsKind.Bonus).Sum(x => x.Points), -recent.Where(x => x.Kind == PointsKind.Redeem).Sum(x => x.Points), expiring,
            await TiersAsync(ct), top.Where(p => guests.ContainsKey(p.Id) && p.TotalSpend > 0).Select(p => _profiles.Card(guests[p.Id], p, tiers, cfg.PointValue)).ToList(),
            upcoming.Where(u => guests.ContainsKey(u.P.Id)).Select(u => new UpcomingDateDto(u.P.Id, guests[u.P.Id].FullName, u.Kind,
                CrmMath.OccurrenceIn((u.Kind == "Birthday" ? u.P.Birthday : u.P.Anniversary)!.Value, today.AddDays(u.In).Year), u.In, u.P.TierId is { } t ? tiers.GetValueOrDefault(t)?.Name : null)).ToList(),
            profiles.Count == 0 ? 0 : Math.Round(100m * profiles.Count(v => v > 1) / profiles.Count, 1));
    }
}
