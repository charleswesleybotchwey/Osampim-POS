using Osampim.Shared.Domain;

namespace Osampim.Modules.Sales.Events;

public sealed record OrderClosedLine(Guid ProductId, string Sku, decimal Qty, decimal LineTotal, bool TrackStock, IReadOnlyList<Guid> ModifierIds);

/// <summary>Raised when a bill is fully paid. Inventory (recipe deduction), Accounting (sales journal), FrontDesk (room charge) and Vendors (commission) subscribe.</summary>
public sealed record OrderClosed(Guid OrderId, Guid CompanyId, Guid BranchId, Guid OutletId, string Number, decimal Total, decimal TaxTotal,
    DateTimeOffset ClosedAt, IReadOnlyList<OrderClosedLine> Lines, IReadOnlyList<RoomChargeLine>? RoomCharges = null) : DomainEvent;

/// <summary>A payment on the bill charged to a guest folio (FrontDesk posts it). Summary lists the items for the guest's bill.</summary>
public sealed record RoomChargeLine(Guid PaymentId, Guid FolioId, decimal Amount, decimal TaxAmount, string OutletName, string Summary);

public sealed record OrderRefundedLine(Guid ProductId, string Sku, decimal Qty, decimal Amount);
public sealed record OrderRefunded(Guid OrderId, Guid RefundId, Guid CompanyId, Guid BranchId, Guid OutletId, string OrderNumber, string RefundNumber, decimal Amount, bool RestockItems, IReadOnlyList<OrderRefundedLine> Lines) : DomainEvent;
/// <summary>
/// A payment was reversed on a bill that had already been closed (and so posted to the ledger). StillClosed: the bill is still fully paid
/// (its sales journal is redone at once); otherwise it reopened and is posted again when it closes.
/// </summary>
public sealed record OrderPaymentReversed(Guid OrderId, Guid CompanyId, Guid BranchId, Guid OutletId, string Number, Guid PaymentId, Guid ReversalId, bool StillClosed) : DomainEvent;
public sealed record CashSessionClosed(Guid SessionId, Guid CompanyId, Guid BranchId, Guid OutletId, string Number, decimal ExpectedCash, decimal CountedCash, decimal Variance) : DomainEvent;

public sealed record OrderVoided(
Guid OrderId, Guid CompanyId, Guid BranchId, Guid OutletId, string Number, string Reason) : DomainEvent;
