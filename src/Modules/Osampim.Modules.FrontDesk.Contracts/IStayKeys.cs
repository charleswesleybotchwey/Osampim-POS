using Osampim.Shared.Domain;

namespace Osampim.Modules.FrontDesk.Contracts;

/// <summary>What a room key needs to know about a stay: the room, the guest and until when. CheckOutTime is the property's usual check-out time.</summary>
public sealed record StayKeyInfo(Guid StayId, Guid ReservationId, string ReservationNumber, Guid BranchId, Guid RoomId, string RoomNumber, string GuestName,
    DateOnly Arrival, DateOnly Departure, TimeOnly CheckOutTime, bool InHouse);

/// <summary>Sprint 5.3 — stays for room key cards (FrontDesk implements it).</summary>
public interface IStayKeys
{
    Task<StayKeyInfo?> FindAsync(Guid companyId, Guid stayId, CancellationToken ct);
    Task<IReadOnlyList<StayKeyInfo>> InHouseAsync(Guid companyId, Guid branchId, CancellationToken ct);
}

/// <summary>A guest left a room: checked out (Reason "check-out") or moved to another room (Reason "room move"). Keys to the room stop working for them.</summary>
public sealed record StayRoomReleased(Guid CompanyId, Guid BranchId, Guid StayId, Guid RoomId, string RoomNumber, string GuestName, string Reason) : DomainEvent;
