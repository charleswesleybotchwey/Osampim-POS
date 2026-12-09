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
    /// <summary>Picture addresses shown on the booking site (the first is the cover).</summary>
    public List<string> Photos { get; set; } = new();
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
    /// <summary>Guest asked not to be disturbed (Sprint 2.5): housekeeping skips the room.</summary>
    public bool DoNotDisturb { get; set; }
    public DateTimeOffset? DndSince { get; set; }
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
    /// <summary>Offered on the booking site and to connected channel managers.</summary>
    public bool IsOnline { get; set; }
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
    /// <summary>Part of the deposit moved to the guest folio at check-in (no longer refundable from the booking).</summary>
    public decimal DepositApplied { get; set; }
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
    /// <summary>The gateway charge (Payments) that paid this deposit or that the refund went back through.</summary>
    public Guid? GatewayChargeId { get; set; }
}

// ======================= Sprint 2.2: front office =======================

public enum StayStatus { InHouse = 1, CheckedOut = 2 }
public enum FolioStatus { Open = 1, Closed = 2 }
public enum PostingKind { Room = 1, Tax = 2, Extra = 3, Pos = 4, Deposit = 5, Payment = 6, Refund = 7, Adjustment = 8, Transfer = 9, Fee = 10, CityLedger = 11 }
public enum InvoiceStatus { Open = 1, PartPaid = 2, Paid = 3, Void = 4 }

/// <summary>A room actually occupied: created at check-in from a booked room, closed at check-out.</summary>
public sealed class Stay : AuditableEntity, IBranchScoped
{
    public Stay() { }
    public Stay(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ReservationId { get; set; }
    public Guid ReservationRoomId { get; set; }
    public Guid RoomId { get; set; }
    public Guid GuestId { get; set; }
    public string GuestName { get; set; } = string.Empty;
    public DateOnly Arrival { get; set; }
    /// <summary>Planned departure; moves with extensions and early departures.</summary>
    public DateOnly Departure { get; set; }
    public DateTimeOffset CheckedInAt { get; set; }
    public Guid? CheckedInBy { get; set; }
    public DateTimeOffset? CheckedOutAt { get; set; }
    public Guid? CheckedOutBy { get; set; }
    public StayStatus Status { get; set; } = StayStatus.InHouse;
    public int Adults { get; set; }
    public int Children { get; set; }
    /// <summary>Whether outlets may charge bills to this room.</summary>
    public bool AllowCharges { get; set; } = true;
    public Guid FolioId { get; set; }
    /// <summary>The guest's private link to their stay page (Sprint 4.4); made at check-in, replaced to retire a shared link.</summary>
    public string? PortalToken { get; set; }
}

/// <summary>A guest or company bill. Postings are append-only; a correction is a new posting that points at the one it reverses.</summary>
public sealed class Folio : AuditableEntity, IBranchScoped
{
    public Folio() { }
    public Folio(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Guid? ReservationId { get; set; }
    public Guid? StayId { get; set; }
    public Guid? GuestId { get; set; }
    public Guid? CorporateAccountId { get; set; }
    public FolioStatus Status { get; set; } = FolioStatus.Open;
    public DateTimeOffset? ClosedAt { get; set; }
    /// <summary>Σ postings (charges positive, payments and credits negative), kept with every posting.</summary>
    public decimal Balance { get; set; }
    public List<FolioPosting> Postings { get; set; } = new();
}

public sealed class FolioPosting
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FolioId { get; set; }
    public Folio Folio { get; set; } = null!;
    public DateOnly BusinessDate { get; set; }
    public PostingKind Kind { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Quantity { get; set; } = 1m;
    public decimal Amount { get; set; }
    /// <summary>Tax contained in (inclusive) or added by this line; reporting only.</summary>
    public decimal TaxAmount { get; set; }
    public DepositMethod? Method { get; set; }
    public string? Reference { get; set; }
    /// <summary>room (ReservationRoom + SourceDate), pos (sales payment), deposit (reservation), invoice…</summary>
    public string? SourceType { get; set; }
    public Guid? SourceId { get; set; }
    public DateOnly? SourceDate { get; set; }
    public Guid? ReversalOfId { get; set; }
    public Guid? TransferFolioId { get; set; }
    public DateTimeOffset PostedAt { get; set; }
    public Guid? PostedBy { get; set; }
    public string? Note { get; set; }
    /// <summary>The gateway charge (Payments) behind a payment or refund on the folio.</summary>
    public Guid? GatewayChargeId { get; set; }
}

public sealed class RoomMove
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid StayId { get; set; }
    public Guid FromRoomId { get; set; }
    public Guid ToRoomId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTimeOffset MovedAt { get; set; }
    public Guid? MovedBy { get; set; }
}

/// <summary>The open business date of a branch. The night audit posts room charges for it and moves it on.</summary>
public sealed class BusinessDay
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BranchId { get; set; }
    public DateOnly Date { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class NightAudit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public DateTimeOffset RunAt { get; set; }
    public Guid? RunBy { get; set; }
    public string? RunByName { get; set; }
    public int RoomsAvailable { get; set; }
    public int RoomsSold { get; set; }
    public decimal RoomRevenue { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal OtherRevenue { get; set; }
    public decimal Payments { get; set; }
    public int Arrivals { get; set; }
    public int Departures { get; set; }
    public int NoShows { get; set; }
    /// <summary>The full audit pack (JSON of NightAuditReportDto).</summary>
    public string Report { get; set; } = "{}";
}

/// <summary>A city-ledger invoice to a corporate account, raised when a folio is billed to the company at check-out.</summary>
public sealed class CorporateInvoice : AuditableEntity, IBranchScoped
{
    public CorporateInvoice() { }
    public CorporateInvoice(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid CorporateAccountId { get; set; }
    public DateOnly IssueDate { get; set; }
    public DateOnly DueDate { get; set; }
    public decimal Total { get; set; }
    public decimal AmountPaid { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Open;
    public string? Notes { get; set; }
    public List<CorporateInvoiceLine> Lines { get; set; } = new();
    public List<InvoicePayment> Payments { get; set; } = new();
}

public sealed class CorporateInvoiceLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid InvoiceId { get; set; }
    public CorporateInvoice Invoice { get; set; } = null!;
    public Guid? FolioId { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
}

public sealed class InvoicePayment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid InvoiceId { get; set; }
    public CorporateInvoice Invoice { get; set; } = null!;
    public decimal Amount { get; set; }
    public DepositMethod Method { get; set; }
    public string? Reference { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public Guid? ReceivedBy { get; set; }
    /// <summary>Paid through the payment gateway and verified with it.</summary>
    public Guid? GatewayChargeId { get; set; }
}

// ---- Sprint 5.6: day use (short stays sold by the hour) ----

/// <summary>A short stay on sale: "3 hours", "Day rest (6 hours)". RoomTypeId null = any room type. The price includes taxes.</summary>
public sealed class DayUsePackage : AuditableEntity, IBranchScoped
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Hours { get; set; }
    public decimal Price { get; set; }
    public Guid? RoomTypeId { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>A room let for some hours, paid at the desk when it starts. No booking and no folio; the room is occupied until it is ended.</summary>
public sealed class DayUseStay : Entity, IBranchScoped
{
    public DayUseStay() { }
    public DayUseStay(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid RoomId { get; set; }
    public string RoomNumber { get; set; } = string.Empty;
    public string PackageName { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? IdNumber { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset DueAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string? EndedByName { get; set; }
    public decimal Total { get; set; }
    public string SoldByName { get; set; } = string.Empty;
    public DateTimeOffset? VoidedAt { get; set; }
    public string? VoidReason { get; set; }
    public string? Note { get; set; }
    public List<DayUseCharge> Charges { get; set; } = new();
}

/// <summary>Money taken for a day use: the package at the start, and each extension. BusinessDate puts it in that day's ledger.</summary>
public sealed class DayUseCharge
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid StayId { get; set; }
    public DayUseStay Stay { get; set; } = null!;
    public Guid BranchId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public string Description { get; set; } = string.Empty;
    public int Hours { get; set; }
    public decimal Amount { get; set; }
    public decimal TaxAmount { get; set; }
    public DepositMethod Method { get; set; }
    public string? Reference { get; set; }
    public DateTimeOffset At { get; set; }
    public Guid? ByUserId { get; set; }
}
