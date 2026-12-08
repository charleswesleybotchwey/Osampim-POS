using Osampim.Shared.Domain;

namespace Osampim.Modules.Accounting.Domain;

public enum AccountType { Asset = 1, Liability = 2, Equity = 3, Revenue = 4, Expense = 5 }
/// <summary>What kind of money account it is (drives bank reconciliation, petty cash and payment pickers).</summary>
public enum AccountSubType { None = 0, Cash = 1, Bank = 2, MobileMoney = 3, PettyCash = 4, Receivable = 5, Payable = 6, Tax = 7, Inventory = 8, CostOfSales = 9 }
public enum JournalStatus { Draft = 1, Posted = 2, Reversed = 3 }
public enum PeriodStatus { Open = 1, Locked = 2 }
public enum ClosingStatus { Closed = 1, Reopened = 2 }
public enum BillStatus { Open = 1, PartPaid = 2, Paid = 3, Void = 4 }
public enum VoucherStatus { Pending = 1, Approved = 2, Rejected = 3 }

public sealed class Account : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public AccountType Type { get; set; }
    public AccountSubType SubType { get; set; }
    public Guid? ParentId { get; set; }
    /// <summary>A heading that only groups other accounts; nothing is posted to it.</summary>
    public bool IsGroup { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Created by the system chart; can be renamed but not deleted.</summary>
    public bool IsSystem { get; set; }
    public string? Description { get; set; }
}

/// <summary>Which account an automatic posting uses: pay.Cash, revenue.rooms, tax.VAT, revenue.category.{id}…</summary>
public sealed class AccountMapping
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public string Key { get; set; } = string.Empty;
    public Guid AccountId { get; set; }
}

public sealed class FiscalPeriod
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public PeriodStatus Status { get; set; } = PeriodStatus.Open;
    public DateTimeOffset? LockedAt { get; set; }
    public Guid? LockedBy { get; set; }
    public string? Note { get; set; }
}

public sealed class JournalEntry : Entity, IBranchScoped
{
    public JournalEntry() { }
    public JournalEntry(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    /// <summary>Manual, Sales, Refund, CashSession, FrontOffice, Stock, Bill, BillPayment, PettyCash, Bank, Reversal…</summary>
    public string Source { get; set; } = "Manual";
    /// <summary>Unique per source: the order, refund, audit or window the journal was built from (idempotency).</summary>
    public string? SourceKey { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public JournalStatus Status { get; set; } = JournalStatus.Draft;
    public decimal Total { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public Guid? PostedBy { get; set; }
    public Guid? ReversalOfId { get; set; }
    public Guid? ReversedById { get; set; }
    /// <summary>Set when a locked period pushed an automatic journal into the next open one.</summary>
    public DateOnly? OriginalDate { get; set; }
    public List<JournalLine> Lines { get; set; } = new();
}

public sealed class JournalLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EntryId { get; set; }
    public JournalEntry Entry { get; set; } = null!;
    public Guid AccountId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string? Description { get; set; }
    public Guid? OutletId { get; set; }
    /// <summary>Sub-ledger: Supplier or Corporate, with the party's id and name.</summary>
    public string? PartyType { get; set; }
    public Guid? PartyId { get; set; }
    public string? PartyName { get; set; }
    public int SortOrder { get; set; }
    /// <summary>Bank statement line this book line is matched to (bank reconciliation).</summary>
    public Guid? BankLineId { get; set; }
    /// <summary>Department the line belongs to; when empty the outlet's or the journal source's cost centre applies.</summary>
    public Guid? CostCentreId { get; set; }
}

/// <summary>A department for management accounts (Rooms, F&B, Events, Maintenance…), fed by explicit lines, its outlet or journal sources.</summary>
public sealed class CostCentre : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>Lines carrying this outlet belong here unless a line names another cost centre.</summary>
    public Guid? OutletId { get; set; }
    /// <summary>Comma-separated journal sources whose lines belong here (FrontOffice, EventInvoice, MaintenanceCost…).</summary>
    public string? Sources { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

/// <summary>Monthly budget for an income or expense account, optionally for one cost centre.</summary>
public sealed class Budget
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public Guid AccountId { get; set; }
    public Guid? CostCentreId { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>Year-end close: income and expense moved to retained earnings and the year's months locked.</summary>
public sealed class YearClosing : Entity
{
    public YearClosing() { }
    public YearClosing(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public int Year { get; set; }
    public ClosingStatus Status { get; set; } = ClosingStatus.Closed;
    public decimal NetProfit { get; set; }
    public DateTimeOffset ClosedAt { get; set; }
    public string ClosedByName { get; set; } = string.Empty;
    public DateTimeOffset? ReopenedAt { get; set; }
    public string? ReopenedByName { get; set; }
    public string? ReopenReason { get; set; }
}

public sealed class Supplier : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Tin { get; set; }
    public string? ContactName { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? MomoNumber { get; set; }
    public string? BankDetails { get; set; }
    public int PaymentTermsDays { get; set; } = 30;
    public Guid? DefaultExpenseAccountId { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

public sealed class SupplierBill : AuditableEntity, IBranchScoped
{
    public SupplierBill() { }
    public SupplierBill(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    /// <summary>The supplier's own invoice number.</summary>
    public string? SupplierRef { get; set; }
    public DateOnly BillDate { get; set; }
    public DateOnly DueDate { get; set; }
    public decimal Subtotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal Total { get; set; }
    public decimal AmountPaid { get; set; }
    public BillStatus Status { get; set; } = BillStatus.Open;
    public Guid? JournalId { get; set; }
    public string? Notes { get; set; }
    public string? VoidReason { get; set; }
    public List<SupplierBillLine> Lines { get; set; } = new();
    public List<BillPayment> Payments { get; set; } = new();
}

public sealed class SupplierBillLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BillId { get; set; }
    public SupplierBill Bill { get; set; } = null!;
    public Guid AccountId { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    /// <summary>Input VAT/levies on the line, recoverable (posted to the input tax account).</summary>
    public decimal TaxAmount { get; set; }
}

public sealed class BillPayment
{
    public Guid Id { get; set; }
    public Guid BillId { get; set; }
    public SupplierBill Bill { get; set; } = null!;
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public Guid PaidFromAccountId { get; set; }
    public string? Reference { get; set; }
    public Guid? JournalId { get; set; }
    public DateTimeOffset PaidAt { get; set; }
    public Guid? PaidBy { get; set; }
}

public sealed class PettyCashVoucher : Entity, IBranchScoped
{
    public PettyCashVoucher() { }
    public PettyCashVoucher(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid FundAccountId { get; set; }
    public DateOnly Date { get; set; }
    public string Payee { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Guid ExpenseAccountId { get; set; }
    public decimal Amount { get; set; }
    public string? ReceiptRef { get; set; }
    public VoucherStatus Status { get; set; } = VoucherStatus.Pending;
    public DateTimeOffset RequestedAt { get; set; }
    public Guid? RequestedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public string? RejectReason { get; set; }
    public Guid? JournalId { get; set; }
}

/// <summary>A line of a bank (or MoMo) statement, matched to book lines on the same account.</summary>
public sealed class BankStatementLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid AccountId { get; set; }
    public DateOnly Date { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? Reference { get; set; }
    /// <summary>+ money in, − money out.</summary>
    public decimal Amount { get; set; }
    public bool Matched { get; set; }
    public DateTimeOffset ImportedAt { get; set; }
    public Guid? ImportedBy { get; set; }
    public Guid? ReconciliationId { get; set; }
}

public sealed class BankReconciliation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid AccountId { get; set; }
    public DateOnly StatementDate { get; set; }
    public decimal StatementBalance { get; set; }
    public decimal BookBalance { get; set; }
    public decimal UnpresentedPayments { get; set; }
    public decimal UncreditedReceipts { get; set; }
    public DateTimeOffset CompletedAt { get; set; }
    public Guid? CompletedBy { get; set; }
}

/// <summary>How far an automatic poster has got (stock windows, audited dates).</summary>
public sealed class AutoPostState
{
    public string Key { get; set; } = string.Empty;
    public DateTimeOffset Watermark { get; set; }
    public DateOnly? LastDate { get; set; }
}
