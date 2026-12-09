using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Crm.Domain;
using Osampim.Modules.Crm.Persistence;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Crm.Services;

/// <summary>
/// The points ledger and tiers. Works for an explicit company (it runs from outbox handlers and the daily worker as well as from requests).
/// Points earned are a liability at their GH₵ value: earning posts Dr loyalty cost / Cr points outstanding; expiry and refunds reverse it;
/// spending points at the POS is a payment method (pay.Points) cleared by the sales journal.
/// </summary>
public sealed class LoyaltyEngine
{
    private readonly CrmDbContext _db;
    private readonly ISettingsReader _settings;
    private readonly IJournalPoster _journals;
    private readonly IGuestDirectory _guests;
    private readonly IBranchDirectory _branches;
    private readonly IClock _clock;
    private LoyaltySettingsDto? _cfg;

    public LoyaltyEngine(CrmDbContext db, ISettingsReader settings, IJournalPoster journals, IGuestDirectory guests, IBranchDirectory branches, IClock clock)
    {
        _db = db; _settings = settings; _journals = journals; _guests = guests; _branches = branches; _clock = clock;
    }

    public DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);
    public DateOnly DateOf(DateTimeOffset at) => DateOnly.FromDateTime(at.ToOffset(_clock.Now.Offset).DateTime);

    private async Task<string> SettingAsync(string key, string fallback, CancellationToken ct) => await _settings.GetAsync(null, key, ct) ?? fallback;
    private static decimal Dec(string s, decimal fallback) => decimal.TryParse(s, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;

    public async Task<LoyaltySettingsDto> SettingsAsync(CancellationToken ct) => _cfg ??= new LoyaltySettingsDto(
        Dec(await SettingAsync("crm.loyalty.points_per_cedi", "1", ct), 1), Dec(await SettingAsync("crm.loyalty.point_value", "0.02", ct), 0.02m),
        (int)Dec(await SettingAsync("crm.loyalty.expiry_months", "12", ct), 12), Dec(await SettingAsync("crm.loyalty.min_redeem", "100", ct), 100),
        Dec(await SettingAsync("crm.loyalty.enrol_bonus", "0", ct), 0), CrmMath.Tags(await SettingAsync("crm.loyalty.channels", "Stay,Pos,Event", ct)));

    public async Task<Guid> DefaultBranchAsync(Guid companyId, CancellationToken ct) =>
        (await _branches.ListAsync(ct)).FirstOrDefault(b => b.CompanyId == companyId)?.BranchId ?? (await _branches.GetDefaultAsync(ct))?.BranchId
        ?? throw new InvalidOperationException("No branch is set up.");

    /// <summary>The guest's CRM profile, created on first use (the guest must exist at the front desk).</summary>
    public async Task<CustomerProfile?> ProfileAsync(Guid companyId, Guid guestId, bool create, CancellationToken ct)
    {
        var p = await _db.Profiles.FirstOrDefaultAsync(x => x.Id == guestId && x.CompanyId == companyId, ct)
             ?? _db.Profiles.Local.FirstOrDefault(x => x.Id == guestId);
        if (p is not null || !create) return p;
        if (!(await _guests.GetAsync(companyId, new[] { guestId }, ct)).ContainsKey(guestId)) return null;
        p = new CustomerProfile(guestId) { CompanyId = companyId, UnsubscribeToken = CrmMath.Token() };
        _db.Profiles.Add(p);
        return p;
    }

    private DateOnly? ExpiryFrom(DateOnly day, LoyaltySettingsDto cfg) => cfg.ExpiryMonths > 0 ? day.AddMonths(cfg.ExpiryMonths) : null;

    private async Task<Guid?> JournalAsync(Guid companyId, Guid branchId, DateOnly date, string key, string description, decimal value, bool accrue, CancellationToken ct)
    {
        value = CrmMath.R2(value);
        if (value <= 0) return null;
        var lines = accrue
            ? new[] { new JournalPostLine("loyalty_cost", null, value, 0, description), new JournalPostLine("loyalty_liability", null, 0, value, description) }
            : new[] { new JournalPostLine("loyalty_liability", null, value, 0, description), new JournalPostLine("loyalty_cost", null, 0, value, description) };
        return await _journals.PostAsync(new JournalPostRequest(companyId, branchId, date, "Loyalty", key, description, lines), ct);
    }

    /// <summary>Records a visit/spend (or its reversal) and awards or takes back points. Idempotent by channel + source.</summary>
    public async Task RecordAsync(CustomerActivity e, CancellationToken ct)
    {
        if (await _db.Activities.AnyAsync(a => a.Channel == e.Channel && a.SourceId == e.SourceId, ct)) return;
        var p = await ProfileAsync(e.CompanyId, e.GuestId, true, ct);
        if (p is null) return;
        var cfg = await SettingsAsync(ct);
        var a = new Activity
        {
            CompanyId = e.CompanyId, BranchId = e.BranchId, GuestId = e.GuestId, Channel = e.Channel, SourceId = e.SourceId, ReversalOfSourceId = e.ReversalOfSourceId,
            Reference = Cut(e.Reference, 32), Description = Cut(e.Description, 256), Amount = CrmMath.R2(e.Amount), OccurredAt = e.At, RecordedAt = _clock.UtcNow
        };
        _db.Activities.Add(a);
        p.TotalSpend = CrmMath.R2(p.TotalSpend + a.Amount);
        if (a.Amount > 0 && e.ReversalOfSourceId is null)
        {
            p.Visits++;
            if (p.FirstVisitAt is null || e.At < p.FirstVisitAt) p.FirstVisitAt = e.At;
            if (p.LastVisitAt is null || e.At > p.LastVisitAt) p.LastVisitAt = e.At;
        }
        var key = $"earn:{e.Channel}:{e.SourceId:N}";
        if (p.MembershipNumber is not null && a.Amount > 0 && e.ReversalOfSourceId is null && cfg.Channels.Contains(e.Channel, StringComparer.OrdinalIgnoreCase))
        {
            var tier = p.TierId is { } tid ? await _db.Tiers.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tid, ct) : null;
            var points = CrmMath.PointsFor(a.Amount, cfg.PointsPerCedi, tier?.EarnMultiplier ?? 1m);
            if (points > 0)
            {
                var value = CrmMath.ValueOf(points, cfg.PointValue);
                var journal = await JournalAsync(e.CompanyId, e.BranchId, DateOf(e.At), key, $"Loyalty points {e.Reference}", value, true, ct);
                _db.Points.Add(new PointsEntry
                {
                    CompanyId = e.CompanyId, GuestId = e.GuestId, Kind = PointsKind.Earn, Points = points, Value = value, Remaining = points, ExpiresOn = ExpiryFrom(DateOf(e.At), cfg),
                    Key = key, Description = Cut($"{e.Description} ({e.Reference})", 256), At = e.At, ByName = "System", JournalId = journal
                });
                a.Points = points; p.PointsBalance += points; p.PointsEarned += points;
            }
        }
        else if (a.Amount < 0 && e.ReversalOfSourceId is { } orig)
        {
            var original = await _db.Activities.AsNoTracking().FirstOrDefaultAsync(x => x.Channel == e.Channel && x.SourceId == orig, ct);
            if (original is { Points: > 0 })
            {
                var already = -await _db.Activities.Where(x => x.Channel == e.Channel && x.ReversalOfSourceId == orig).SumAsync(x => (decimal?)x.Points, ct) ?? 0m;
                var want = Math.Min(CrmMath.PointsToReverse(original.Points, original.Amount, a.Amount), original.Points - already);
                var take = Math.Min(Math.Max(0, want), p.PointsBalance);
                if (take > 0)
                {
                    var rkey = $"reverse:{e.Channel}:{e.SourceId:N}";
                    var value = CrmMath.ValueOf(take, cfg.PointValue);
                    var journal = await JournalAsync(e.CompanyId, e.BranchId, DateOf(e.At), rkey, $"Loyalty points taken back {e.Reference}", value, false, ct);
                    await UseLotsAsync(e.GuestId, take, ct);
                    _db.Points.Add(new PointsEntry { CompanyId = e.CompanyId, GuestId = e.GuestId, Kind = PointsKind.Reverse, Points = -take, Value = -value, Key = rkey,
                        Description = Cut($"Refund {e.Reference}", 256), At = e.At, ByName = "System", JournalId = journal });
                    a.Points = -take; p.PointsBalance -= take; p.PointsEarned -= take;
                }
            }
        }
        await EvaluateTierAsync(p, ct, a.OccurredAt >= _clock.UtcNow.AddDays(-365) ? a.Amount : 0);
        await _db.SaveChangesAsync(ct);
    }

    private async Task UseLotsAsync(Guid guestId, decimal points, CancellationToken ct)
    {
        var lots = await _db.Points.Where(x => x.GuestId == guestId && x.Remaining > 0).ToListAsync(ct);
        foreach (var (lot, take) in CrmMath.Consume(lots, points).Takes) lot.Remaining -= take;
    }

    public async Task<decimal> Spend12Async(Guid guestId, CancellationToken ct)
    {
        var since = _clock.UtcNow.AddDays(-365);
        return CrmMath.R2(await _db.Activities.Where(a => a.GuestId == guestId && a.OccurredAt >= since).SumAsync(a => (decimal?)a.Amount, ct) ?? 0m);
    }

    /// <summary>Moves the guest to the tier their last 12 months' spend reaches (unless a manager fixed it) and keeps the front desk VIP flag in step.</summary>
    /// <param name="unsaved">Spend recorded in this unit of work but not saved yet (counted on top of the database).</param>
    public async Task EvaluateTierAsync(CustomerProfile p, CancellationToken ct, decimal unsaved = 0)
    {
        var tiers = await _db.Tiers.AsNoTracking().Where(t => t.CompanyId == p.CompanyId).ToListAsync(ct);
        var old = tiers.FirstOrDefault(t => t.Id == p.TierId);
        var next = p.TierLocked ? old : (p.MembershipNumber is null ? null : CrmMath.PickTier(await Spend12Async(p.Id, ct) + unsaved, tiers));
        if (next?.Id == p.TierId) return;
        p.TierId = next?.Id;
        if ((old?.IsVip ?? false) != (next?.IsVip ?? false)) await _guests.SetVipAsync(p.CompanyId, p.Id, next?.IsVip ?? false, ct);
    }

    /// <summary>A manager's adjustment: positive adds a bonus lot, negative takes points away (oldest first).</summary>
    public async Task<Result<PointsEntry>> AdjustAsync(Guid companyId, Guid guestId, Guid id, decimal points, string reason, string byName, CancellationToken ct)
    {
        var key = $"adjust:{id:N}";
        if (await _db.Points.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.Key == key, ct) is { } done) return done;
        if (points == 0 || points != Math.Floor(points)) return Error.Validation("Enter a whole number of points to add or take away.");
        if (string.IsNullOrWhiteSpace(reason)) return Error.Validation("Say why the points are adjusted.");
        var p = await ProfileAsync(companyId, guestId, false, ct);
        if (p?.MembershipNumber is null) return Error.Conflict("The guest is not a loyalty member.");
        if (points < 0 && p.PointsBalance + points < 0) return Error.Conflict($"The guest has only {p.PointsBalance:N0} points.");
        var cfg = await SettingsAsync(ct);
        var value = CrmMath.ValueOf(Math.Abs(points), cfg.PointValue);
        var journal = await JournalAsync(companyId, await DefaultBranchAsync(companyId, ct), Today, key, $"Loyalty points adjusted: {reason.Trim()}", value, points > 0, ct);
        if (points < 0) await UseLotsAsync(guestId, -points, ct);
        var entry = new PointsEntry
        {
            CompanyId = companyId, GuestId = guestId, Kind = points > 0 ? PointsKind.Bonus : PointsKind.Adjust, Points = points, Value = points > 0 ? value : -value,
            Remaining = points > 0 ? points : 0, ExpiresOn = points > 0 ? ExpiryFrom(Today, cfg) : null, Key = key, Description = Cut(reason.Trim(), 256), At = _clock.UtcNow, ByName = byName, JournalId = journal
        };
        _db.Points.Add(entry);
        p.PointsBalance += points;
        if (points > 0) p.PointsEarned += points; else p.PointsRedeemed -= points;
        await _db.SaveChangesAsync(ct);
        return entry;
    }

    /// <summary>Joins the programme: membership number, a welcome bonus if configured, and the entry tier.</summary>
    public async Task EnrolAsync(CustomerProfile p, string number, string byName, CancellationToken ct)
    {
        if (p.MembershipNumber is not null) return;
        p.MembershipNumber = number; p.EnrolledAt = _clock.UtcNow;
        var cfg = await SettingsAsync(ct);
        if (cfg.EnrolBonus > 0)
        {
            var key = $"welcome:{p.Id:N}";
            var value = CrmMath.ValueOf(cfg.EnrolBonus, cfg.PointValue);
            var journal = await JournalAsync(p.CompanyId, await DefaultBranchAsync(p.CompanyId, ct), Today, key, $"Welcome points {number}", value, true, ct);
            _db.Points.Add(new PointsEntry { CompanyId = p.CompanyId, GuestId = p.Id, Kind = PointsKind.Bonus, Points = cfg.EnrolBonus, Value = value, Remaining = cfg.EnrolBonus,
                ExpiresOn = ExpiryFrom(Today, cfg), Key = key, Description = "Welcome points", At = _clock.UtcNow, ByName = byName, JournalId = journal });
            p.PointsBalance += cfg.EnrolBonus; p.PointsEarned += cfg.EnrolBonus;
        }
        await EvaluateTierAsync(p, ct);
    }

    // ---------- paying with points (POS) ----------
    public async Task<Result<PointsRedemption>> RedeemAsync(Guid companyId, Guid guestId, Guid paymentId, decimal amount, string reference, CancellationToken ct)
    {
        var key = $"redeem:{paymentId:N}";
        var cfg = await SettingsAsync(ct);
        var p = await ProfileAsync(companyId, guestId, false, ct);
        if (await _db.Points.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.Key == key, ct) is { } done)
            return new PointsRedemption(-done.Points, -done.Value, p?.PointsBalance ?? 0);
        if (p?.MembershipNumber is null) return Error.Validation("Only loyalty members can pay with points.");
        amount = CrmMath.R2(amount);
        if (amount <= 0) return Error.Validation("Enter the amount to pay with points.");
        var points = CrmMath.PointsNeeded(amount, cfg.PointValue);
        if (p.PointsBalance < cfg.MinRedeem) return Error.Conflict($"Points can be used from {cfg.MinRedeem:N0} points; the guest has {p.PointsBalance:N0}.");
        if (points > p.PointsBalance)
            return Error.Conflict($"The guest has {p.PointsBalance:N0} points, worth GH₵{CrmMath.ValueOf(p.PointsBalance, cfg.PointValue):N2}; GH₵{amount:N2} needs {points:N0}.");
        await UseLotsAsync(guestId, points, ct);
        _db.Points.Add(new PointsEntry { CompanyId = companyId, GuestId = guestId, Kind = PointsKind.Redeem, Points = -points, Value = -amount, Key = key,
            Description = Cut($"Paid with points: {reference}", 256), At = _clock.UtcNow, ByName = "POS" });
        p.PointsBalance -= points; p.PointsRedeemed += points;
        await _db.SaveChangesAsync(ct);
        return new PointsRedemption(points, amount, p.PointsBalance);
    }

    public async Task ReverseRedemptionAsync(Guid companyId, Guid paymentId, string reason, CancellationToken ct)
    {
        var key = $"redeem:{paymentId:N}"; var back = $"unredeem:{paymentId:N}";
        var r = await _db.Points.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.Key == key, ct);
        if (r is null || await _db.Points.AnyAsync(x => x.CompanyId == companyId && x.Key == back, ct)) return;
        var p = await ProfileAsync(companyId, r.GuestId, false, ct);
        if (p is null) return;
        var cfg = await SettingsAsync(ct);
        _db.Points.Add(new PointsEntry { CompanyId = companyId, GuestId = r.GuestId, Kind = PointsKind.RedeemReversal, Points = -r.Points, Value = -r.Value, Remaining = -r.Points,
            ExpiresOn = ExpiryFrom(Today, cfg), Key = back, Description = Cut($"Points returned: {reason}", 256), At = _clock.UtcNow, ByName = "POS" });
        p.PointsBalance += -r.Points; p.PointsRedeemed -= -r.Points;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Expires points whose lots passed their date (one entry and journal per guest per day).</summary>
    public async Task<int> ExpireAsync(Guid companyId, CancellationToken ct)
    {
        var today = Today;
        var lots = await _db.Points.Where(x => x.CompanyId == companyId && x.Remaining > 0 && x.ExpiresOn != null && x.ExpiresOn < today).ToListAsync(ct);
        if (lots.Count == 0) return 0;
        var cfg = await SettingsAsync(ct);
        var branch = await DefaultBranchAsync(companyId, ct);
        var n = 0;
        foreach (var g in lots.GroupBy(l => l.GuestId))
        {
            var p = await ProfileAsync(companyId, g.Key, false, ct);
            if (p is null) continue;
            var pts = Math.Min(g.Sum(l => l.Remaining), Math.Max(0, p.PointsBalance));
            foreach (var l in g) l.Remaining = 0;
            if (pts <= 0) continue;
            var key = $"expire:{g.Key:N}:{today:yyyyMMdd}";
            var value = CrmMath.ValueOf(pts, cfg.PointValue);
            var journal = await JournalAsync(companyId, branch, today, key, "Loyalty points expired", value, false, ct);
            _db.Points.Add(new PointsEntry { CompanyId = companyId, GuestId = g.Key, Kind = PointsKind.Expire, Points = -pts, Value = -value, Key = key, Description = "Points expired",
                At = _clock.UtcNow, ByName = "System", JournalId = journal });
            p.PointsBalance -= pts; n++;
        }
        await _db.SaveChangesAsync(ct);
        return n;
    }

    internal static string Cut(string? s, int max) => s is null ? string.Empty : s.Length <= max ? s : s[..max];
}
