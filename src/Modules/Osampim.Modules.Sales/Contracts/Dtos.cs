using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Sales.Domain;

namespace Osampim.Modules.Sales.Dtos;

public sealed record OrderLineModifierDto(Guid ModifierId, string Name, decimal PriceDelta);
public sealed record OrderLineDto(Guid Id, Guid ProductId, string Sku, string Name, string? Station, decimal Qty, decimal UnitPrice, PriceLevel PriceLevel,
    decimal ModifiersTotal, DiscountType DiscountType, decimal DiscountValue, decimal DiscountAmount, decimal LineTotal, bool TaxExempt, string? Notes,
    int SortOrder, bool IsVoided, string? VoidReason, IReadOnlyList<OrderLineModifierDto> Modifiers, decimal SentQty = 0, string? PromoName = null, string? CompReason = null);
public sealed record TaxLineDto(string Code, string Name, decimal Rate, decimal Amount);
public sealed record PaymentDto(Guid Id, PaymentMethod Method, decimal Amount, decimal? Tendered, decimal? Change, PaymentStatus Status, string? Reference,
    string? Provider, string? Note, Guid? ReceivedBy, DateTimeOffset ReceivedAt, Guid? ReversalOfId, Guid? RefundId, Guid? CashSessionId, Guid? FolioId = null, decimal Tip = 0, Guid? GatewayChargeId = null);
public sealed record OrderDto(Guid Id, string Number, string? LocalNumber, Guid BranchId, Guid OutletId, Guid? TerminalId, OrderType Type, OrderStatus Status,
    PriceLevel PriceLevel, string? CustomerName, Guid? CustomerId, Guid? TableId, string? TableName, int Covers, Guid? WaiterId, Guid? CashierId, string? Notes,
    DiscountType DiscountType, decimal DiscountValue, string? DiscountReason, decimal Subtotal, decimal DiscountAmount, decimal ServiceChargeRate,
    decimal ServiceChargeAmount, decimal TaxTotal, bool PricesIncludeTax, decimal Total, IReadOnlyList<TaxLineDto> TaxLines, decimal AmountPaid, decimal ChangeDue,
    decimal Balance, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, string? VoidReason, int Version,
    IReadOnlyList<OrderLineDto> Lines, IReadOnlyList<PaymentDto> Payments, decimal AmountRefunded, DateOnly? QuoteValidUntil, IReadOnlyList<RefundDto> Refunds,
    DateTimeOffset? CapturedOfflineAt, string? CustomerPhone = null, string? DeliveryAddress = null, DeliveryStatus DeliveryStatus = DeliveryStatus.None,
    string? RiderName = null, string? RoomNumber = null, DateTimeOffset? BillPrintedAt = null, decimal TipTotal = 0, Guid? MergedIntoId = null, decimal? TabLimit = null, string? CouponCode = null);

public sealed record UpsertLineRequest(Guid Id, Guid ProductId, decimal Qty, List<Guid>? ModifierIds, string? Notes,
    DiscountType DiscountType = DiscountType.None, decimal DiscountValue = 0, int SortOrder = 0, bool IsVoided = false, string? VoidReason = null);

/// <summary>Full order state from the terminal. Server re-prices everything; the client's amounts are ignored.</summary>
public sealed record UpsertOrderRequest(Guid? OutletId, string? LocalNumber, OrderType Type, PriceLevel PriceLevel, string? CustomerName, Guid? CustomerId,
    Guid? TableId, string? TableName, int Covers, string? Notes, DiscountType DiscountType, decimal DiscountValue, string? DiscountReason,
    List<UpsertLineRequest> Lines, DateTimeOffset? OpenedAt = null, int? Version = null, bool IsQuotation = false, DateOnly? QuoteValidUntil = null,
    Guid? WaiterId = null, string? CustomerPhone = null, string? DeliveryAddress = null, string? RoomNumber = null, decimal? TabLimit = null, string? CouponCode = null);

/// <summary>GatewayChargeId: a mobile-money prompt or payment link paid through the gateway (Payments) — verified with the provider, so no reference is typed.</summary>
public sealed record PaymentRequest(Guid Id, PaymentMethod Method, decimal Amount, decimal? Tendered, string? Reference, string? Provider, string? Note, Guid? FolioId = null, decimal Tip = 0,
    Guid? GatewayChargeId = null);
public sealed record PayOrderRequest(List<PaymentRequest> Payments);
public sealed record VoidOrderRequest(string Reason);

public sealed record OrderSummaryDto(Guid Id, string Number, string? LocalNumber, OrderType Type, OrderStatus Status, string? CustomerName, string? TableName,
    int LineCount, decimal Total, decimal AmountPaid, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, Guid? CashierId,
    Guid? TableId = null, Guid? WaiterId = null, DeliveryStatus DeliveryStatus = DeliveryStatus.None, string? CustomerPhone = null, Guid? OutletId = null);

/// <summary>Fiscal: GRA E-VAT stamp (SDC id, signature, QR) when e-invoicing is on — Pending while GRA has not answered yet.</summary>
public sealed record ReceiptDto(OrderDto Order, string Header, string Footer, int PaperWidthMm, string Currency, Osampim.Modules.Payments.Contracts.FiscalStamp? Fiscal = null,
    string? CashierName = null);

// ---- Sprint 1.2 ----
public sealed record RefundLineRequest(Guid OrderLineId, decimal Qty);
/// <summary>Refund by lines (amount computed from the bill) or by a plain amount (e.g. goodwill). Lines win when given.</summary>
/// <summary>GatewayChargeId: send the money back through the gateway to the wallet or card that paid (the charge must have paid this bill).</summary>
public sealed record RefundRequest(Guid Id, List<RefundLineRequest>? Lines, decimal? Amount, PaymentMethod Method, string Reason, string? Reference, bool RestockItems = true, Guid? GatewayChargeId = null);
public sealed record RefundDto(Guid Id, Guid OrderId, string Number, decimal Amount, PaymentMethod Method, string Reason, string? Reference, Guid? RefundedBy, DateTimeOffset RefundedAt, bool RestockItems,
    IReadOnlyList<RefundLineDto> Lines);
public sealed record RefundLineDto(Guid OrderLineId, Guid ProductId, string Name, decimal Qty, decimal Amount);
public sealed record ReversePaymentRequest(string Reason);
public sealed record ConvertQuotationRequest(DateTimeOffset? OpenedAt = null);

public sealed record OpenCashSessionRequest(Guid Id, decimal OpeningFloat, Guid? OutletId, string? Notes);
public sealed record CashMovementRequest(Guid Id, CashMovementKind Kind, decimal Amount, string Reason);
public sealed record CloseCashSessionRequest(decimal CountedCash, string? VarianceReason, string? Notes);
public sealed record CashMovementDto(Guid Id, CashMovementKind Kind, decimal Amount, string Reason, Guid? By, DateTimeOffset At);
public sealed record CashSessionDto(Guid Id, string Number, Guid BranchId, Guid OutletId, Guid? TerminalId, Guid CashierId, string CashierName, CashSessionStatus Status,
    decimal OpeningFloat, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, Guid? ClosedBy, decimal CashSales, decimal CashRefunds, decimal PayIns, decimal PayOuts,
    decimal ExpectedCash, decimal? CountedCash, decimal Variance, string? VarianceReason, string? Notes, IReadOnlyList<CashMovementDto> Movements);
public sealed record MethodTotalDto(PaymentMethod Method, int Count, decimal Amount);
/// <summary>Cashier shift reconciliation (also printed as the Z-report).</summary>
public sealed record CashSessionReportDto(CashSessionDto Session, IReadOnlyList<MethodTotalDto> ByMethod, int OrdersClosed, decimal GrossSales, decimal Discounts,
    decimal ServiceCharges, decimal TaxTotal, int Refunds, decimal RefundTotal, int Reversals, decimal ReversalTotal, int Voids, decimal VoidTotal, decimal ExpectedCash, decimal? CountedCash, decimal Variance);

/// <summary>An in-house room the POS may charge a bill to.</summary>
public sealed record ChargeableRoomDto(Guid FolioId, string FolioNumber, string RoomNumber, string GuestName, DateOnly Departure);

// ---------- Sprint 2.3: floor plans and table service ----------
public sealed record AreaDto(Guid Id, Guid OutletId, string Name, int SortOrder, bool IsActive);
public sealed record TableDto(Guid Id, Guid OutletId, Guid AreaId, string Name, int Seats, TableShape Shape, int X, int Y, int Width, int Height, Guid? WaiterId, string? WaiterName,
    bool NeedsClearing, bool IsActive);
public sealed record FloorPlanDto(Guid OutletId, IReadOnlyList<AreaDto> Areas, IReadOnlyList<TableDto> Tables);
public sealed record SaveAreaRequest(Guid Id, string Name, int SortOrder);
public sealed record SaveTableRequest(Guid Id, Guid AreaId, string Name, int Seats, TableShape Shape, int X, int Y, int Width, int Height);
public sealed record SaveFloorPlanRequest(List<SaveAreaRequest> Areas, List<SaveTableRequest> Tables);

public enum TableState { Free = 1, Occupied = 2, Bill = 3, Dirty = 4 }
public sealed record TableBillDto(Guid OrderId, string Number, decimal Total, decimal Balance, int Covers, DateTimeOffset OpenedAt, Guid? WaiterId, string? WaiterName, bool BillPrinted, int Version);
public sealed record TableStatusDto(Guid TableId, string Name, Guid AreaId, int Seats, TableState State, Guid? WaiterId, string? WaiterName, int Covers, decimal Total,
    DateTimeOffset? SeatedAt, IReadOnlyList<TableBillDto> Bills);
public sealed record AssignWaiterRequest(List<Guid> TableIds, Guid? WaiterId);
public sealed record WaiterDto(Guid Id, string Name);

public sealed record MoveTableRequest(Guid TableId);
public sealed record ChangeWaiterRequest(Guid WaiterId);
public sealed record MoveLineRequest(Guid LineId, decimal Qty, Guid NewLineId);
/// <summary>Moves lines (or part of a line's quantity) to another open bill, or to a new bill with <c>NewOrderId</c> (split).</summary>
public sealed record TransferLinesRequest(Guid? TargetOrderId, Guid? NewOrderId, Guid? TableId, List<MoveLineRequest> Lines);
public sealed record TransferResultDto(OrderDto Source, OrderDto Target);
public sealed record MergeRequest(List<Guid> SourceOrderIds);
public sealed record DeliveryUpdateRequest(DeliveryStatus Status, string? RiderName);
public sealed record ProductAvailabilityDto(Guid ProductId, decimal Portions);
public sealed record TipLineDto(Guid? WaiterId, string Waiter, PaymentMethod Method, int Count, decimal Amount);
public sealed record TipsReportDto(DateOnly From, DateOnly To, IReadOnlyList<TipLineDto> Lines, decimal Total);

// ---------- Sprint 2.4: kitchen and bar ----------
public sealed record TicketItemDto(Guid Id, Guid OrderLineId, string Name, decimal Qty, string? Modifiers, string? Notes, bool Done);
public sealed record TicketDto(Guid Id, string Number, Guid OutletId, Guid OrderId, string OrderNumber, string Station, OrderType OrderType, string? TableName, string? CustomerName,
    string? WaiterName, TicketStatus Status, bool Rush, bool IsVoid, DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? ReadyAt, DateTimeOffset? ServedAt,
    IReadOnlyList<TicketItemDto> Items);
public sealed record SendToKitchenRequest(bool Rush = false);
public sealed record TicketStatusRequest(TicketStatus Status);
public sealed record CompLineRequest(string? Reason);
public sealed record HappyHourDto(Guid Id, Guid? OutletId, string Name, int Days, TimeOnly StartTime, TimeOnly EndTime, decimal DiscountPct, IReadOnlyList<Guid> CategoryIds, bool IsActive, bool ActiveNow);
public sealed record SaveHappyHourRequest(Guid? OutletId, string Name, int Days, TimeOnly StartTime, TimeOnly EndTime, decimal DiscountPct, List<Guid> CategoryIds, bool IsActive = true);
public sealed record StaffPerformanceDto(Guid? UserId, string Name, int Bills, decimal Items, decimal NetSales, decimal AverageBill, int Comps, decimal CompValue, int VoidedLines,
    decimal VoidedValue, decimal Tips, int WastageEntries, decimal WastageValue);
public sealed record KitchenTimesDto(string Station, int Tickets, int Items, double AvgStartMinutes, double AvgReadyMinutes, double MaxReadyMinutes, int Late);
