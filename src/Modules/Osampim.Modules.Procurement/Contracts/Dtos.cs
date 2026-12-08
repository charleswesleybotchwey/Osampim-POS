using Osampim.Modules.Procurement.Domain;

namespace Osampim.Modules.Procurement.Dtos;

public sealed record ProcurementSettingsDto(IReadOnlyList<string> Departments, decimal ApprovalLimit, decimal QuotesRequiredAbove, int MinQuotes, decimal TolerancePercent,
    decimal DefaultTaxRate, string BudgetControl, decimal OverReceiptPercent);
public sealed record DashboardDto(int RequisitionsToApprove, int RequisitionsToOrder, int OpenRfqs, int OrdersToApprove, int OrdersToReceive, int InvoicesOnHold, int PaymentsToApprove,
    decimal AwaitingInvoiceValue, decimal OpenOrdersValue);
public sealed record ReasonRequest(string Reason);
public sealed record DecisionRequest(bool Approve, string? Note);

public sealed record BudgetCheckDto(string Department, int Year, int? Month, decimal Budget, decimal Committed, decimal Spent, decimal ThisDocument, decimal Remaining, decimal UsedPercent, bool Over);

public sealed record RequisitionLineDto(Guid Id, Guid? ItemId, string Description, string Unit, decimal Qty, decimal EstimatedUnitCost, Guid? AccountId, decimal LineTotal);
public sealed record RequisitionDto(Guid Id, string Number, string Department, string Purpose, DateOnly? NeededBy, Guid? DeliverToLocationId, RequisitionStatus Status, decimal EstimatedTotal,
    Guid? RequestedBy, string RequestedByName, DateTimeOffset CreatedAt, DateTimeOffset? SubmittedAt, string? DecidedByName, DateTimeOffset? DecidedAt, string? DecisionNote,
    IReadOnlyList<RequisitionLineDto> Lines, BudgetCheckDto? Budget, IReadOnlyList<DocRef> Rfqs, IReadOnlyList<DocRef> Orders);
public sealed record DocRef(Guid Id, string Number, string Status);
public sealed record RequisitionLineRequest(Guid? ItemId, string Description, string? Unit, decimal Qty, decimal EstimatedUnitCost, Guid? AccountId);
public sealed record SaveRequisitionRequest(Guid Id, string Department, string Purpose, DateOnly? NeededBy, Guid? DeliverToLocationId, List<RequisitionLineRequest> Lines);

public sealed record RfqLineDto(Guid Id, Guid? ItemId, string Description, string Unit, decimal Qty, Guid? AccountId);
public sealed record QuoteLineDto(Guid RfqLineId, decimal? UnitPrice);
public sealed record QuoteDto(Guid Id, Guid SupplierId, string SupplierName, string? Reference, DateOnly? ValidUntil, int DeliveryDays, decimal TaxRate, decimal Subtotal, decimal Total,
    string? Notes, bool Complete, DateTimeOffset ReceivedAt, IReadOnlyList<QuoteLineDto> Lines);
public sealed record RfqDto(Guid Id, string Number, Guid? RequisitionId, string? RequisitionNumber, string Title, string Department, DateOnly? ClosesOn, Guid? DeliverToLocationId, RfqStatus Status,
    Guid? AwardedQuoteId, Guid? OrderId, string? OrderNumber, string? AwardNote, Guid? CheapestQuoteId, DateTimeOffset CreatedAt, IReadOnlyList<RfqLineDto> Lines, IReadOnlyList<QuoteDto> Quotes);
public sealed record RfqLineRequest(Guid? ItemId, string Description, string? Unit, decimal Qty, Guid? AccountId);
public sealed record CreateRfqRequest(Guid Id, Guid? RequisitionId, string? Title, string? Department, DateOnly? ClosesOn, Guid? DeliverToLocationId, List<RfqLineRequest>? Lines);
public sealed record SaveQuoteRequest(Guid SupplierId, string? Reference, DateOnly? ValidUntil, int DeliveryDays, decimal TaxRate, string? Notes, List<QuoteLineDto> Lines);
public sealed record AwardRequest(Guid QuoteId, Guid OrderId, string? Note);

public sealed record OrderLineDto(Guid Id, Guid? ItemId, Guid? RequisitionLineId, string Description, string Unit, decimal Qty, decimal UnitPrice, decimal TaxRate, Guid? AccountId, decimal Net, decimal Tax,
    decimal QtyReceived, decimal QtyReturned, decimal QtyInvoiced, decimal QtyOutstanding, decimal QtyInvoiceable, decimal ReceivedValue, decimal InvoicedValue);
public sealed record OrderSummaryDto(Guid Id, string Number, Guid SupplierId, string SupplierName, string Department, DateOnly OrderDate, DateOnly? ExpectedDate, PurchaseOrderStatus Status,
    decimal Total, bool Late, DateTimeOffset CreatedAt);
public sealed record OrderDto(Guid Id, string Number, Guid SupplierId, string SupplierName, string Department, Guid? RequisitionId, string? RequisitionNumber, Guid? RfqId, string? RfqNumber,
    DateOnly OrderDate, DateOnly? ExpectedDate, Guid? DeliverToLocationId, PurchaseOrderStatus Status, decimal Subtotal, decimal TaxTotal, decimal Total, int PaymentTermsDays, string? Terms,
    string? Notes, string? SingleSourceReason, string? ApprovedByName, DateTimeOffset? ApprovedAt, string? DecisionNote, Guid? SubmittedBy, DateTimeOffset CreatedAt, bool Late,
    IReadOnlyList<OrderLineDto> Lines, IReadOnlyList<DocRef> Receipts, IReadOnlyList<DocRef> Returns, IReadOnlyList<DocRef> Invoices, BudgetCheckDto? Budget);
public sealed record OrderLineRequest(Guid? ItemId, Guid? RequisitionLineId, string Description, string? Unit, decimal Qty, decimal UnitPrice, decimal? TaxRate, Guid? AccountId);
public sealed record SaveOrderRequest(Guid Id, Guid SupplierId, string Department, Guid? RequisitionId, DateOnly? OrderDate, DateOnly? ExpectedDate, Guid? DeliverToLocationId,
    string? Terms, string? Notes, List<OrderLineRequest> Lines);
public sealed record SubmitOrderRequest(string? SingleSourceReason);

public sealed record ReceiptLineDto(Guid Id, Guid OrderLineId, Guid? ItemId, string Description, string Unit, decimal QtyAccepted, decimal QtyRejected, string? RejectReason, decimal UnitCost,
    string? Lot, DateOnly? Expiry, decimal QtyReturned);
public sealed record ReceiptDto(Guid Id, string Number, Guid OrderId, string OrderNumber, Guid SupplierId, string SupplierName, Guid? LocationId, string? DeliveryNote, string? Notes, decimal Value,
    DateTimeOffset ReceivedAt, string ReceivedByName, IReadOnlyList<ReceiptLineDto> Lines);
public sealed record ReceiveLineRequest(Guid OrderLineId, decimal QtyAccepted, decimal QtyRejected, string? RejectReason, string? Lot, DateOnly? Expiry);
public sealed record ReceiveRequest(Guid Id, Guid OrderId, Guid? LocationId, string? DeliveryNote, string? Notes, List<ReceiveLineRequest> Lines);

public sealed record ReturnLineDto(Guid OrderLineId, string Description, string Unit, decimal Qty, decimal UnitCost);
public sealed record ReturnDto(Guid Id, string Number, Guid ReceiptId, string ReceiptNumber, Guid OrderId, string OrderNumber, Guid SupplierId, string SupplierName, string Reason, decimal Value,
    decimal DebitNoteAmount, Guid? DebitNoteBillId, DateTimeOffset ReturnedAt, string ReturnedByName, IReadOnlyList<ReturnLineDto> Lines);
public sealed record ReturnLineRequest(Guid OrderLineId, decimal Qty);
public sealed record ReturnRequest(Guid Id, Guid ReceiptId, string Reason, List<ReturnLineRequest> Lines);

public sealed record InvoiceLineDto(Guid Id, Guid OrderLineId, string Description, decimal Qty, decimal UnitPrice, decimal OrderPrice, decimal TaxAmount, decimal MatchedValue);
public sealed record InvoiceDto(Guid Id, string Number, Guid OrderId, string OrderNumber, Guid SupplierId, string SupplierName, string SupplierRef, DateOnly InvoiceDate, DateOnly? DueDate,
    decimal Subtotal, decimal TaxTotal, decimal Total, decimal MatchedValue, decimal Variance, InvoiceStatus Status, IReadOnlyList<string> HoldReasons, Guid? BillId, string? BillNumber,
    string VerifiedByName, Guid? VerifiedBy, string? ReleasedByName, DateTimeOffset? ReleasedAt, string? ReleaseNote, DateTimeOffset CreatedAt, IReadOnlyList<InvoiceLineDto> Lines);
public sealed record InvoiceLineRequest(Guid OrderLineId, decimal Qty, decimal UnitPrice, decimal TaxAmount);
public sealed record VerifyInvoiceRequest(Guid Id, Guid OrderId, string SupplierRef, DateOnly InvoiceDate, DateOnly? DueDate, List<InvoiceLineRequest> Lines);
public sealed record ReleaseRequest(string? Note);

public sealed record PaymentRequestDto(Guid Id, string Number, Guid BillId, string BillNumber, Guid SupplierId, string SupplierName, decimal Amount, Guid PaidFromAccountId, string? Reference,
    string? Note, PaymentRequestStatus Status, DateTimeOffset RequestedAt, Guid? RequestedBy, string RequestedByName, DateTimeOffset? DecidedAt, string? DecidedByName, string? RejectReason);
public sealed record CreatePaymentRequest(Guid Id, Guid BillId, decimal Amount, Guid PaidFromAccountId, string? Reference, string? Note);
public sealed record ApplyDebitNoteRequest(Guid DebitNoteId, Guid BillId, decimal Amount);

public sealed record BudgetDto(Guid Id, string Department, int Year, int? Month, decimal Amount, string? Notes, decimal Committed, decimal Spent, decimal Remaining, decimal UsedPercent, bool Over);
public sealed record SaveBudgetRequest(string Department, int Year, int? Month, decimal Amount, string? Notes);

public sealed record SupplierProfileDto(Guid SupplierId, string Code, string Name, string? ContactName, string? Phone, string? Email, int PaymentTermsDays, bool IsActive, decimal Balance,
    string? Categories, int LeadTimeDays, int Rating, bool IsPreferred, bool IsBlocked, string? BlockReason, string? Notes,
    int Orders, decimal SpendThisYear, decimal? OnTimePercent, decimal? AverageDeliveryDays, decimal? ReturnRatePercent, DateOnly? LastOrderDate);
public sealed record SaveProfileRequest(string? Categories, int LeadTimeDays, int Rating, bool IsPreferred, bool IsBlocked, string? BlockReason, string? Notes);
public sealed record PricePointDto(DateOnly Date, string Source, string DocumentNumber, Guid SupplierId, string SupplierName, Guid? ItemId, string Description, string Unit, decimal UnitPrice);
