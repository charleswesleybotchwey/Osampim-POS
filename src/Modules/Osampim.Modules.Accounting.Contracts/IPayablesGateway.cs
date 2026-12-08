using Osampim.Shared.Results;

namespace Osampim.Modules.Accounting.Contracts;

public sealed record PayableSupplierInfo(Guid Id, string Code, string Name, string? ContactName, string? Phone, string? Email, int PaymentTermsDays, bool IsActive, decimal Balance);

public sealed record PayableSupplierSave(string Code, string Name, string? Tin, string? ContactName, string? Phone, string? Email, string? Address, string? MomoNumber,
    string? BankDetails, int PaymentTermsDays, bool IsActive = true, string? Notes = null);

/// <summary>A posting account: Type is Asset/Liability/Equity/Revenue/Expense; SubType marks Cash, Bank, MobileMoney and PettyCash accounts that can pay.</summary>
public sealed record PayableAccountInfo(Guid Id, string Code, string Name, string Type, string SubType);

/// <summary>A bill line on an account named by mapping key ("grni", "purchase_variance") or by id. Amounts are signed: a debit note has negative lines.</summary>
public sealed record PayableBillLine(string? AccountKey, Guid? AccountId, string Description, decimal Amount, decimal TaxAmount = 0);

/// <summary>A supplier bill raised by procurement (invoice verification) or a debit note for goods returned after invoicing (negative total).</summary>
public sealed record PayableBillRequest(Guid Id, Guid SupplierId, string? SupplierRef, DateOnly BillDate, DateOnly? DueDate, IReadOnlyList<PayableBillLine> Lines, string? Notes,
    bool IsDebitNote = false);

public sealed record PayableBillInfo(Guid Id, string Number, Guid SupplierId, string SupplierName, string? SupplierRef, DateOnly BillDate, DateOnly DueDate, decimal Total, decimal AmountPaid,
    decimal Balance, string Status, bool IsDebitNote);

/// <summary>Suppliers and accounts payable for procurement. Accounting implements it; everything is for the signed-in user's company.</summary>
public interface IPayablesGateway
{
    Task<IReadOnlyList<PayableSupplierInfo>> SuppliersAsync(CancellationToken ct);
    Task<Result<PayableSupplierInfo>> SaveSupplierAsync(Guid? id, PayableSupplierSave supplier, CancellationToken ct);
    /// <summary>Active posting accounts (for expense lines and paying from).</summary>
    Task<IReadOnlyList<PayableAccountInfo>> AccountsAsync(CancellationToken ct);
    /// <summary>True for an active, non-group account of the company (where a cost can be posted).</summary>
    Task<bool> IsPostingAccountAsync(Guid accountId, CancellationToken ct);
    Task<PayableSupplierInfo?> SupplierAsync(Guid id, CancellationToken ct);
    Task<Result<PayableBillInfo>> CreateBillAsync(PayableBillRequest request, CancellationToken ct);
    Task<PayableBillInfo?> BillAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<PayableBillInfo>> BillsAsync(Guid? supplierId, bool openOnly, CancellationToken ct);
    /// <summary>Pays a bill from a cash, bank or MoMo account (idempotent by payment id).</summary>
    Task<Result<PayableBillInfo>> PayAsync(Guid billId, Guid paymentId, DateOnly? date, decimal amount, Guid paidFromAccountId, string? reference, CancellationToken ct);
    /// <summary>Sets a debit note off against an open bill of the same supplier.</summary>
    Task<Result<PayableBillInfo>> ApplyDebitNoteAsync(Guid debitNoteId, Guid billId, decimal amount, CancellationToken ct);
}
