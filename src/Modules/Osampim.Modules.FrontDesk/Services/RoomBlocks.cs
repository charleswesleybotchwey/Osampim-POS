using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>Out-of-order blocks raised by maintenance tickets.</summary>
public sealed class RoomBlocks : IRoomBlocks
{
    private readonly FrontDeskDbContext _db;
    public RoomBlocks(FrontDeskDbContext db) => _db = db;

    public async Task<IReadOnlyList<RoomRef>> RoomsAsync(Guid companyId, Guid branchId, CancellationToken ct) =>
        (await _db.Rooms.AsNoTracking().Include(r => r.RoomType).Where(r => r.CompanyId == companyId && r.BranchId == branchId && r.IsActive).ToListAsync(ct))
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Number.Length).ThenBy(r => r.Number)
            .Select(r => new RoomRef(r.Id, r.Number, r.Floor, r.RoomType?.Name ?? "", r.IsOccupied)).ToList();

    private Task<string?> ClashAsync(Guid roomId, DateOnly from, DateOnly to, CancellationToken ct) =>
        _db.ReservationRooms.AsNoTracking()
            .Where(x => x.RoomId == roomId && !x.IsCancelled && x.Arrival < to && x.Departure > from
                && (x.Reservation.Status == ReservationStatus.Tentative || x.Reservation.Status == ReservationStatus.Confirmed || x.Reservation.Status == ReservationStatus.CheckedIn))
            .Select(x => x.Reservation.Number).FirstOrDefaultAsync(ct);

    public async Task<Result<Guid>> BlockAsync(Guid companyId, Guid roomId, DateOnly from, DateOnly to, string reason, CancellationToken ct)
    {
        if (to <= from) return Error.Validation("The room must be blocked for at least a night.");
        var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Id == roomId && r.CompanyId == companyId, ct);
        if (room is null) return Error.NotFound("Room");
        if (await ClashAsync(roomId, from, to, ct) is { } number) return Error.Conflict($"Booking {number} holds room {room.Number} then; move it before blocking the room.");
        var block = new RoomBlock { CompanyId = companyId, BranchId = room.BranchId, RoomId = roomId, Kind = BlockKind.OutOfOrder, From = from, To = to, Reason = reason.Length > 256 ? reason[..256] : reason };
        block.Raise(new InventoryChanged(companyId, room.BranchId, from, to));
        _db.RoomBlocks.Add(block);
        await _db.SaveChangesAsync(ct);
        return block.Id;
    }

    public async Task<Result> ExtendAsync(Guid blockId, DateOnly to, CancellationToken ct)
    {
        var b = await _db.RoomBlocks.FirstOrDefaultAsync(x => x.Id == blockId, ct);
        if (b is null) return Result.Failure(Error.NotFound("Room block"));
        if (to <= b.From) return Result.Failure(Error.Validation("The block must end after it starts."));
        if (to > b.To && await ClashAsync(b.RoomId, b.To, to, ct) is { } number) return Result.Failure(Error.Conflict($"Booking {number} holds the room then."));
        b.Raise(new InventoryChanged(b.CompanyId, b.BranchId, to < b.To ? to : b.To, to < b.To ? b.To : to));
        b.To = to;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task ReleaseAsync(Guid blockId, DateOnly on, CancellationToken ct)
    {
        var b = await _db.RoomBlocks.FirstOrDefaultAsync(x => x.Id == blockId, ct);
        if (b is null) return;
        if (b.To > on) b.Raise(new InventoryChanged(b.CompanyId, b.BranchId, b.From >= on ? b.From : on, b.To));
        if (b.From >= on) _db.RoomBlocks.Remove(b);
        else if (b.To > on) b.To = on;
        await _db.SaveChangesAsync(ct);
    }
}
