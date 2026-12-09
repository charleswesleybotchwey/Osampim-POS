namespace Osampim.Modules.Sales.Events;

public sealed record LedgerTax(string Code, string Name, decimal Amount);
/// <summary>Gross line value (after line and order discounts share) by category, used to split revenue.</summary>
public sealed record LedgerRevenue(Guid? CategoryId, decimal Gross);
/// <summary>A payment as it reached the bill: Method is the PaymentMethod name (Cash, MobileMoney, Card, BankTransfer, RoomCharge, Voucher, CustomerCredit, Complimentary), or "Gateway" when paid through the payment gateway (cleared by settlements).</summary>
public sealed record LedgerPayment(string Method, decimal Amount, decimal Tip, string? Provider);

public sealed record SaleLedgerData(Guid OrderId, string Number, Guid CompanyId, Guid BranchId, Guid OutletId, string OutletName, DateTimeOffset ClosedAt,
    decimal Total, decimal TaxTotal, decimal ServiceCharge, IReadOnlyList<LedgerTax> Taxes, IReadOnlyList<LedgerRevenue> Revenue, IReadOnlyList<LedgerPayment> Payments);

public sealed record RefundLedgerData(Guid RefundId, string Number, string OrderNumber, Guid CompanyId, Guid BranchId, Guid OutletId, DateTimeOffset RefundedAt, decimal Amount, string Method,
    decimal OrderTotal, decimal OrderTaxTotal, decimal OrderServiceCharge, IReadOnlyList<LedgerTax> Taxes, IReadOnlyList<LedgerRevenue> Revenue);

/// <summary>Accounting's read of closed bills and refunds (Sales implements it), so the sales journal can be built after the fact.</summary>
public interface ISalesLedger
{
    Task<SaleLedgerData?> OrderAsync(Guid orderId, CancellationToken ct);
    Task<RefundLedgerData?> RefundAsync(Guid refundId, CancellationToken ct);
    /// <summary>Closed bills and refunds per outlet and local day (for vendor statements). Totals exclude tips.</summary>
    Task<IReadOnlyList<OutletSalesDay>> OutletSalesAsync(IReadOnlyCollection<Guid> outletIds, DateOnly from, DateOnly to, CancellationToken ct);
}

public sealed record OutletSalesDay(Guid OutletId, DateOnly Date, int Bills, decimal Total, decimal TaxTotal, decimal ServiceCharge, decimal Refunds, decimal RefundedTax);

/// <summary>
/// Sprint 5.2 — one person's till activity in a window, for fraud flags: bills they closed, discounts they gave, bills and lines voided,
/// refunds and comps they made, mobile money recorded by hand (not through the prompt), and their till counts.
/// </summary>
public sealed record StaffActivity(Guid UserId, int Bills, decimal Sales, decimal Discounts, int Voids, decimal VoidValue, int Refunds, decimal RefundValue,
    int Comps, decimal CompValue, int ManualMoMo, decimal ManualMoMoValue, int Sessions, decimal CashVariance, decimal WorstShortage);

/// <summary>Sales implements it; filters by company and branch itself (no signed-in user).</summary>
public interface IStaffActivitySource
{
    Task<IReadOnlyList<StaffActivity>> ActivityAsync(Guid companyId, Guid branchId, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken ct);
}
