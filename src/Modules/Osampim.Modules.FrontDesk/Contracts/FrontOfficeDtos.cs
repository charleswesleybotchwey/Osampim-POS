using Osampim.Modules.FrontDesk.Domain;

namespace Osampim.Modules.FrontDesk.Dtos;

public sealed record CheckInRoomRequest(Guid ReservationRoomId, Guid RoomId);
public sealed record CheckInRequest(List<CheckInRoomRequest> Rooms, string? IdType, string? IdNumber, string? Nationality, string? Phone, bool AllowCharges = true);

public sealed record PostingDto(Guid Id, DateOnly BusinessDate, PostingKind Kind, string Description, decimal Quantity, decimal Amount, decimal TaxAmount, DepositMethod? Method,
    string? Reference, string? SourceType, Guid? SourceId, DateOnly? SourceDate, Guid? ReversalOfId, bool IsReversed, Guid? TransferFolioId, DateTimeOffset PostedAt, string? PostedByName, string? Note, Guid? GatewayChargeId = null);
public sealed record FolioDto(Guid Id, string Number, string Name, FolioStatus Status, Guid? ReservationId, string? ReservationNumber, Guid? StayId, Guid? GuestId,
    Guid? CorporateAccountId, string? CorporateName, decimal Charges, decimal Credits, decimal Balance, DateTimeOffset? ClosedAt, IReadOnlyList<PostingDto> Postings);
public sealed record StayDto(Guid Id, Guid ReservationId, string ReservationNumber, Guid ReservationRoomId, Guid RoomId, string RoomNumber, string RoomTypeName, Guid GuestId, string GuestName,
    DateOnly Arrival, DateOnly Departure, int Adults, int Children, StayStatus Status, DateTimeOffset CheckedInAt, DateTimeOffset? CheckedOutAt, bool AllowCharges,
    Guid FolioId, string FolioNumber, decimal Balance, Guid? CorporateAccountId, string? CorporateName, bool IsVip);

public sealed record PostChargeRequest(Guid Id, PostingKind Kind, string Description, decimal Quantity, decimal UnitPrice, bool TaxInclusive = true, string? Reference = null);
/// <summary>GatewayChargeId: a payment through the gateway (verified with the provider), or for a refund the gateway payment to send money back through.</summary>
public sealed record FolioPaymentRequest(Guid Id, decimal Amount, DepositMethod Method, string? Reference, string? Note, Guid? GatewayChargeId = null);
public sealed record ReversePostingRequest(Guid Id, string Reason);
public sealed record AdjustmentRequest(Guid Id, decimal Amount, string Reason);
public sealed record TransferRequest(Guid Id, Guid TargetFolioId, decimal Amount, string Reason);
public sealed record MoveRoomRequest(Guid RoomId, string Reason);
public sealed record ChangeDepartureRequest(DateOnly Departure);
public sealed record CheckOutRequest(bool BillToCompany = false, string? Note = null);
public sealed record SetChargesRequest(bool AllowCharges);

public sealed record BusinessDateDto(DateOnly Date, DateOnly Today, bool AuditDue);
public sealed record AuditPreviewDto(DateOnly BusinessDate, bool CanRun, string? Blocker, int InHouse, int RoomsToPost, int PendingArrivals, int Overstays, int DueDepartures,
    bool AutoNoShow, IReadOnlyList<string> Warnings);
public sealed record AuditLineDto(string Label, string? Detail, decimal Amount);
public sealed record AuditRoomDto(string RoomNumber, string GuestName, string ReservationNumber, decimal Rate, decimal Balance);
public sealed record NightAuditReportDto(DateOnly BusinessDate, DateTimeOffset RunAt, string? RunBy, int RoomsAvailable, int RoomsSold, decimal Occupancy, decimal Adr, decimal RevPar,
    decimal RoomRevenue, decimal TaxTotal, decimal OtherRevenue, decimal Payments, int Arrivals, int Departures, int NoShows, int OutOfOrder,
    IReadOnlyList<AuditLineDto> RevenueByKind, IReadOnlyList<AuditLineDto> PaymentsByMethod, IReadOnlyList<AuditRoomDto> InHouse, IReadOnlyList<string> NoShowBookings,
    IReadOnlyList<string> Notes);
public sealed record NightAuditSummaryDto(Guid Id, DateOnly BusinessDate, DateTimeOffset RunAt, string? RunBy, int RoomsSold, int RoomsAvailable, decimal RoomRevenue, decimal OtherRevenue, decimal Payments);

public sealed record InvoiceLineDto(Guid Id, Guid? FolioId, string Description, decimal Amount);
public sealed record InvoicePaymentDto(Guid Id, decimal Amount, DepositMethod Method, string? Reference, DateTimeOffset ReceivedAt, Guid? GatewayChargeId = null);
public sealed record InvoiceDto(Guid Id, string Number, Guid CorporateAccountId, string CorporateName, string? CorporateTin, string? CorporateAddress, DateOnly IssueDate, DateOnly DueDate,
    decimal Total, decimal AmountPaid, decimal Balance, InvoiceStatus Status, string? Notes, bool IsOverdue, IReadOnlyList<InvoiceLineDto> Lines, IReadOnlyList<InvoicePaymentDto> Payments);
/// <summary>GatewayChargeId: paid through the payment gateway (verified with the provider; no reference typed).</summary>
public sealed record InvoicePaymentRequest(Guid Id, decimal Amount, DepositMethod Method, string? Reference, Guid? GatewayChargeId = null);
public sealed record CorporateBalanceDto(Guid CorporateAccountId, string Name, decimal CreditLimit, decimal Outstanding, decimal Overdue, int OpenInvoices);

public sealed record CashierLineDto(string User, DepositMethod Method, string Kind, int Count, decimal Amount);
public sealed record CashierReportDto(DateOnly From, DateOnly To, IReadOnlyList<CashierLineDto> Lines, decimal Total);
public sealed record VoidInvoiceRequest(string Reason);

// ---------- guest stay page (Sprint 4.4) ----------
public sealed record StayRequestDto(Guid Id, Guid StayId, string RoomNumber, string GuestName, string Kind, string Label, string? Details, DateTimeOffset? RequestedFor, string Status,
    string? Response, Guid? HousekeepingTaskId, DateTimeOffset CreatedAt, DateTimeOffset? HandledAt, string? HandledByName);
/// <summary>Status: InProgress, Done or Declined (a decline needs the response shown to the guest).</summary>
public sealed record UpdateStayRequest(string Status, string? Response);
/// <summary>Path works on this server; PublicUrl is the full link when the public address is set.</summary>
public sealed record GuestLinkDto(string Token, string Path, string? PublicUrl, string? Phone, string? Email);

// ---- Sprint 5.6: day use ----
public sealed record DayUsePackageDto(Guid Id, string Name, int Hours, decimal Price, Guid? RoomTypeId, string? RoomTypeName, bool IsActive, int SortOrder);
public sealed record SaveDayUsePackageRequest(string Name, int Hours, decimal Price, Guid? RoomTypeId, bool IsActive, int SortOrder);
public sealed record DayUseRoomDto(Guid Id, string Number, Guid RoomTypeId, string RoomTypeName, HousekeepingStatus Housekeeping, string? Problem);
public sealed record DayUseChargeDto(Guid Id, string Description, int Hours, decimal Amount, DepositMethod Method, string? Reference, DateTimeOffset At);
/// <summary>State: InUse, Overdue (past the time paid for), Ended, Voided. MinutesLeft is negative when overdue.</summary>
public sealed record DayUseDto(Guid Id, string Number, Guid RoomId, string RoomNumber, string PackageName, string GuestName, string? Phone, string? IdNumber, DateTimeOffset StartedAt,
    DateTimeOffset DueAt, DateTimeOffset? EndedAt, string? EndedByName, decimal Total, string SoldByName, string State, int MinutesLeft, string? VoidReason, string? Note,
    IReadOnlyList<DayUseChargeDto> Charges);
public sealed record DayUseBoardDto(IReadOnlyList<DayUseDto> Open, IReadOnlyList<DayUseDto> Today, IReadOnlyList<DayUsePackageDto> Packages, IReadOnlyList<DayUseRoomDto> Rooms,
    decimal TakenToday, int SoldToday, bool RequireId);
public sealed record StartDayUseRequest(Guid Id, Guid RoomId, Guid PackageId, string GuestName, string? Phone, string? IdNumber, DepositMethod Method, string? Reference, string? Note);
public sealed record ExtendDayUseRequest(Guid Id, Guid PackageId, DepositMethod Method, string? Reference);
public sealed record VoidDayUseRequest(string Reason);
