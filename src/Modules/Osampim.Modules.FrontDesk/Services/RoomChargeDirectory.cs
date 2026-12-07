using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Persistence;

namespace Osampim.Modules.FrontDesk.Services;

public sealed class RoomChargeDirectory : IRoomChargeDirectory
{
    private readonly FrontDeskDbContext _db;
    public RoomChargeDirectory(FrontDeskDbContext db) => _db = db;

    public async Task<IReadOnlyList<RoomChargeTarget>> InHouseAsync(Guid companyId, Guid branchId, CancellationToken ct)
    {
        var stays = await _db.Stays.AsNoTracking().Where(s => s.CompanyId == companyId && s.BranchId == branchId && s.Status == StayStatus.InHouse).ToListAsync(ct);
        return (await MapAsync(stays, ct)).OrderBy(t => t.RoomNumber.Length).ThenBy(t => t.RoomNumber).ToList();
    }

    public async Task<RoomChargeTarget?> FindAsync(Guid companyId, Guid folioId, CancellationToken ct)
    {
        var stay = await _db.Stays.AsNoTracking().Where(s => s.CompanyId == companyId && s.FolioId == folioId).OrderByDescending(s => s.CheckedInAt).FirstOrDefaultAsync(ct);
        return stay is null ? null : (await MapAsync(new[] { stay }, ct)).FirstOrDefault();
    }

    // Plain queries per table: EF cannot filter on members of a record built through its constructor.
    private async Task<IReadOnlyList<RoomChargeTarget>> MapAsync(IReadOnlyList<Stay> stays, CancellationToken ct)
    {
        if (stays.Count == 0) return Array.Empty<RoomChargeTarget>();
        var folioIds = stays.Select(s => s.FolioId).ToList();
        var roomIds = stays.Select(s => s.RoomId).Distinct().ToList();
        var folios = await _db.Folios.AsNoTracking().Where(f => folioIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        var rooms = await _db.Rooms.AsNoTracking().Where(r => roomIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Number, ct);
        return stays.Where(s => folios.ContainsKey(s.FolioId)).Select(s =>
        {
            var f = folios[s.FolioId];
            return new RoomChargeTarget(f.Id, f.Number, s.BranchId, rooms.GetValueOrDefault(s.RoomId) ?? "?", s.GuestName, s.Departure, s.AllowCharges,
                s.Status == StayStatus.InHouse && f.Status == FolioStatus.Open);
        }).ToList();
    }
}
