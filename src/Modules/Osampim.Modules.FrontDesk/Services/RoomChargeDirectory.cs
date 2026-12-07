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
        var rows = await Query(companyId).Where(x => x.Stay.BranchId == branchId && x.Stay.Status == StayStatus.InHouse).ToListAsync(ct);
        return rows.Select(Map).OrderBy(t => t.RoomNumber.Length).ThenBy(t => t.RoomNumber).ToList();
    }

    public async Task<RoomChargeTarget?> FindAsync(Guid companyId, Guid folioId, CancellationToken ct)
    {
        var row = await Query(companyId).Where(x => x.Folio.Id == folioId).OrderByDescending(x => x.Stay.CheckedInAt).FirstOrDefaultAsync(ct);
        return row is null ? null : Map(row);
    }

    private sealed record Row(Stay Stay, Folio Folio, string RoomNumber);

    private IQueryable<Row> Query(Guid companyId) =>
        from s in _db.Stays.AsNoTracking()
        join f in _db.Folios.AsNoTracking() on s.FolioId equals f.Id
        join r in _db.Rooms.AsNoTracking() on s.RoomId equals r.Id
        where s.CompanyId == companyId
        select new Row(s, f, r.Number);

    private static RoomChargeTarget Map(Row x) => new(x.Folio.Id, x.Folio.Number, x.Stay.BranchId, x.RoomNumber, x.Stay.GuestName, x.Stay.Departure,
        x.Stay.AllowCharges, x.Stay.Status == StayStatus.InHouse && x.Folio.Status == FolioStatus.Open);
}
