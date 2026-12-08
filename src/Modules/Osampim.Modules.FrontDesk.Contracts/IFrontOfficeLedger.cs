namespace Osampim.Modules.FrontDesk.Contracts;

/// <summary>A night audit that has run: its business date's folio postings are final.</summary>
public sealed record AuditedDay(Guid AuditId, Guid CompanyId, Guid BranchId, DateOnly BusinessDate, DateTimeOffset RunAt, DateTimeOffset? PreviousRunAt);

/// <summary>
/// Folio and front-office money, grouped for the ledger. Kind: Room, Extra, Fee, Tax, Adjustment, Payment, Refund, Deposit (applied), CityLedger,
/// DepositReceived, InvoicePayment. SourceType tells extras apart (minibar, laundry). Method is the payment method name.
/// Amount is signed as on the folio (charges +, payments −); DepositReceived and InvoicePayment are + when money came in.
/// </summary>
public sealed record FrontOfficeLedgerRow(string Kind, string? SourceType, string? Method, Guid? CorporateAccountId, string? CorporateName, decimal Amount, decimal TaxAmount);

public sealed record OpenInvoice(Guid InvoiceId, string Number, Guid CorporateAccountId, string CorporateName, DateOnly IssueDate, DateOnly DueDate, decimal Total, decimal Paid);

/// <summary>Accounting's read of the front office (FrontDesk implements it).</summary>
public interface IFrontOfficeLedger
{
    Task<IReadOnlyList<AuditedDay>> AuditsAsync(Guid branchId, DateOnly? after, CancellationToken ct);
    Task<IReadOnlyList<FrontOfficeLedgerRow>> DayAsync(AuditedDay day, CancellationToken ct);
    Task<IReadOnlyList<OpenInvoice>> OpenInvoicesAsync(Guid companyId, CancellationToken ct);
}
