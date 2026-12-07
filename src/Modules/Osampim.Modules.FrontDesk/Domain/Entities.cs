using Osampim.Shared.Domain;

namespace Osampim.Modules.FrontDesk.Domain;

public enum HousekeepingStatus { Clean = 1, Dirty = 2, Inspected = 3 }
public enum BlockKind { OutOfOrder = 1, OutOfService = 2 }
public enum RatePlanKind { Rack = 1, Corporate = 2, Package = 3, Promotional = 4, Group = 5 }
public enum ReservationKind { Individual = 1, Group = 2, Corporate = 3, WalkIn = 4 }
public enum ReservationStatus { Tentative = 1, Confirmed = 2, CheckedIn = 3, CheckedOut = 4, Cancelled = 5, NoShow = 6 }
public enum BookingSource { Direct = 1, Phone = 2, Email = 3, WalkIn = 4, Website = 5, BookingCom = 6, Expedia = 7, Airbnb = 8, TravelAgent = 9, Corporate = 10, Other = 99 }
public enum DepositMethod { Cash = 1, MobileMoney = 2, Card = 3, BankTransfer = 4 }

/// <summary>A sellable kind of room (Standard, Deluxe, Suite). Availability and rates are per room type.</summary>
public sealed class RoomType : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? BedType { get; set; }
    /// <summary>Guests included in the rate; extra adults/children beyond it pay the plan's supplements.</summary>
    public int BaseOccupancy { get; set; } = 2;
    public int MaxAdults { get; set; } = 2;
    public int MaxChildren { get; set; } = 1;
    public int MaxOccupancy { get; set; } = 3;
    public List<string> Amenities { get; set; } = new();
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Room : AuditableEntity, IBranchScoped
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid RoomTypeId { get; set; }
    public RoomType RoomType { get; set; } = null!;
    public string Number { get; set; } = string.Empty;
    public int Floor { get; set; }
    public string? Building { get; set; }
    public string? Features { get; set; }        // sea view, connecting, accessible…
    public HousekeepingStatus Housekeeping { get; set; } = HousekeepingStatus.Clean;
    /// <summary>Set by check-in / check-out (Sprint 2.2).</summary>
    public bool IsOccupied { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Takes a room out of inventory for a date range (To exclusive): repairs, house use.</summary>
public sealed class RoomBlock : AuditableEntity, IBranchScoped
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid RoomId { get; set; }
    public BlockKind Kind { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public string Reason { get; set; } = string.Empty;
}

/// <summary>How a stay is priced: base and weekend rate per room type, seasons, supplements, deposit and cancellation rules.</summary>
public sealed class RatePlan : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public RatePlanKind Kind { get; set; } = RatePlanKind.Rack;
    public string? Description { get; set; }
    public bool PricesIncludeTax { get; set; } = true;
    public bool IncludesBreakfast { get; set; }
    /// <summary>Corporate plans are offered only for this account.</summary>
    public Guid? CorporateAccountId { get; set; }
    public int MinNights { get; set; } = 1;
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public decimal DepositPercent { get; set; }
    /// <summary>Free cancellation until this many hours before the check-in time on the arrival day.</summary>
    public int FreeCancellationHours { get; set; } = 24;
    /// <summary>Fee as % of the first night when cancelled later than the free window.</summary>
    public decimal CancellationFeePercent { get; set; } = 100m;
    /// <summary>Nights charged for a no-show.</summary>
    public int NoShowNights { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public List<RatePlanPrice> Prices { get; set; } = new();
    public List<RateSeason> Seasons { get; set; } = new();
}

public sealed class RatePlanPrice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RatePlanId { get; set; }
    public RatePlan RatePlan { get; set; } = null!;
    public Guid RoomTypeId { get; set; }
    public decimal Rate { get; set; }
    public decimal? WeekendRate { get; set; }
    public decimal ExtraAdult { get; set; }
    public decimal ExtraChild { get; set; }
}

/// <summary>Seasonal adjustment (inclusive dates): a % change, or a fixed rate for one room type.</summary>
public sealed class RateSeason
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RatePlanId { get; set; }
    public RatePlan RatePlan { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public Guid? RoomTypeId { get; set; }
    public decimal AdjustPercent { get; set; }
    public decimal? FixedRate { get; set; }
}

public sealed class CorporateAccount : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    /// <summary>Ghana Revenue Authority TIN, printed on invoices.</summary>
    public string? Tin { get; set; }
    public string? Address { get; set; }
    public decimal CreditLimit { get; set; }
    public int PaymentTermsDays { get; set; } = 30;
    public Guid? DefaultRatePlanId { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

/// <summary>Guest profile. Moves behind a CRM contract in Phase 4 (one profile across front desk, POS and events).</summary>
public sealed class Guest : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Nationality { get; set; }
    public string? IdType { get; set; }       // Ghana Card, Passport, Driver's licence, Voter ID
    public string? IdNumber { get; set; }     // shown only to users who can check guests in
    public string? Address { get; set; }
    public Guid? CorporateAccountId { get; set; }
    public bool IsVip { get; set; }
    public string? Notes { get; set; }
}

public sealed class Reservation : AuditableEntity, IBranchScoped
{
    public Reservation() { }
    public Reservation(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public ReservationKind Kind { get; set; } = ReservationKind.Individual;
    public ReservationStatus Status { get; set; } = ReservationStatus.Tentative;
    public BookingSource Source { get; set; } = BookingSource.Direct;
    public string? ExternalReference { get; set; }
    public Guid GuestId { get; set; }
    public Guest Guest { get; set; } = null!;
    public Guid? CorporateAccountId { get; set; }
    public string? GroupName { get; set; }
    /// <summary>Earliest arrival / latest departure of the rooms (departure night not stayed).</summary>
    public DateOnly Arrival { get; set; }
    public DateOnly Departure { get; set; }
    public TimeOnly? Eta { get; set; }
    public string? Notes { get; set; }
    public string? SpecialRequests { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal DepositRequired { get; set; }
    public decimal DepositBalance { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledBy { get; set; }
    public string? CancelReason { get; set; }
    public decimal CancellationFee { get; set; }
    public DateTimeOffset? NoShowAt { get; set; }
    public decimal NoShowFee { get; set; }
    public int Version { get; set; }
    public List<ReservationRoom> Rooms { get; set; } = new();
    public List<ReservationDeposit> Deposits { get; set; } = new();
}

public sealed class ReservationRoom
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReservationId { get; set; }
    public Reservation Reservation { get; set; } = null!;
    public Guid RoomTypeId { get; set; }
    public Guid? RoomId { get; set; }
    public Guid RatePlanId { get; set; }
    public DateOnly Arrival { get; set; }
    public DateOnly Departure { get; set; }
    public int Adults { get; set; } = 1;
    public int Children { get; set; }
    public string? GuestName { get; set; }
    public bool IsCancelled { get; set; }
    public decimal Total { get; set; }
    public List<ReservationNight> Nights { get; set; } = new();
}

public sealed class ReservationNight
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReservationRoomId { get; set; }
    public ReservationRoom ReservationRoom { get; set; } = null!;
    public DateOnly Date { get; set; }
    public decimal Rate { get; set; }
    /// <summary>Price typed in by staff instead of the plan's rate (needs frontdesk.rates.manage).</summary>
    public bool IsOverride { get; set; }
}

/// <summary>Money received against a booking. A refund is a negative row pointing at the original (rows are never edited).</summary>
public sealed class ReservationDeposit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReservationId { get; set; }
    public Reservation Reservation { get; set; } = null!;
    public decimal Amount { get; set; }
    public DepositMethod Method { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public Guid? RefundOfId { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public Guid? ReceivedBy { get; set; }
}
