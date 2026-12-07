using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Sales.Domain;

namespace Osampim.Modules.Sales.Dtos;

public sealed record OrderLineModifierDto(Guid ModifierId, string Name, decimal PriceDelta);
public sealed record OrderLineDto(Guid Id, Guid ProductId, string Sku, string Name, string? Station, decimal Qty, decimal UnitPrice, PriceLevel PriceLevel,
    decimal ModifiersTotal, DiscountType DiscountType, decimal DiscountValue, decimal DiscountAmount, decimal LineTotal, bool TaxExempt, string? Notes,
    int SortOrder, bool IsVoided, string? VoidReason, IReadOnlyList<OrderLineModifierDto> Modifiers);
public sealed record TaxLineDto(string Code, string Name, decimal Rate, decimal Amount);
public sealed record PaymentDto(Guid Id, PaymentMethod Method, decimal Amount, decimal? Tendered, decimal? Change, PaymentStatus Status, string? Reference,
    string? Provider, string? Note, Guid? ReceivedBy, DateTimeOffset ReceivedAt, Guid? ReversalOfId);
public sealed record OrderDto(Guid Id, string Number, string? LocalNumber, Guid BranchId, Guid OutletId, Guid? TerminalId, OrderType Type, OrderStatus Status,
    PriceLevel PriceLevel, string? CustomerName, Guid? CustomerId, Guid? TableId, string? TableName, int Covers, Guid? WaiterId, Guid? CashierId, string? Notes,
    DiscountType DiscountType, decimal DiscountValue, string? DiscountReason, decimal Subtotal, decimal DiscountAmount, decimal ServiceChargeRate,
    decimal ServiceChargeAmount, decimal TaxTotal, bool PricesIncludeTax, decimal Total, IReadOnlyList<TaxLineDto> TaxLines, decimal AmountPaid, decimal ChangeDue,
    decimal Balance, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, string? VoidReason, int Version,
    IReadOnlyList<OrderLineDto> Lines, IReadOnlyList<PaymentDto> Payments);

public sealed record UpsertLineRequest(Guid Id, Guid ProductId, decimal Qty, List<Guid>? ModifierIds, string? Notes,
    DiscountType DiscountType = DiscountType.None, decimal DiscountValue = 0, int SortOrder = 0, bool IsVoided = false, string? VoidReason = null);

/// <summary>Full order state from the terminal. Server re-prices everything; the client's amounts are ignored.</summary>
public sealed record UpsertOrderRequest(Guid? OutletId, string? LocalNumber, OrderType Type, PriceLevel PriceLevel, string? CustomerName, Guid? CustomerId,
    Guid? TableId, string? TableName, int Covers, string? Notes, DiscountType DiscountType, decimal DiscountValue, string? DiscountReason,
    List<UpsertLineRequest> Lines, DateTimeOffset? OpenedAt = null, int? Version = null);

public sealed record PaymentRequest(Guid Id, PaymentMethod Method, decimal Amount, decimal? Tendered, string? Reference, string? Provider, string? Note);
public sealed record PayOrderRequest(List<PaymentRequest> Payments);
public sealed record VoidOrderRequest(string Reason);

public sealed record OrderSummaryDto(Guid Id, string Number, string? LocalNumber, OrderType Type, OrderStatus Status, string? CustomerName, string? TableName,
    int LineCount, decimal Total, decimal AmountPaid, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, Guid? CashierId);

public sealed record ReceiptDto(OrderDto Order, string Header, string Footer, int PaperWidthMm, string Currency);
