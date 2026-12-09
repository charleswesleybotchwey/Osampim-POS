using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Organisation.Contracts;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>Sprint 5.3 — stays as the key cards see them.</summary>
public sealed class StayKeyDirectory : IStayKeys
{
    private readonly FrontDeskDbContext _db;
    private readonly ISettingsReader _settings;
    public StayKeyDirectory(FrontDeskDbContext db, ISettingsReader settings) { _db = db; _settings = settings; }

    public async Task<StayKeyInfo?> FindAsync(Guid companyId, Guid stayId, CancellationToken ct)
    {
        var stay = await _db.Stays.AsNoTracking().FirstOrDefaultAsync(s => s.Id == stayId && s.CompanyId == companyId, ct);
        return stay is null ? null : (await MapAsync(new[] { stay }, ct)).FirstOrDefault();
    }

    public async Task<IReadOnlyList<StayKeyInfo>> InHouseAsync(Guid companyId, Guid branchId, CancellationToken ct)
    {
        var stays = await _db.Stays.AsNoTracking().Where(s => s.CompanyId == companyId && s.BranchId == branchId && s.Status == StayStatus.InHouse).ToListAsync(ct);
        return (await MapAsync(stays, ct)).OrderBy(s => s.RoomNumber.Length).ThenBy(s => s.RoomNumber).ToList();
    }

    private async Task<IReadOnlyList<StayKeyInfo>> MapAsync(IReadOnlyList<Stay> stays, CancellationToken ct)
    {
        if (stays.Count == 0) return Array.Empty<StayKeyInfo>();
        var roomIds = stays.Select(s => s.RoomId).Distinct().ToList();
        var resIds = stays.Select(s => s.ReservationId).Distinct().ToList();
        var rooms = await _db.Rooms.AsNoTracking().Where(r => roomIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Number, ct);
        var numbers = await _db.Reservations.AsNoTracking().Where(r => resIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Number, ct);
        var times = new Dictionary<Guid, TimeOnly>();
        foreach (var b in stays.Select(s => s.BranchId).Distinct())
            times[b] = TimeOnly.TryParse(await _settings.GetAsync(b, "frontdesk.checkout_time", ct), out var t) ? t : new TimeOnly(12, 0);
        return stays.Select(s => new StayKeyInfo(s.Id, s.ReservationId, numbers.GetValueOrDefault(s.ReservationId) ?? "", s.BranchId, s.RoomId, rooms.GetValueOrDefault(s.RoomId) ?? "?",
            s.GuestName, s.Arrival, s.Departure, times[s.BranchId], s.Status == StayStatus.InHouse)).ToList();
    }
}
