using Osampim.Shared.Domain;

namespace Osampim.Modules.Events.Domain;

public enum EventKind { Wedding = 1, Conference = 2, Party = 3, Meeting = 4, Funeral = 5, Outdoor = 6, Other = 7 }
public enum EventStatus { Enquiry = 1, Quoted = 2, Confirmed = 3, Invoiced = 4, Cancelled = 5 }
public enum LineCategory { Venue = 1, Catering = 2, Beverage = 3, Equipment = 4, Decor = 5, Staff = 6, Accommodation = 7, Other = 8 }

/// <summary>A hall, garden, conference or meeting room that can be booked.</summary>
public sealed class Venue : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int CapacitySeated { get; set; }
    public int CapacityStanding { get; set; }
    public decimal HourlyRate { get; set; }
    public decimal HalfDayRate { get; set; }
    public decimal FullDayRate { get; set; }
    /// <summary>Set-up and clear-down time kept free around every booking.</summary>
    public int BufferMinutes { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

/// <summary>A ready-made offer (wedding, conference day…): items priced per guest or as a fixed amount.</summary>
public sealed class Package : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public EventKind Kind { get; set; }
    public string? Description { get; set; }
    public int MinimumGuests { get; set; }
    public bool IsActive { get; set; } = true;
    public List<PackageItem> Items { get; set; } = new();
}

public sealed class PackageItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PackageId { get; set; }
    public Package Package { get; set; } = null!;
    public LineCategory Category { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public bool PerGuest { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>An event booking from enquiry to quotation, confirmation (contract), final invoice and payment.</summary>
public sealed class Event : Entity
{
    public Event() { }
    public Event(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public EventKind Kind { get; set; }
    public EventStatus Status { get; set; } = EventStatus.Enquiry;
    public string ClientName { get; set; } = string.Empty;
    public string? ClientPhone { get; set; }
    public string? ClientEmail { get; set; }
    public string? ClientCompany { get; set; }
    public string? ClientTin { get; set; }
    /// <summary>The client's guest profile (CRM, Sprint 4.1): the event counts toward their visits, spend and points.</summary>
    public Guid? GuestId { get; set; }
    public int Guests { get; set; }
    public int? FinalGuests { get; set; }
    public Guid? PackageId { get; set; }
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }
    public string? Notes { get; set; }
    public bool PricesIncludeTax { get; set; }
    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal Total { get; set; }
    public decimal Paid { get; set; }
    public decimal Costs { get; set; }
    public DateOnly? QuoteValidUntil { get; set; }
    public DateTimeOffset? QuotedAt { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public string? InvoiceNumber { get; set; }
    public DateTimeOffset? InvoicedAt { get; set; }
    public Guid? InvoiceJournalId { get; set; }
    public string? CancelledReason { get; set; }
    public decimal CancellationFee { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public List<EventVenue> Venues { get; set; } = new();
    public List<EventLine> Lines { get; set; } = new();
    public List<EventStaff> Staff { get; set; } = new();
    public List<EventInstalment> Instalments { get; set; } = new();
}

public sealed class EventVenue
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;
    public Guid VenueId { get; set; }
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }
    public string? Layout { get; set; }
}

public sealed class EventLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;
    public LineCategory Category { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public bool PerGuest { get; set; }
    public decimal Amount { get; set; }
    public int SortOrder { get; set; }
}

public sealed class EventStaff
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public Guid? UserId { get; set; }
    public decimal Hours { get; set; }
    public decimal Cost { get; set; }
}

public sealed class EventInstalment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EventId { get; set; }
    public Event Event { get; set; } = null!;
    public string Label { get; set; } = string.Empty;
    public DateOnly DueDate { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>Money received (deposit, instalment, balance) or refunded (negative).</summary>
public sealed class EventPayment : Entity
{
    public EventPayment() { }
    public EventPayment(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid EventId { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public Guid AccountId { get; set; }
    public string? Reference { get; set; }
    /// <summary>Deposit (before the invoice), Payment (against the invoice), Refund.</summary>
    public string Kind { get; set; } = string.Empty;
    public Guid? JournalId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string RecordedByName { get; set; } = string.Empty;
    /// <summary>Paid (or refunded) through the payment gateway and verified with it; AccountId is then empty and the money sits in gateway clearing.</summary>
    public Guid? GatewayChargeId { get; set; }
}

/// <summary>A cost of running the event (hired chairs, extra staff, food cost…), for its profitability.</summary>
public sealed class EventExpense : Entity
{
    public EventExpense() { }
    public EventExpense(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid EventId { get; set; }
    public DateOnly Date { get; set; }
    public LineCategory Category { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? JournalId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string RecordedByName { get; set; } = string.Empty;
}
