namespace Osampim.Modules.Sales.Events;

/// <summary>A line of a bill or refund as the tax authority sees it.</summary>
public sealed record FiscalLine(string Code, string Name, decimal Qty, decimal UnitPrice, decimal Discount, decimal LineTotal, bool TaxExempt);

/// <summary>
/// A closed bill (Kind "Invoice") or a refund (Kind "Refund", with the bill's number in OriginalNumber) with its lines and taxes,
/// for fiscal signing (GRA E-VAT). Amounts are what the customer paid or got back.
/// </summary>
public sealed record FiscalDocument(string Kind, Guid SourceId, Guid CompanyId, Guid BranchId, string Number, string? OriginalNumber, DateTimeOffset At,
    string? CustomerName, string? CustomerTin, bool PricesIncludeTax, decimal Total, decimal Discount, IReadOnlyList<FiscalLine> Lines, IReadOnlyList<LedgerTax> Taxes);

/// <summary>Sales' bills and refunds for fiscal signing (Sales implements it).</summary>
public interface ISalesDocuments
{
    Task<FiscalDocument?> InvoiceAsync(Guid orderId, CancellationToken ct);
    Task<FiscalDocument?> RefundAsync(Guid refundId, CancellationToken ct);
}
