using Osampim.Shared.Domain;

namespace Osampim.Modules.Procurement.Domain;

public enum RequisitionStatus { Draft = 1, Submitted = 2, Approved = 3, Rejected = 4, Ordered = 5, Cancelled = 6 }
public enum RfqStatus { Open = 1, Awarded = 2, Cancelled = 3 }
public enum PurchaseOrderStatus { Draft = 1, PendingApproval = 2, Approved = 3, PartReceived = 4, Received = 5, Closed = 6, Cancelled = 7, Rejected = 8 }
public enum InvoiceStatus { OnHold = 1, Posted = 2, Rejected = 3 }
public enum PaymentRequestStatus { Pending = 1, Paid = 2, Rejected = 3 }

/// <summary>A department asks for goods or services. Approved by someone other than the requester, then quoted and/or ordered.</summary>
public sealed class Requisition : AuditableEntity, IBranchScoped
{
    public Requisition() { }
    public Requisition(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public DateOnly? NeededBy { get; set; }
    public Guid? DeliverToLocationId { get; set; }
    public RequisitionStatus Status { get; set; } = RequisitionStatus.Draft;
    public decimal EstimatedTotal { get; set; }
    public Guid? RequestedBy { get; set; }
    public string RequestedByName { get; set; } = string.Empty;
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public string? DecidedByName { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public List<RequisitionLine> Lines { get; set; } = new();
}

public sealed class RequisitionLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RequisitionId { get; set; }
    public Requisition Requisition { get; set; } = null!;
    /// <summary>A stock item, or null for services and non-stock purchases (then AccountId says where the cost goes).</summary>
    public Guid? ItemId { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public decimal Qty { get; set; }
    public decimal EstimatedUnitCost { get; set; }
    public Guid? AccountId { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>Request for quotation: the same lines priced by several suppliers; the chosen quote becomes a purchase order.</summary>
public sealed class Rfq : AuditableEntity, IBranchScoped
{
    public Rfq() { }
    public Rfq(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid? RequisitionId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public DateOnly? ClosesOn { get; set; }
    public Guid? DeliverToLocationId { get; set; }
    public RfqStatus Status { get; set; } = RfqStatus.Open;
    public Guid? AwardedQuoteId { get; set; }
    public Guid? OrderId { get; set; }
    public string? AwardNote { get; set; }
    public List<RfqLine> Lines { get; set; } = new();
    public List<SupplierQuote> Quotes { get; set; } = new();
}

public sealed class RfqLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RfqId { get; set; }
    public Rfq Rfq { get; set; } = null!;
    public Guid? ItemId { get; set; }
    public Guid? RequisitionLineId { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public decimal Qty { get; set; }
    public Guid? AccountId { get; set; }
    public int SortOrder { get; set; }
}

public sealed class SupplierQuote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RfqId { get; set; }
    public Rfq Rfq { get; set; } = null!;
    public Guid SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public int DeliveryDays { get; set; }
    public decimal TaxRate { get; set; }
    public decimal Subtotal { get; set; }
    public decimal Total { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public List<SupplierQuoteLine> Lines { get; set; } = new();
}

public sealed class SupplierQuoteLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid QuoteId { get; set; }
    public SupplierQuote Quote { get; set; } = null!;
    public Guid RfqLineId { get; set; }
    /// <summary>Null when the supplier cannot supply this line.</summary>
    public decimal? UnitPrice { get; set; }
}

public sealed class PurchaseOrder : AuditableEntity, IBranchScoped
{
    public PurchaseOrder() { }
    public PurchaseOrder(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public Guid? RequisitionId { get; set; }
    public Guid? RfqId { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDate { get; set; }
    public Guid? DeliverToLocationId { get; set; }
    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Draft;
    public decimal Subtotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal Total { get; set; }
    public int PaymentTermsDays { get; set; }
    public string? Terms { get; set; }
    public string? Notes { get; set; }
    /// <summary>Why no competing quotes were taken when the order is above the quotation threshold.</summary>
    public string? SingleSourceReason { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public string? ApprovedByName { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? DecisionNote { get; set; }
    public DateTimeOffset? FirstReceivedAt { get; set; }
    public DateTimeOffset? FullyReceivedAt { get; set; }
    public List<PurchaseOrderLine> Lines { get; set; } = new();
}

public sealed class PurchaseOrderLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public PurchaseOrder Order { get; set; } = null!;
    public Guid? ItemId { get; set; }
    public Guid? RequisitionLineId { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    /// <summary>Recoverable input tax rate in % (VAT and levies).</summary>
    public decimal TaxRate { get; set; }
    public Guid? AccountId { get; set; }
    public decimal QtyReceived { get; set; }
    public decimal QtyReturned { get; set; }
    public decimal QtyInvoiced { get; set; }
    /// <summary>Value received at order price, less returns — what sits in goods received not invoiced until invoiced.</summary>
    public decimal ReceivedValue { get; set; }
    public decimal InvoicedValue { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>Goods received note. Stock lines go into the store as a receipt (Dr inventory / Cr GRNI); service lines post Dr expense / Cr GRNI.</summary>
public sealed class GoodsReceipt : Entity, IBranchScoped
{
    public GoodsReceipt() { }
    public GoodsReceipt(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid OrderId { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public Guid? LocationId { get; set; }
    public string? DeliveryNote { get; set; }
    public string? Notes { get; set; }
    public decimal Value { get; set; }
    public Guid? StockDocumentId { get; set; }
    public Guid? JournalId { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public Guid? ReceivedBy { get; set; }
    public string ReceivedByName { get; set; } = string.Empty;
    public List<GoodsReceiptLine> Lines { get; set; } = new();
}

public sealed class GoodsReceiptLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReceiptId { get; set; }
    public GoodsReceipt Receipt { get; set; } = null!;
    public Guid OrderLineId { get; set; }
    public decimal QtyAccepted { get; set; }
    public decimal QtyRejected { get; set; }
    public string? RejectReason { get; set; }
    public decimal UnitCost { get; set; }
    public string? Lot { get; set; }
    public DateOnly? Expiry { get; set; }
}

/// <summary>Goods sent back to the supplier after receipt. Out of stock as PurchaseReturn (Dr GRNI / Cr inventory); a debit note when already invoiced.</summary>
public sealed class SupplierReturn : Entity, IBranchScoped
{
    public SupplierReturn() { }
    public SupplierReturn(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid ReceiptId { get; set; }
    public Guid OrderId { get; set; }
    public Guid SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public Guid LocationId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public decimal Value { get; set; }
    public decimal DebitNoteAmount { get; set; }
    public Guid? DebitNoteBillId { get; set; }
    public Guid? StockDocumentId { get; set; }
    public DateTimeOffset ReturnedAt { get; set; }
    public Guid? ReturnedBy { get; set; }
    public string ReturnedByName { get; set; } = string.Empty;
    public List<SupplierReturnLine> Lines { get; set; } = new();
}

public sealed class SupplierReturnLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReturnId { get; set; }
    public SupplierReturn Return { get; set; } = null!;
    public Guid OrderLineId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
}

/// <summary>A supplier's invoice matched against the order and what was received (three-way match). Within tolerance it posts a bill at once; otherwise it waits on hold.</summary>
public sealed class SupplierInvoice : AuditableEntity, IBranchScoped
{
    public SupplierInvoice() { }
    public SupplierInvoice(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid OrderId { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string SupplierRef { get; set; } = string.Empty;
    public DateOnly InvoiceDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public decimal Subtotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal Total { get; set; }
    /// <summary>Received value of the invoiced quantities at order price (what clears from GRNI).</summary>
    public decimal MatchedValue { get; set; }
    public decimal Variance { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.OnHold;
    public string? HoldReasons { get; set; }
    public Guid? BillId { get; set; }
    public string? BillNumber { get; set; }
    public Guid? VerifiedBy { get; set; }
    public string VerifiedByName { get; set; } = string.Empty;
    public Guid? ReleasedBy { get; set; }
    public string? ReleasedByName { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public string? ReleaseNote { get; set; }
    public List<SupplierInvoiceLine> Lines { get; set; } = new();
}

public sealed class SupplierInvoiceLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid InvoiceId { get; set; }
    public SupplierInvoice Invoice { get; set; } = null!;
    public Guid OrderLineId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal OrderPrice { get; set; }
    public decimal MatchedValue { get; set; }
}

/// <summary>A request to pay a supplier bill; paid on approval by someone other than the requester.</summary>
public sealed class PaymentRequest : Entity, IBranchScoped
{
    public PaymentRequest() { }
    public PaymentRequest(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid BillId { get; set; }
    public string BillNumber { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public Guid PaidFromAccountId { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public PaymentRequestStatus Status { get; set; } = PaymentRequestStatus.Pending;
    public DateTimeOffset RequestedAt { get; set; }
    public Guid? RequestedBy { get; set; }
    public string RequestedByName { get; set; } = string.Empty;
    public DateTimeOffset? DecidedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public string? DecidedByName { get; set; }
    public string? RejectReason { get; set; }
}

/// <summary>Spending limit for a department for a year, or for one month of it.</summary>
public sealed class Budget : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public Guid? BranchId { get; set; }
    public string Department { get; set; } = string.Empty;
    public int Year { get; set; }
    /// <summary>1–12, or null for the whole year.</summary>
    public int? Month { get; set; }
    public decimal Amount { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Procurement's notes on a supplier (the supplier itself lives in accounts payable).</summary>
public sealed class SupplierProfile : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public Guid SupplierId { get; set; }
    public string? Categories { get; set; }
    public int LeadTimeDays { get; set; }
    /// <summary>0 = not rated, 1–5.</summary>
    public int Rating { get; set; }
    public bool IsPreferred { get; set; }
    public bool IsBlocked { get; set; }
    public string? BlockReason { get; set; }
    public string? Notes { get; set; }
}
