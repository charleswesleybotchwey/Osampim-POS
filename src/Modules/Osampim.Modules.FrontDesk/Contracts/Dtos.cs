using Osampim.Modules.FrontDesk.Domain;

namespace Osampim.Modules.FrontDesk.Dtos;

// ---- setup ----
public sealed record RoomTypeDto(Guid Id, string Code, string Name, string? Description, string? BedType, int BaseOccupancy, int MaxAdults, int MaxChildren, int MaxOccupancy,
    IReadOnlyList<string> Amenities, int SortOrder, bool IsActive, int RoomCount, IReadOnlyList<string>? Photos = null);
public sealed record SaveRoomTypeRequest(string Code, string Name, string? Description, string? BedType, int BaseOccupancy, int MaxAdults, int MaxChildren, int MaxOccupancy,
    List<string>? Amenities, int SortOrder = 0, bool IsActive = true, List<string>? Photos = null);

public sealed record RoomBlockDto(Guid Id, Guid RoomId, BlockKind Kind, DateOnly From, DateOnly To, string Reason);
public sealed record RoomDto(Guid Id, string Number, Guid RoomTypeId, string RoomTypeName, int Floor, string? Building, string? Features, HousekeepingStatus Housekeeping,
    bool IsOccupied, bool IsActive, int SortOrder, string? Notes, RoomBlockDto? CurrentBlock);
public sealed record SaveRoomRequest(string Number, Guid RoomTypeId, int Floor, string? Building, string? Features, bool IsActive = true, int SortOrder = 0, string? Notes = null);
/// <summary>Creates rooms From..To on a floor (e.g. 101–110) with the same type.</summary>
public sealed record BulkRoomsRequest(Guid RoomTypeId, int Floor, int From, int To, string? Prefix, string? Building);
public sealed record SetHousekeepingRequest(HousekeepingStatus Status);
public sealed record SaveBlockRequest(BlockKind Kind, DateOnly From, DateOnly To, string Reason);

public sealed record RatePlanPriceDto(Guid RoomTypeId, decimal Rate, decimal? WeekendRate, decimal ExtraAdult, decimal ExtraChild);
public sealed record RateSeasonDto(Guid? Id, string Name, DateOnly From, DateOnly To, Guid? RoomTypeId, decimal AdjustPercent, decimal? FixedRate);
public sealed record RatePlanDto(Guid Id, string Code, string Name, RatePlanKind Kind, string? Description, bool PricesIncludeTax, bool IncludesBreakfast, Guid? CorporateAccountId,
    int MinNights, DateOnly? ValidFrom, DateOnly? ValidTo, decimal DepositPercent, int FreeCancellationHours, decimal CancellationFeePercent, int NoShowNights, bool IsActive, int SortOrder,
    IReadOnlyList<RatePlanPriceDto> Prices, IReadOnlyList<RateSeasonDto> Seasons, bool IsOnline = false);
public sealed record SaveRatePlanRequest(string Code, string Name, RatePlanKind Kind, string? Description, bool PricesIncludeTax, bool IncludesBreakfast, Guid? CorporateAccountId,
    int MinNights, DateOnly? ValidFrom, DateOnly? ValidTo, decimal DepositPercent, int FreeCancellationHours, decimal CancellationFeePercent, int NoShowNights, bool IsActive,
    int SortOrder, List<RatePlanPriceDto> Prices, List<RateSeasonDto>? Seasons, bool IsOnline = false);

public sealed record CorporateDto(Guid Id, string Code, string Name, string? ContactName, string? Phone, string? Email, string? Tin, string? Address, decimal CreditLimit,
    int PaymentTermsDays, Guid? DefaultRatePlanId, bool IsActive, string? Notes);
public sealed record SaveCorporateRequest(string Code, string Name, string? ContactName, string? Phone, string? Email, string? Tin, string? Address, decimal CreditLimit,
    int PaymentTermsDays, Guid? DefaultRatePlanId, bool IsActive = true, string? Notes = null);

public sealed record GuestDto(Guid Id, string FullName, string? Phone, string? Email, string? Nationality, string? IdType, string? IdNumber, string? Address,
    Guid? CorporateAccountId, bool IsVip, string? Notes, int Stays);
public sealed record SaveGuestRequest(string FullName, string? Phone, string? Email, string? Nationality, string? IdType, string? IdNumber, string? Address,
    Guid? CorporateAccountId, bool IsVip = false, string? Notes = null);

// ---- availability, quote, calendar ----
public sealed record AvailabilityDto(DateOnly From, DateOnly To, IReadOnlyList<AvailabilityTypeDto> RoomTypes);
public sealed record AvailabilityTypeDto(Guid RoomTypeId, string Code, string Name, int Rooms, IReadOnlyList<int> Available);

public sealed record QuoteRoomRequest(Guid RoomTypeId, Guid RatePlanId, DateOnly Arrival, DateOnly Departure, int Adults, int Children);
public sealed record QuoteRequest(List<QuoteRoomRequest> Rooms, Guid? ExcludeReservationId = null);
public sealed record NightDto(DateOnly Date, decimal Rate, bool IsOverride);
public sealed record QuoteRoomDto(Guid RoomTypeId, Guid RatePlanId, IReadOnlyList<NightDto> Nights, decimal Total, decimal Deposit);
public sealed record ShortageDto(Guid RoomTypeId, string RoomTypeName, DateOnly Date, int Available, int Requested);
public sealed record TaxLineDto(string Code, string Name, decimal Rate, decimal Amount);
public sealed record QuoteDto(IReadOnlyList<QuoteRoomDto> Rooms, decimal Total, IReadOnlyList<TaxLineDto> Taxes, decimal TaxTotal, decimal GrandTotal, decimal DepositRequired,
    IReadOnlyList<ShortageDto> Shortages, IReadOnlyList<string> Warnings);

public sealed record CalendarRoomDto(Guid Id, string Number, int Floor, HousekeepingStatus Housekeeping, bool IsOccupied);
public sealed record CalendarTypeDto(Guid Id, string Code, string Name, IReadOnlyList<CalendarRoomDto> Rooms, IReadOnlyList<int> Available);
public sealed record CalendarBookingDto(Guid ReservationRoomId, Guid ReservationId, string Number, ReservationStatus Status, ReservationKind Kind, string GuestName,
    Guid RoomTypeId, Guid? RoomId, DateOnly Arrival, DateOnly Departure, int Adults, int Children, decimal DepositBalance, decimal DepositRequired);
public sealed record CalendarDto(DateOnly From, int Days, IReadOnlyList<CalendarTypeDto> RoomTypes, IReadOnlyList<CalendarBookingDto> Bookings, IReadOnlyList<RoomBlockDto> Blocks);

// ---- reservations ----
public sealed record NewGuestRequest(string FullName, string? Phone, string? Email, string? Nationality);
public sealed record NightOverride(DateOnly Date, decimal Rate);
public sealed record SaveReservationRoomRequest(Guid Id, Guid RoomTypeId, Guid RatePlanId, Guid? RoomId, DateOnly Arrival, DateOnly Departure, int Adults, int Children,
    string? GuestName, List<NightOverride>? Overrides);
public sealed record SaveReservationRequest(ReservationKind Kind, BookingSource Source, Guid? GuestId, NewGuestRequest? NewGuest, Guid? CorporateAccountId, string? GroupName,
    TimeOnly? Eta, string? Notes, string? SpecialRequests, string? ExternalReference, List<SaveReservationRoomRequest> Rooms, bool Confirm = false,
    decimal? DepositRequired = null, int? Version = null);

public sealed record ReservationRoomDto(Guid Id, Guid RoomTypeId, string RoomTypeName, Guid RatePlanId, string RatePlanName, Guid? RoomId, string? RoomNumber,
    DateOnly Arrival, DateOnly Departure, int Adults, int Children, string? GuestName, bool IsCancelled, decimal Total, IReadOnlyList<NightDto> Nights);
public sealed record DepositDto(Guid Id, decimal Amount, DepositMethod Method, string? Reference, string? Note, Guid? RefundOfId, DateTimeOffset ReceivedAt, Guid? ReceivedBy, Guid? GatewayChargeId = null);
public sealed record ReservationDto(Guid Id, string Number, ReservationKind Kind, ReservationStatus Status, BookingSource Source, string? ExternalReference,
    GuestDto Guest, Guid? CorporateAccountId, string? CorporateName, string? GroupName, DateOnly Arrival, DateOnly Departure, int Nights, TimeOnly? Eta, string? Notes, string? SpecialRequests,
    decimal TotalAmount, decimal DepositRequired, decimal DepositBalance, DateTimeOffset? ConfirmedAt, DateTimeOffset? CancelledAt, string? CancelReason, decimal CancellationFee,
    DateTimeOffset? NoShowAt, decimal NoShowFee, int Version, DateTimeOffset CreatedAt, IReadOnlyList<ReservationRoomDto> Rooms, IReadOnlyList<DepositDto> Deposits);
public sealed record ReservationSummaryDto(Guid Id, string Number, ReservationKind Kind, ReservationStatus Status, BookingSource Source, string GuestName, string? GuestPhone,
    string? CorporateName, string? GroupName, DateOnly Arrival, DateOnly Departure, int Rooms, string RoomNumbers, decimal TotalAmount, decimal DepositRequired, decimal DepositBalance);

public sealed record CancelReservationRequest(string Reason, bool WaiveFee = false);
public sealed record NoShowRequest(bool WaiveFee = false, string? Note = null);
public sealed record CancellationPreviewDto(decimal Fee, bool WithinFreeWindow, DateTimeOffset FreeUntil, decimal DepositBalance, decimal Refundable);
/// <summary>GatewayChargeId: paid with a mobile-money prompt or payment link (Payments), verified with the provider — no reference is typed.</summary>
public sealed record AddDepositRequest(Guid Id, decimal Amount, DepositMethod Method, string? Reference, string? Note, Guid? GatewayChargeId = null);
/// <summary>GatewayChargeId: send the money back through the gateway to the wallet or card that paid the deposit.</summary>
public sealed record RefundDepositRequest(Guid Id, decimal Amount, DepositMethod Method, string Reason, string? Reference, Guid? GatewayChargeId = null);
public sealed record AssignRoomRequest(Guid? RoomId);
