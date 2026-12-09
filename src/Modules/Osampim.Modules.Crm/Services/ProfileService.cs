using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Crm.Domain;
using Osampim.Modules.Crm.Persistence;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Crm.Services;

/// <summary>Guest profiles across departments: search, the guest's 360° view, contact details, preferences, consent, membership and tier.</summary>
public sealed class ProfileService
{
    private readonly CrmDbContext _db;
    private readonly CrmContext _ctx;
    private readonly LoyaltyEngine _loyalty;

    public ProfileService(CrmDbContext db, CrmContext ctx, LoyaltyEngine loyalty) { _db = db; _ctx = ctx; _loyalty = loyalty; }

    private Guid CompanyId => _ctx.CompanyId;

    internal static TierRef? Ref(Tier? t) => t is null ? null : new TierRef(t.Id, t.Name, t.Color, t.IsVip);

    internal GuestCardDto Card(GuestInfo g, CustomerProfile? p, IReadOnlyDictionary<Guid, Tier> tiers, decimal pointValue) => new(g.Id, g.FullName,
        _ctx.SeesContacts ? g.Phone : CrmMath.Mask(g.Phone, false), _ctx.SeesContacts ? g.Email : CrmMath.Mask(g.Email, true), g.CorporateName, g.IsVip,
        p?.MembershipNumber, p?.TierId is { } t ? Ref(tiers.GetValueOrDefault(t)) : null, p?.PointsBalance ?? 0, CrmMath.ValueOf(p?.PointsBalance ?? 0, pointValue),
        p?.Visits ?? 0, p?.TotalSpend ?? 0, p?.LastVisitAt, p?.Preferences, p?.Birthday);

    private async Task<Dictionary<Guid, Tier>> TiersAsync(CancellationToken ct) =>
        await _db.Tiers.AsNoTracking().Where(t => t.CompanyId == CompanyId).ToDictionaryAsync(t => t.Id, ct);

    public async Task<IReadOnlyList<GuestCardDto>> SearchAsync(GuestListQuery q, CancellationToken ct)
    {
        var tiers = await TiersAsync(ct);
        var value = (await _loyalty.SettingsAsync(ct)).PointValue;
        var take = Math.Clamp(q.Take, 1, 500);
        List<(GuestInfo G, CustomerProfile? P)> rows;
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var text = q.Search.Trim();
            var guests = (await _ctx.Guests.SearchAsync(CompanyId, text, 200, ct)).ToList();
            // Membership numbers are searched too.
            var byMember = await _db.Profiles.AsNoTracking().Where(p => p.CompanyId == CompanyId && p.MembershipNumber != null && EF.Functions.ILike(p.MembershipNumber, $"%{text}%"))
                .OrderBy(p => p.MembershipNumber).Select(p => p.Id).Take(50).ToListAsync(ct);
            var missing = byMember.Where(id => guests.All(g => g.Id != id)).ToList();
            if (missing.Count > 0) guests.AddRange((await _ctx.Guests.GetAsync(CompanyId, missing, ct)).Values);
            var ids = guests.Select(g => g.Id).ToList();
            var profiles = await _db.Profiles.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            rows = guests.Select(g => (g, profiles.GetValueOrDefault(g.Id))).ToList();
        }
        else
        {
            var pq = _db.Profiles.AsNoTracking().Where(p => p.CompanyId == CompanyId);
            if (q.TierId is { } t) pq = pq.Where(p => p.TierId == t);
            if (q.Members == true) pq = pq.Where(p => p.MembershipNumber != null);
            pq = q.Sort switch
            {
                "spend" => pq.OrderByDescending(p => p.TotalSpend),
                "points" => pq.OrderByDescending(p => p.PointsBalance),
                "visits" => pq.OrderByDescending(p => p.Visits),
                _ => pq.OrderByDescending(p => p.LastVisitAt ?? p.CreatedAt),
            };
            var profiles = await pq.Take(take).ToListAsync(ct);
            var guests = await _ctx.Guests.GetAsync(CompanyId, profiles.Select(p => p.Id).ToList(), ct);
            rows = profiles.Where(p => guests.ContainsKey(p.Id)).Select(p => (guests[p.Id], (CustomerProfile?)p)).ToList();
        }
        if (q.TierId is { } tf) rows = rows.Where(r => r.P?.TierId == tf).ToList();
        if (q.Members == true) rows = rows.Where(r => r.P?.MembershipNumber != null).ToList();
        return rows.Take(take).Select(r => Card(r.G, r.P, tiers, value)).ToList();
    }

    /// <summary>The guest card for the POS and the front desk, by guest id or membership number.</summary>
    public async Task<Result<GuestCardDto>> CardAsync(Guid? guestId, string? member, CancellationToken ct)
    {
        CustomerProfile? p = null;
        if (guestId is null && !string.IsNullOrWhiteSpace(member))
        {
            var m = member.Trim().ToUpperInvariant();
            p = await _db.Profiles.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == CompanyId && x.MembershipNumber == m, ct);
            if (p is null) return Error.NotFound("Member");
            guestId = p.Id;
        }
        if (guestId is null) return Error.Validation("Give the guest or the membership number.");
        var g = (await _ctx.Guests.GetAsync(CompanyId, new[] { guestId.Value }, ct)).GetValueOrDefault(guestId.Value);
        if (g is null) return Error.NotFound("Guest");
        p ??= await _db.Profiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == g.Id, ct);
        return Card(g, p, await TiersAsync(ct), (await _loyalty.SettingsAsync(ct)).PointValue);
    }

    public async Task<Result<ProfileDto>> GetAsync(Guid guestId, CancellationToken ct)
    {
        var g = (await _ctx.Guests.GetAsync(CompanyId, new[] { guestId }, ct)).GetValueOrDefault(guestId);
        if (g is null) return Error.NotFound("Guest");
        var p = await _db.Profiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == guestId, ct);
        var tiers = await TiersAsync(ct);
        var cfg = await _loyalty.SettingsAsync(ct);
        var spend12 = await _loyalty.Spend12Async(guestId, ct);
        var current = p?.TierId is { } tid ? tiers.GetValueOrDefault(tid) : null;
        var next = p?.MembershipNumber is null ? null : CrmMath.NextTier(current, spend12, tiers.Values);
        var activity = await _db.Activities.AsNoTracking().Where(a => a.GuestId == guestId).OrderByDescending(a => a.OccurredAt).Take(100).ToListAsync(ct);
        var points = await _db.Points.AsNoTracking().Where(x => x.GuestId == guestId).OrderByDescending(x => x.At).Take(100).ToListAsync(ct);
        var soon = _ctx.Today.AddDays(60);
        var lots = await _db.Points.AsNoTracking().Where(x => x.GuestId == guestId && x.Remaining > 0 && x.ExpiresOn != null).ToListAsync(ct);
        var vouchers = await _db.Vouchers.AsNoTracking().Where(v => v.GuestId == guestId).OrderByDescending(v => v.IssuedAt).Take(50).ToListAsync(ct);
        var feedback = await _db.Feedback.AsNoTracking().Where(f => f.GuestId == guestId).OrderByDescending(f => f.ReportedAt).Take(50).ToListAsync(ct);
        var messages = _ctx.SeesContacts
            ? await _db.Messages.AsNoTracking().Where(m => m.GuestId == guestId).OrderByDescending(m => m.QueuedAt).Take(50).ToListAsync(ct) : new List<Message>();
        var stays = (await _ctx.Guests.StaysAsync(CompanyId, guestId, ct)).Select(s => new StayRef(s.ReservationId, s.Number, s.Status, s.Arrival, s.Departure, s.Rooms, s.Total)).ToList();
        var dups = (await _ctx.Guests.MatchesAsync(CompanyId, g.Phone, g.Email, ct)).Where(x => x.Id != g.Id).ToList();
        var dupIds = dups.Select(d => d.Id).ToList();
        var dupProfiles = await _db.Profiles.AsNoTracking().Where(x => dupIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        return new ProfileDto(Card(g, p, tiers, cfg.PointValue), g.Nationality, _ctx.SeesContacts ? g.Address : null, g.CorporateAccountId, g.Notes, p?.Notes, p?.Anniversary,
            p?.EnrolledAt, p?.TierLocked ?? false, p?.TierNote,
            new ConsentDto(p?.ConsentEmail ?? false, p?.ConsentSms ?? false, p?.ConsentWhatsApp ?? false, p?.DoNotContact ?? false, p?.ConsentUpdatedAt, p?.ConsentSource),
            p?.PointsEarned ?? 0, p?.PointsRedeemed ?? 0, spend12, Ref(next), next is null ? null : CrmMath.R2(next.MinSpend - spend12),
            lots.Select(l => l.ExpiresOn).Min(), lots.Where(l => l.ExpiresOn <= soon).Sum(l => l.Remaining), p?.FirstVisitAt,
            activity.Select(a => new ActivityDto(a.Id, a.Channel, a.Reference, a.Description, a.Amount, a.Points, a.OccurredAt, a.ReversalOfSourceId != null)).ToList(),
            points.Select(ToDto).ToList(), stays, vouchers.Select(v => VoucherService.ToDto(v, Array.Empty<VoucherUse>())).ToList(),
            feedback.Select(f => FeedbackService.Summary(f, _ctx.Now)).ToList(), messages.Select(m => CampaignService.ToDto(m, g.FullName)).ToList(),
            dups.Select(d => Card(d, dupProfiles.GetValueOrDefault(d.Id), tiers, cfg.PointValue)).ToList());
    }

    internal static PointsEntryDto ToDto(PointsEntry x) => new(x.Id, x.Kind, x.Points, x.Value, x.Remaining, x.ExpiresOn, x.Description, x.At, x.ByName);

    /// <summary>Creates (id null) or updates a guest. A new guest whose phone or e-mail is already on file is refused, so the existing profile is used instead.</summary>
    public async Task<Result<ProfileDto>> SaveAsync(Guid? id, SaveProfileRequest r, CancellationToken ct)
    {
        if (r.Birthday is { } b && b > _ctx.Today) return Error.Validation("The birthday cannot be in the future.");
        if (id is null)
        {
            var dups = await _ctx.Guests.MatchesAsync(CompanyId, r.Phone, r.Email, ct);
            if (dups.Count > 0) return Error.Conflict($"{dups[0].FullName} already has this phone number or e-mail. Open that guest instead.");
        }
        else
        {
            var existing = (await _ctx.Guests.GetAsync(CompanyId, new[] { id.Value }, ct)).GetValueOrDefault(id.Value);
            if (existing is null) return Error.NotFound("Guest");
            // Staff who cannot see contact details keep them (masked values come back from the form).
            if (!_ctx.SeesContacts) r = r with { Phone = existing.Phone, Email = existing.Email, Address = existing.Address };
        }
        var saved = await _ctx.Guests.SaveAsync(CompanyId, id, new GuestBasics(r.FullName, r.Phone, r.Email, r.Nationality, r.Address, r.CorporateAccountId, r.Notes), ct);
        if (!saved.IsSuccess) return saved.Error;
        var p = (await _loyalty.ProfileAsync(CompanyId, saved.Value.Id, true, ct))!;
        p.Birthday = r.Birthday; p.Anniversary = r.Anniversary; p.Preferences = CrmMath.JoinTags(r.Preferences); p.Notes = string.IsNullOrWhiteSpace(r.CrmNotes) ? null : r.CrmNotes.Trim();
        if (r.Consent is { } c) SetConsent(p, c);
        if (r.Enrol == true) await _loyalty.EnrolAsync(p, await _ctx.Numbers.NextAsync(await _ctx.BranchAsync(ct), "MBR", "MBR", ct), await _ctx.UserNameAsync(ct), ct);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(p.Id, ct);
    }

    private void SetConsent(CustomerProfile p, ConsentRequest c)
    {
        if (p.ConsentEmail == c.Email && p.ConsentSms == c.Sms && p.ConsentWhatsApp == c.WhatsApp && !(p.DoNotContact && (c.Email || c.Sms || c.WhatsApp))) return;
        p.ConsentEmail = c.Email; p.ConsentSms = c.Sms; p.ConsentWhatsApp = c.WhatsApp;
        // Opting in again lifts an earlier unsubscribe.
        if (c.Email || c.Sms || c.WhatsApp) p.DoNotContact = false;
        p.ConsentUpdatedAt = _ctx.Now; p.ConsentSource = LoyaltyEngine.Cut(string.IsNullOrWhiteSpace(c.Source) ? "Staff" : c.Source.Trim(), 64);
    }

    public async Task<Result<ProfileDto>> ConsentAsync(Guid guestId, ConsentRequest c, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(c.Source)) return Error.Validation("Say how the guest gave or withdrew consent (form, phone, e-mail…).");
        var p = await _loyalty.ProfileAsync(CompanyId, guestId, true, ct);
        if (p is null) return Error.NotFound("Guest");
        SetConsent(p, c);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(guestId, ct);
    }

    public async Task<Result<ProfileDto>> EnrolAsync(Guid guestId, CancellationToken ct)
    {
        var p = await _loyalty.ProfileAsync(CompanyId, guestId, true, ct);
        if (p is null) return Error.NotFound("Guest");
        if (p.MembershipNumber is not null) return Error.Conflict($"Already a member ({p.MembershipNumber}).");
        await _loyalty.EnrolAsync(p, await _ctx.Numbers.NextAsync(await _ctx.BranchAsync(ct), "MBR", "MBR", ct), await _ctx.UserNameAsync(ct), ct);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(guestId, ct);
    }

    public async Task<Result<ProfileDto>> TierAsync(Guid guestId, TierOverrideRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why the tier is changed.");
        var p = await _loyalty.ProfileAsync(CompanyId, guestId, false, ct);
        if (p?.MembershipNumber is null) return Error.Conflict("The guest is not a loyalty member.");
        if (r.TierId is { } t && !await _db.Tiers.AnyAsync(x => x.Id == t && x.CompanyId == CompanyId && x.IsActive, ct)) return Error.Validation("Choose an active tier.");
        p.TierNote = LoyaltyEngine.Cut($"{r.Reason.Trim()} — {await _ctx.UserNameAsync(ct)}, {_ctx.Today:d MMM yyyy}", 256);
        if (r.TierId is null) { p.TierLocked = false; await _loyalty.EvaluateTierAsync(p, ct); }
        else
        {
            var tiers = await _db.Tiers.AsNoTracking().Where(x => x.CompanyId == CompanyId).ToListAsync(ct);
            var before = tiers.FirstOrDefault(x => x.Id == p.TierId); var after = tiers.First(x => x.Id == r.TierId);
            p.TierId = after.Id; p.TierLocked = true;
            if ((before?.IsVip ?? false) != after.IsVip) await _ctx.Guests.SetVipAsync(CompanyId, p.Id, after.IsVip, ct);
        }
        await _db.SaveChangesAsync(ct);
        return await GetAsync(guestId, ct);
    }

    public async Task<Result<ProfileDto>> AdjustPointsAsync(Guid guestId, PointsAdjustRequest r, CancellationToken ct)
    {
        var done = await _loyalty.AdjustAsync(CompanyId, guestId, r.Id, r.Points, r.Reason, await _ctx.UserNameAsync(ct), ct);
        return done.IsSuccess ? await GetAsync(guestId, ct) : done.Error;
    }

    /// <summary>A new customer from the POS: refused when the phone or e-mail is already on file (that guest is found instead).</summary>
    public async Task<Result<GuestCardDto>> QuickAsync(QuickGuestRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Phone) && string.IsNullOrWhiteSpace(r.Email)) return Error.Validation("Enter the customer's phone number or e-mail.");
        var consent = r.ConsentSms || r.ConsentWhatsApp || r.ConsentEmail ? new ConsentRequest(r.ConsentEmail, r.ConsentSms, r.ConsentWhatsApp, "Asked at the counter") : null;
        var saved = await SaveAsync(null, new SaveProfileRequest(r.FullName, r.Phone, r.Email, null, null, null, null, null, null, null, null, r.Enrol, consent), ct);
        return saved.IsSuccess ? saved.Value.Card : saved.Error;
    }

    /// <summary>The link at the bottom of marketing e-mails: stops all marketing to the guest.</summary>
    public async Task<bool> UnsubscribeAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 32) return false;
        var p = await _db.Profiles.FirstOrDefaultAsync(x => x.UnsubscribeToken == token, ct);
        if (p is null) return false;
        p.DoNotContact = true; p.ConsentEmail = p.ConsentSms = p.ConsentWhatsApp = false; p.ConsentUpdatedAt = _ctx.Now; p.ConsentSource = "Unsubscribe link";
        await _db.SaveChangesAsync(ct);
        return true;
    }
}
