namespace Osampim.Modules.FrontDesk.Contracts;

public sealed record RoomRef(Guid Id, string Number, int Floor, string RoomType, bool IsOccupied);

/// <summary>Lets maintenance take a room out of order while it is repaired (FrontDesk implements it).</summary>
public interface IRoomBlocks
{
    Task<IReadOnlyList<RoomRef>> RoomsAsync(Guid companyId, Guid branchId, CancellationToken ct);
    /// <summary>Blocks the room out of order from <paramref name="from"/> up to (not including) <paramref name="to"/>. Fails if a booking holds the room then.</summary>
    Task<Osampim.Shared.Results.Result<Guid>> BlockAsync(Guid companyId, Guid roomId, DateOnly from, DateOnly to, string reason, CancellationToken ct);
    /// <summary>Moves the end of the block (extending it checks bookings again).</summary>
    Task<Osampim.Shared.Results.Result> ExtendAsync(Guid blockId, DateOnly to, CancellationToken ct);
    /// <summary>Gives the room back from <paramref name="on"/>: the block ends that day (or is removed if it had not started).</summary>
    Task ReleaseAsync(Guid blockId, DateOnly on, CancellationToken ct);
}
