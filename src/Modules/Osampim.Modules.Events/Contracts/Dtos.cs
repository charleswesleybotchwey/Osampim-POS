using Osampim.Modules.Events.Domain;

namespace Osampim.Modules.Events.Dtos;

public sealed record EventSettingsDto(decimal DepositPercent, int QuoteValidDays, bool PricesIncludeTax, int BalanceDueDays, IReadOnlyList<TaxInfo> Taxes);
public sealed record TaxInfo(string Code, string Name, decimal Rate);

public sealed record VenueDto(Guid Id, string Code, string Name, int CapacitySeated, int CapacityStanding, decimal HourlyRate, decimal HalfDayRate, decimal FullDayRate, int BufferMinutes, bool IsActive, string? Notes);
public sealed record SaveVenueRequest(string Code, string Name, int CapacitySeated, int CapacityStanding, decimal HourlyRate, decimal HalfDayRate, decimal FullDayRate, int BufferMinutes, bool IsActive, string? Notes);

public sealed record PackageItemDto(LineCategory Category, string Description, decimal Qty, decimal UnitPrice, bool PerGuest);
public sealed record PackageDto(Guid Id, string Name, EventKind Kind, string? Description, int MinimumGuests, bool IsActive, decimal PricePerGuest, decimal FixedPrice, IReadOnlyList<PackageItemDto> Items);
public sealed record SavePackageRequest(string Name, EventKind Kind, string? Description, int MinimumGuests, bool IsActive, IReadOnlyList<PackageItemDto> Items);

public sealed record EventVenueDto(Guid Id, Guid VenueId, string Venue, DateTimeOffset StartAt, DateTimeOffset EndAt, string? Layout);
public sealed record EventLineDto(Guid Id, LineCategory Category, string Description, decimal Qty, decimal UnitPrice, bool PerGuest, decimal Amount);
public sealed record EventStaffDto(Guid Id, string Name, string Role, Guid? UserId, decimal Hours, decimal Cost);
public sealed record InstalmentDto(Guid Id, string Label, DateOnly DueDate, decimal Amount, decimal PaidTowards, bool Overdue);
public sealed record PaymentDto(Guid Id, string Number, DateOnly Date, decimal Amount, Guid AccountId, string? Reference, string Kind, string RecordedByName, Guid? GatewayChargeId = null);
public sealed record ExpenseDto(Guid Id, DateOnly Date, LineCategory Category, string Description, decimal Amount, bool Posted, string RecordedByName);
public sealed record TaxLineDto(string Code, string Name, decimal Rate, decimal Amount);
public sealed record ProfitDto(decimal Revenue, decimal Expenses, decimal StaffCost, decimal Profit, decimal? MarginPercent, decimal PerGuestRevenue, IReadOnlyList<CategoryProfit> ByCategory);
public sealed record CategoryProfit(LineCategory Category, decimal Revenue, decimal Cost);

public sealed record EventSummaryDto(Guid Id, string Number, string Title, EventKind Kind, EventStatus Status, string ClientName, string? ClientCompany, int Guests, DateTimeOffset StartAt, DateTimeOffset EndAt,
    IReadOnlyList<string> Venues, decimal Total, decimal Paid, decimal Balance, decimal DepositRequired, bool DepositMet, decimal Overdue, string? InvoiceNumber);
public sealed record EventDto(EventSummaryDto Summary, string? ClientPhone, string? ClientEmail, string? ClientTin, int? FinalGuests, Guid? PackageId, string? Notes, bool PricesIncludeTax,
    decimal Subtotal, decimal Discount, decimal Net, IReadOnlyList<TaxLineDto> Taxes, decimal TaxTotal, DateOnly? QuoteValidUntil, DateTimeOffset? QuotedAt, DateTimeOffset? ConfirmedAt,
    DateTimeOffset? InvoicedAt, string? CancelledReason, decimal CancellationFee, string CreatedByName, IReadOnlyList<EventVenueDto> VenueBookings, IReadOnlyList<EventLineDto> Lines,
    IReadOnlyList<EventStaffDto> Staff, IReadOnlyList<InstalmentDto> Instalments, IReadOnlyList<PaymentDto> Payments, IReadOnlyList<ExpenseDto> Expenses, ProfitDto Profit, Guid? GuestId = null);

public sealed record VenueBookingRequest(Guid VenueId, DateTimeOffset StartAt, DateTimeOffset EndAt, string? Layout);
public sealed record LineRequest(LineCategory Category, string Description, decimal Qty, decimal UnitPrice, bool PerGuest);
public sealed record StaffRequest(string Name, string Role, Guid? UserId, decimal Hours, decimal Cost);
public sealed record InstalmentRequest(string Label, DateOnly DueDate, decimal Amount);
public sealed record SaveEventRequest(Guid Id, string Title, EventKind Kind, string ClientName, string? ClientPhone, string? ClientEmail, string? ClientCompany, string? ClientTin, int Guests,
    DateTimeOffset StartAt, DateTimeOffset EndAt, string? Notes, Guid? PackageId, decimal Discount, IReadOnlyList<VenueBookingRequest> Venues, IReadOnlyList<LineRequest>? Lines,
    IReadOnlyList<StaffRequest>? Staff, IReadOnlyList<InstalmentRequest>? Instalments, Guid? GuestId = null);
/// <summary>GatewayChargeId: money in through the payment gateway (verified; AccountId not needed), or for a refund the gateway payment to send it back through.</summary>
public sealed record PaymentRequest(Guid Id, decimal Amount, Guid AccountId, DateOnly? Date, string? Reference, Guid? GatewayChargeId = null);
public sealed record ExpenseRequest(Guid Id, DateOnly Date, LineCategory Category, string Description, decimal Amount, Guid? PaidFromAccountId);
public sealed record InvoiceRequest(int? FinalGuests);
public sealed record CancelRequest(string Reason, decimal Fee);
public sealed record CalendarEntryDto(Guid EventId, string Number, string Title, EventStatus Status, Guid VenueId, string Venue, DateTimeOffset StartAt, DateTimeOffset EndAt, int Guests, string ClientName);
public sealed record AvailabilityDto(Guid VenueId, string Venue, bool Free, string? ClashWith, decimal SuggestedCharge, int CapacitySeated, int CapacityStanding);
public sealed record EventsDashboardDto(int Enquiries, int Quoted, int Confirmed, int ThisMonth, decimal PipelineValue, decimal DepositsHeld, decimal Receivable, decimal OverdueInstalments,
    IReadOnlyList<EventSummaryDto> Upcoming, IReadOnlyList<EventSummaryDto> NeedAction);
