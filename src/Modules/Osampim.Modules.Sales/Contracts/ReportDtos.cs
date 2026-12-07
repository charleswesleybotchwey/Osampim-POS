using Osampim.Modules.Sales.Domain;

namespace Osampim.Modules.Sales.Dtos;

// Sales reports (Sprint 1.5). Money in GHS; "net" excludes tax and service charge; "total" is what customers were billed.
public sealed record TaxTotalRow(string Code, string Name, decimal Amount);
public sealed record PaymentMethodRow(PaymentMethod Method, int Count, decimal Received, decimal Returned, decimal Net);
public sealed record SalesDayRow(DateOnly Day, int Bills, decimal NetSales, decimal Total);
public sealed record SalesHourRow(int Hour, int Bills, decimal Total);
public sealed record SalesGroupRow(string Key, string Label, int Bills, decimal NetSales, decimal Total);

public sealed record SalesSummaryDto(DateOnly From, DateOnly To, Guid? OutletId,
    int Bills, int Covers, decimal GrossSales, decimal Discounts, decimal NetSales, decimal ServiceCharge, decimal Tax, decimal Total, decimal AverageBill, int OfflineBills,
    int Refunds, decimal RefundTotal, int Voids, decimal VoidTotal, decimal Complimentary,
    IReadOnlyList<TaxTotalRow> TaxLines, IReadOnlyList<PaymentMethodRow> Payments, IReadOnlyList<SalesDayRow> Days, IReadOnlyList<SalesHourRow> Hours,
    IReadOnlyList<SalesGroupRow> Outlets, IReadOnlyList<SalesGroupRow> OrderTypes, IReadOnlyList<SalesGroupRow> Categories);

/// <summary>One row per product, including products that did not sell in the period (Qty 0) so slow sellers show up.</summary>
public sealed record ProductSalesRow(Guid ProductId, string Sku, string Name, Guid CategoryId, string CategoryName, bool IsActive,
    decimal Qty, int Bills, decimal GrossSales, decimal Discounts, decimal NetSales, decimal Tax, decimal RefundedQty, decimal RefundedAmount);
public sealed record ProductSalesDto(DateOnly From, DateOnly To, Guid? OutletId, IReadOnlyList<ProductSalesRow> Rows);

public sealed record CashierRow(Guid UserId, string Name, int Bills, decimal NetSales, decimal Total, decimal AverageBill, decimal Discounts,
    int Voids, decimal VoidTotal, int Refunds, decimal RefundTotal, decimal Complimentary, int Sessions, decimal CashVariance);
public sealed record CashierReportDto(DateOnly From, DateOnly To, Guid? OutletId, IReadOnlyList<CashierRow> Rows);
