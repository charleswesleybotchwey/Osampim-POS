using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>The shared guest record (Sprint 4.1): CRM, POS and events read and update contact details through it.</summary>
public sealed class GuestDirectory : IGuestDirectory
{
    private readonly FrontDeskDbContext _db;
    public GuestDirectory(FrontDeskDbContext db) => _db = db;

    /// <summary>Digits only, Ghana numbers in local form (+233 24… → 024…).</summary>
    public static string? NormalisePhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var d = new string(phone.Where(char.IsDigit).ToArray());
        if (d.StartsWith("233") && d.Length == 12) d = "0" + d[3..];
        return d.Length == 0 ? null : d;
    }

    private async Task<List<GuestInfo>> InfoAsync(IQueryable<Guest> q, CancellationToken ct)
    {
        var guests = await q.ToListAsync(ct);
        var corpIds = guests.Where(g => g.CorporateAccountId != null).Select(g => g.CorporateAccountId!.Value).Distinct().ToList();
        var corps = corpIds.Count == 0 ? new Dictionary<Guid, string>()
            : await _db.CorporateAccounts.AsNoTracking().Where(c => corpIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        return guests.Select(g => new GuestInfo(g.Id, g.FullName, g.Phone, g.Email, g.Nationality, g.Address, g.CorporateAccountId,
            g.CorporateAccountId is { } c ? corps.GetValueOrDefault(c) : null, g.IsVip, g.Notes, g.CreatedAt)).ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, GuestInfo>> GetAsync(Guid companyId, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return new Dictionary<Guid, GuestInfo>();
        var list = ids.Distinct().ToList();
        return (await InfoAsync(_db.Guests.AsNoTracking().Where(g => g.CompanyId == companyId && list.Contains(g.Id)), ct)).ToDictionary(g => g.Id);
    }

    public async Task<IReadOnlyList<GuestInfo>> SearchAsync(Guid companyId, string? search, int take, CancellationToken ct)
    {
        var q = _db.Guests.AsNoTracking().Where(g => g.CompanyId == companyId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            var like = $"%{text}%";
            var digits = NormalisePhone(text);
            // 0244111222 also finds +233244111222 and "024 411 1222" kept with spaces stripped by staff.
            var tail = digits is { Length: >= 6 } ? $"%{(digits.StartsWith('0') ? digits[1..] : digits)}%" : null;
            q = q.Where(g => EF.Functions.ILike(g.FullName, like) || (g.Email != null && EF.Functions.ILike(g.Email, like))
                || (g.Phone != null && (EF.Functions.ILike(g.Phone, like) || (tail != null && EF.Functions.ILike(g.Phone.Replace(" ", "").Replace("-", ""), tail)))));
        }
        return await InfoAsync(q.OrderBy(g => g.FullName).Take(Math.Clamp(take, 1, 200)), ct);
    }

    public async Task<IReadOnlyList<GuestInfo>> MatchesAsync(Guid companyId, string? phone, string? email, CancellationToken ct)
    {
        var digits = NormalisePhone(phone);
        var mail = string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
        if (digits is null && mail is null) return Array.Empty<GuestInfo>();
        var tail = digits is { Length: >= 6 } ? "%" + (digits.StartsWith('0') ? digits[1..] : digits) : null;
        var candidates = await InfoAsync(_db.Guests.AsNoTracking().Where(g => g.CompanyId == companyId
            && ((mail != null && g.Email != null && g.Email.ToLower() == mail) || (tail != null && g.Phone != null && EF.Functions.ILike(g.Phone.Replace(" ", "").Replace("-", ""), tail)))).OrderBy(g => g.FullName).Take(20), ct);
        return candidates.Where(g => (mail != null && string.Equals(g.Email?.Trim(), mail, StringComparison.OrdinalIgnoreCase)) || (digits != null && NormalisePhone(g.Phone) == digits)).ToList();
    }

    public async Task<Result<GuestInfo>> SaveAsync(Guid companyId, Guid? id, GuestBasics b, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(b.FullName)) return Error.Validation("The guest's name is required.");
        if (b.Email is { Length: > 0 } e && !e.Contains('@')) return Error.Validation("Check the e-mail address.");
        if (b.CorporateAccountId is { } corp && !await _db.CorporateAccounts.AnyAsync(c => c.Id == corp && c.CompanyId == companyId, ct)) return Error.Validation("Company account not found.");
        var g = id is null ? new Guest { CompanyId = companyId } : await _db.Guests.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (g is null) return Error.NotFound("Guest");
        if (id is null) _db.Guests.Add(g);
        g.FullName = b.FullName.Trim(); g.Phone = string.IsNullOrWhiteSpace(b.Phone) ? null : b.Phone.Trim(); g.Email = string.IsNullOrWhiteSpace(b.Email) ? null : b.Email.Trim();
        g.Nationality = b.Nationality; g.Address = b.Address; g.CorporateAccountId = b.CorporateAccountId; g.Notes = b.Notes;
        await _db.SaveChangesAsync(ct);
        return (await GetAsync(companyId, new[] { g.Id }, ct))[g.Id];
    }

    public async Task SetVipAsync(Guid companyId, Guid guestId, bool vip, CancellationToken ct)
    {
        var g = await _db.Guests.FirstOrDefaultAsync(x => x.Id == guestId && x.CompanyId == companyId, ct);
        if (g is null || g.IsVip == vip) return;
        g.IsVip = vip;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<GuestStayInfo>> StaysAsync(Guid companyId, Guid guestId, CancellationToken ct)
    {
        var list = await _db.Reservations.AsNoTracking().Include(r => r.Rooms)
            .Where(r => r.CompanyId == companyId && (r.GuestId == guestId || _db.Stays.Any(s => s.ReservationId == r.Id && s.GuestId == guestId)))
            .OrderByDescending(r => r.Arrival).Take(100).ToListAsync(ct);
        var roomIds = list.SelectMany(r => r.Rooms).Where(x => x.RoomId != null).Select(x => x.RoomId!.Value).Distinct().ToList();
        var rooms = await _db.Rooms.AsNoTracking().Where(x => roomIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number, ct);
        return list.Select(r => new GuestStayInfo(r.Id, r.Number, r.Status.ToString(), r.Arrival, r.Departure,
            string.Join(", ", r.Rooms.Where(x => !x.IsCancelled && x.RoomId != null).Select(x => rooms.GetValueOrDefault(x.RoomId!.Value)).Where(n => n != null)),
            r.TotalAmount, r.BranchId)).ToList();
    }
}
