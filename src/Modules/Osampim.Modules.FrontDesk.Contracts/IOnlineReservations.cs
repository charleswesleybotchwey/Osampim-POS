using Osampim.Shared.Domain;
using Osampim.Shared.Results;

namespace Osampim.Modules.FrontDesk.Contracts;

// ---------- what the public booking site and channel managers may see ----------

/// <summary>A room type as shown on the booking site.</summary>
public sealed record OnlineRoomType(Guid Id, string Code, string Name, string? Description, string? BedType, int BaseOccupancy, int MaxAdults, int MaxChildren, int MaxOccupancy,
    IReadOnlyList<string> Amenities, IReadOnlyList<string> Photos);

/// <summary>A rate plan marked "sell online" (never a corporate plan).</summary>
public sealed record OnlineRatePlan(Guid Id, string Code, string Name, string? Description, bool IncludesBreakfast, bool PricesIncludeTax, int MinNights,
    decimal DepositPercent, int FreeCancellationHours, decimal CancellationFeePercent);

public sealed record OnlineNight(DateOnly Date, decimal Rate);

/// <summary>One room of a type on a plan for the searched stay: price per night, taxes, deposit and how many such rooms are free every night.</summary>
public sealed record OnlineOffer(Guid RoomTypeId, Guid RatePlanId, int Available, IReadOnlyList<OnlineNight> Nights, decimal Total, decimal TaxTotal, decimal GrandTotal, decimal Deposit);

public sealed record OnlineSearch(DateOnly Arrival, DateOnly Departure, int Adults, int Children);
public sealed record OnlineSearchResult(DateOnly Arrival, DateOnly Departure, int Nights, IReadOnlyList<OnlineRoomType> RoomTypes, IReadOnlyList<OnlineRatePlan> Plans,
    IReadOnlyList<OnlineOffer> Offers, IReadOnlyList<string> Notices);

public sealed record OnlineGuest(string FullName, string? Phone, string? Email, string? Nationality);
public sealed record OnlineRoomRequest(Guid RoomTypeId, Guid RatePlanId, int Adults, int Children);

/// <summary>A booking from the public site. Rooms share the stay dates. Only online plans are accepted.</summary>
public sealed record OnlineBookingRequest(Guid ReservationId, DateOnly Arrival, DateOnly Departure, IReadOnlyList<OnlineRoomRequest> Rooms, OnlineGuest Guest,
    string? SpecialRequests, TimeOnly? Eta);

public sealed record OnlineBookingResult(Guid ReservationId, string Number, string Status, decimal Total, decimal TaxTotal, decimal GrandTotal, decimal DepositRequired,
    DateTimeOffset FreeCancellationUntil, Guid GuestId);

public sealed record OnlineBookingRoomView(string RoomType, string RatePlan, bool IncludesBreakfast, int Adults, int Children, decimal Total);
/// <summary>What a guest sees about their own booking (by the private link).</summary>
public sealed record OnlineBookingView(Guid ReservationId, string Number, string Status, string GuestName, DateOnly Arrival, DateOnly Departure, int Nights, TimeOnly? Eta,
    string? SpecialRequests, IReadOnlyList<OnlineBookingRoomView> Rooms, decimal Total, decimal DepositRequired, decimal DepositPaid, DateTimeOffset FreeCancellationUntil,
    decimal CancellationFeeNow, bool CanCancel, string? CancelReason);

// ---------- channel manager ----------

/// <summary>Enough about a booking to tell a channel manager it changed.</summary>
public sealed record OnlineReservationRef(Guid ReservationId, string Number, string Status, string Source, string? ExternalReference, DateOnly Arrival, DateOnly Departure);

public sealed record AriRate(Guid RatePlanId, IReadOnlyList<decimal> Rates);
public sealed record AriRoomType(Guid RoomTypeId, string Code, string Name, int Rooms, IReadOnlyList<int> Available, IReadOnlyList<AriRate> Rates);
/// <summary>Availability, rates and inventory for each night From..To-1 (rates for the room type's base occupancy, online plans only).</summary>
public sealed record AriSnapshot(DateOnly From, DateOnly To, IReadOnlyList<AriRoomType> RoomTypes, IReadOnlyList<OnlineRatePlan> Plans);

/// <summary>A room on a booking made on an OTA. <c>Amount</c> is what the channel sold the room for (whole stay); null prices it from the plan.</summary>
public sealed record ChannelRoom(Guid RoomTypeId, Guid RatePlanId, DateOnly Arrival, DateOnly Departure, int Adults, int Children, decimal? Amount, string? GuestName);

/// <summary>A new or modified OTA booking. <c>Source</c> is a booking source name (BookingCom, Expedia, Airbnb, TravelAgent, Other).</summary>
public sealed record ChannelBooking(Guid CompanyId, Guid BranchId, string Source, string ExternalReference, OnlineGuest Guest, IReadOnlyList<ChannelRoom> Rooms, string? Notes,
    decimal? DepositPaid);

public sealed record ChannelBookingResult(Guid ReservationId, string Number, string Status, bool Created, IReadOnlyList<string> Warnings);

/// <summary>
/// The front desk as seen from the booking site and the channel manager. Every call names the company and branch, because these callers have no
/// signed-in user; nothing here can change rates or reach guest records beyond the booking concerned.
/// </summary>
public interface IOnlineReservations
{
    Task<IReadOnlyList<OnlineRoomType>> RoomTypesAsync(Guid companyId, CancellationToken ct);
    /// <summary>Active rate plans marked to sell online.</summary>
    Task<IReadOnlyList<OnlineRatePlan>> RatePlansAsync(Guid companyId, CancellationToken ct);
    Task<Result<OnlineSearchResult>> SearchAsync(Guid companyId, Guid branchId, OnlineSearch search, CancellationToken ct);
    Task<Result<OnlineBookingResult>> BookAsync(Guid companyId, Guid branchId, OnlineBookingRequest request, CancellationToken ct);
    Task<OnlineBookingView?> ViewAsync(Guid companyId, Guid reservationId, CancellationToken ct);
    Task<OnlineReservationRef?> RefAsync(Guid companyId, Guid reservationId, CancellationToken ct);
    /// <summary>Cancels on the guest's request, only inside the free-cancellation window.</summary>
    Task<Result<OnlineBookingView>> CancelByGuestAsync(Guid companyId, Guid reservationId, string? reason, CancellationToken ct);
    /// <summary>Cancels a still-tentative booking whose deposit did not arrive in time. False when it was paid, confirmed or already changed.</summary>
    Task<bool> ExpireUnpaidAsync(Guid companyId, Guid reservationId, string reason, CancellationToken ct);
    /// <summary>Records a deposit the guest paid online once the gateway verified it (idempotent per charge); confirms a tentative booking when enough.</summary>
    Task<Result<OnlineBookingView>> AddGatewayDepositAsync(Guid companyId, Guid branchId, Guid reservationId, Guid chargeId, CancellationToken ct);

    Task<Result<AriSnapshot>> AriAsync(Guid companyId, Guid branchId, DateOnly from, DateOnly to, CancellationToken ct);
    /// <summary>Creates the booking, or brings an existing one with the same source and reference up to date. OTA bookings are never refused for lack of rooms: they are flagged.</summary>
    Task<Result<ChannelBookingResult>> UpsertChannelBookingAsync(ChannelBooking booking, CancellationToken ct);
    Task<Result<ChannelBookingResult>> CancelChannelBookingAsync(Guid companyId, Guid branchId, string source, string externalReference, string? reason, CancellationToken ct);
}

// ---------- events for the booking site and channel push ----------

/// <summary>A reservation was created, changed or changed status.</summary>
public sealed record ReservationChanged(Guid CompanyId, Guid BranchId, Guid ReservationId, string Number, string Status, string Source, string? ExternalReference,
    DateOnly Arrival, DateOnly Departure, decimal DepositRequired, decimal DepositBalance) : DomainEvent;

/// <summary>
/// Rooms free to sell or online rates may have changed for the nights From..To-1 (bookings, blocks, early departures, rate plans).
/// A null branch means every branch of the company (rate plans are company-wide).
/// </summary>
public sealed record InventoryChanged(Guid CompanyId, Guid? BranchId, DateOnly From, DateOnly To) : DomainEvent;
