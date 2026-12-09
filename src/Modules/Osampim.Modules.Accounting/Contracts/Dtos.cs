using Osampim.Modules.Accounting.Domain;

namespace Osampim.Modules.Accounting.Dtos;

// ---- chart & mappings ----
public sealed record AccountDto(Guid Id, string Code, string Name, AccountType Type, AccountSubType SubType, Guid? ParentId, bool IsGroup, bool IsActive, bool IsSystem,
    string? Description, decimal Balance);
public sealed record SaveAccountRequest(string Code, string Name, AccountType Type, AccountSubType SubType, Guid? ParentId, bool IsGroup, bool IsActive = true, string? Description = null);
public sealed record MappingDto(string Key, string Label, string Group, Guid? AccountId, string? AccountCode, string? AccountName);
public sealed record SaveMappingsRequest(Dictionary<string, Guid?> Mappings);

// ---- journals ----
public sealed record JournalLineDto(Guid Id, Guid AccountId, string AccountCode, string AccountName, decimal Debit, decimal Credit, string? Description, Guid? OutletId,
    string? PartyType, Guid? PartyId, string? PartyName, bool Matched, Guid? CostCentreId = null);
public sealed record JournalDto(Guid Id, string Number, DateOnly Date, DateOnly? OriginalDate, string Source, string? SourceKey, string Description, string? Reference, JournalStatus Status,
    decimal Total, DateTimeOffset CreatedAt, string? CreatedByName, DateTimeOffset? PostedAt, string? PostedByName, Guid? ReversalOfId, Guid? ReversedById, IReadOnlyList<JournalLineDto> Lines);
public sealed record JournalSummaryDto(Guid Id, string Number, DateOnly Date, string Source, string Description, string? Reference, JournalStatus Status, decimal Total, DateTimeOffset CreatedAt);
public sealed record ManualLineRequest(Guid AccountId, decimal Debit, decimal Credit, string? Description, string? PartyType = null, Guid? PartyId = null, string? PartyName = null, Guid? CostCentreId = null);
public sealed record SaveJournalRequest(DateOnly Date, string Description, string? Reference, List<ManualLineRequest> Lines);
public sealed record ReverseRequest(DateOnly? Date, string Reason);
public sealed record Paged<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

// ---- periods ----
public sealed record PeriodDto(int Year, int Month, PeriodStatus Status, DateTimeOffset? LockedAt, string? LockedByName, string? Note, int Journals);
public sealed record LockPeriodRequest(bool Locked, string? Note);

// ---- reports ----
public sealed record TrialBalanceRow(Guid AccountId, string Code, string Name, AccountType Type, decimal Debit, decimal Credit);
public sealed record TrialBalanceDto(DateOnly From, DateOnly To, IReadOnlyList<TrialBalanceRow> Rows, decimal TotalDebit, decimal TotalCredit);
public sealed record LedgerRow(Guid JournalId, string Number, DateOnly Date, string Source, string Description, string? LineDescription, string? PartyName, decimal Debit, decimal Credit, decimal Balance);
public sealed record LedgerDto(Guid AccountId, string Code, string Name, AccountType Type, DateOnly From, DateOnly To, decimal Opening, IReadOnlyList<LedgerRow> Rows, decimal Closing);
public sealed record AgingRow(Guid PartyId, string PartyName, decimal Current, decimal D30, decimal D60, decimal D90, decimal Over90, decimal Total, IReadOnlyList<AgingDoc> Documents);
public sealed record AgingDoc(Guid Id, string Number, DateOnly Date, DateOnly Due, decimal Total, decimal Paid, decimal Balance, string Bucket);

// ---- payables ----
public sealed record SupplierDto(Guid Id, string Code, string Name, string? Tin, string? ContactName, string? Phone, string? Email, string? Address, string? MomoNumber, string? BankDetails,
    int PaymentTermsDays, Guid? DefaultExpenseAccountId, bool IsActive, string? Notes, decimal Balance);
public sealed record SaveSupplierRequest(string Code, string Name, string? Tin, string? ContactName, string? Phone, string? Email, string? Address, string? MomoNumber, string? BankDetails,
    int PaymentTermsDays, Guid? DefaultExpenseAccountId, bool IsActive = true, string? Notes = null);
public sealed record BillLineRequest(Guid AccountId, string Description, decimal Amount, decimal TaxAmount);
public sealed record CreateBillRequest(Guid Id, Guid SupplierId, string? SupplierRef, DateOnly BillDate, DateOnly? DueDate, List<BillLineRequest> Lines, string? Notes);
public sealed record BillLineDto(Guid Id, Guid AccountId, string AccountCode, string AccountName, string Description, decimal Amount, decimal TaxAmount);
public sealed record BillPaymentDto(Guid Id, DateOnly Date, decimal Amount, Guid PaidFromAccountId, string PaidFrom, string? Reference, Guid? JournalId);
public sealed record BillDto(Guid Id, string Number, Guid SupplierId, string SupplierName, string? SupplierRef, DateOnly BillDate, DateOnly DueDate, decimal Subtotal, decimal TaxTotal,
    decimal Total, decimal AmountPaid, decimal Balance, BillStatus Status, Guid? JournalId, string? Notes, bool Overdue, IReadOnlyList<BillLineDto> Lines, IReadOnlyList<BillPaymentDto> Payments);
public sealed record PayBillRequest(Guid Id, DateOnly? Date, decimal Amount, Guid PaidFromAccountId, string? Reference);
public sealed record VoidBillRequest(string Reason);

// ---- petty cash ----
public sealed record FundDto(Guid AccountId, string Code, string Name, decimal Balance, decimal Pending, int PendingCount);
public sealed record VoucherDto(Guid Id, string Number, Guid FundAccountId, string FundName, DateOnly Date, string Payee, string Description, Guid ExpenseAccountId, string ExpenseAccount,
    decimal Amount, string? ReceiptRef, VoucherStatus Status, string? RequestedByName, string? DecidedByName, string? RejectReason, Guid? JournalId);
public sealed record CreateVoucherRequest(Guid Id, Guid FundAccountId, DateOnly? Date, string Payee, string Description, Guid ExpenseAccountId, decimal Amount, string? ReceiptRef);
public sealed record DecideVoucherRequest(bool Approve, string? Reason);
public sealed record TopUpRequest(Guid Id, Guid FundAccountId, Guid FromAccountId, decimal Amount, DateOnly? Date, string? Reference);

// ---- bank ----
public sealed record StatementLineRequest(DateOnly Date, string Description, string? Reference, decimal Amount);
public sealed record ImportStatementRequest(List<StatementLineRequest> Lines);
public sealed record StatementLineDto(Guid Id, DateOnly Date, string Description, string? Reference, decimal Amount, bool Matched, IReadOnlyList<Guid> BookLineIds);
public sealed record BookLineDto(Guid Id, Guid JournalId, string Number, DateOnly Date, string Description, decimal Amount, Guid? BankLineId);
public sealed record BankWorkspaceDto(Guid AccountId, string AccountName, decimal BookBalance, IReadOnlyList<StatementLineDto> Statement, IReadOnlyList<BookLineDto> Book,
    DateOnly? LastReconciled, decimal? LastStatementBalance);
public sealed record MatchRequest(Guid StatementLineId, List<Guid> BookLineIds);
public sealed record PostStatementLineRequest(Guid CounterAccountId, string? Description);
public sealed record ReconcileRequest(DateOnly StatementDate, decimal StatementBalance);
public sealed record ReconciliationDto(Guid Id, DateOnly StatementDate, decimal StatementBalance, decimal BookBalance, decimal UnpresentedPayments, decimal UncreditedReceipts,
    DateTimeOffset CompletedAt, string? CompletedByName);
public sealed record AutoPostResult(int Journals, IReadOnlyList<string> Notes);

// ---- statements (Sprint 3.6) ----
public sealed record StatementLine(Guid? AccountId, string Code, string Name, decimal Amount, decimal? Compare, decimal? Budget);
public sealed record StatementSection(string Key, string Title, IReadOnlyList<StatementLine> Lines, decimal Total, decimal? CompareTotal, decimal? BudgetTotal);
public sealed record IncomeStatementDto(DateOnly From, DateOnly To, DateOnly? CompareFrom, DateOnly? CompareTo, Guid? CostCentreId, string? CostCentre, bool HasBudget,
    StatementSection Revenue, StatementSection CostOfSales, StatementSection Expenses, decimal GrossProfit, decimal? GrossProfitCompare, decimal? GrossProfitBudget,
    decimal NetProfit, decimal? NetProfitCompare, decimal? NetProfitBudget, decimal? GrossMarginPercent, decimal? NetMarginPercent);
public sealed record BalanceSheetDto(DateOnly AsOf, DateOnly? CompareAsOf, StatementSection CurrentAssets, StatementSection NonCurrentAssets, StatementSection Liabilities, StatementSection Equity,
    decimal TotalAssets, decimal? TotalAssetsCompare, decimal TotalLiabilitiesAndEquity, decimal? TotalLiabilitiesAndEquityCompare, bool Balanced);
public sealed record CashFlowDto(DateOnly From, DateOnly To, StatementSection Operating, StatementSection Investing, StatementSection Financing, decimal NetChange, decimal OpeningCash,
    decimal ClosingCash, IReadOnlyList<StatementLine> CashAccounts, decimal NetProfit);
public sealed record DepartmentRow(Guid? CostCentreId, string Code, string Name, decimal Revenue, decimal CostOfSales, decimal Expenses, decimal Profit, decimal? Budget, decimal? MarginPercent);
public sealed record DepartmentsDto(DateOnly From, DateOnly To, IReadOnlyList<DepartmentRow> Rows, decimal Revenue, decimal Profit);

public sealed record CostCentreDto(Guid Id, string Code, string Name, Guid? OutletId, IReadOnlyList<string> Sources, bool IsActive, string? Notes);
public sealed record SaveCostCentreRequest(string Code, string Name, Guid? OutletId, IReadOnlyList<string>? Sources, bool IsActive, string? Notes);

public sealed record BudgetRow(Guid AccountId, string Code, string Name, AccountType Type, IReadOnlyList<decimal> Months, decimal Total, decimal LastYearActual);
public sealed record BudgetDto(int Year, Guid? CostCentreId, IReadOnlyList<BudgetRow> Rows);
public sealed record BudgetLineRequest(Guid AccountId, IReadOnlyList<decimal> Months);
public sealed record SaveBudgetRequest(int Year, Guid? CostCentreId, IReadOnlyList<BudgetLineRequest> Lines);
public sealed record SeedBudgetRequest(int Year, Guid? CostCentreId, int FromYear, decimal UpliftPercent);

public sealed record YearStatusDto(int Year, bool Closed, decimal Revenue, decimal Expenses, decimal NetProfit, int LockedMonths, int Drafts, DateTimeOffset? ClosedAt, string? ClosedByName,
    bool CanClose, string? Blocker, IReadOnlyList<YearClosingDto> History);
public sealed record YearClosingDto(Guid Id, int Year, ClosingStatus Status, decimal NetProfit, DateTimeOffset ClosedAt, string ClosedByName, DateTimeOffset? ReopenedAt, string? ReopenedByName, string? ReopenReason);
public sealed record ReopenYearRequest(string Reason);

// ---- Sprint 5.6: monthly tax return worksheet ----
public sealed record TaxMovement(Guid AccountId, bool InMonth, decimal Debit, decimal Credit);
/// <summary>Input = a tax paid on purchases that can be claimed back; otherwise a tax charged to customers and owed.</summary>
public sealed record TaxReturnLine(Guid AccountId, string Code, string Name, bool Input, decimal Opening, decimal Charged, decimal Cleared, decimal Closing);
public sealed record TaxReturnDto(int Year, int Month, DateOnly From, DateOnly To, decimal Revenue, IReadOnlyList<TaxReturnLine> Output, IReadOnlyList<TaxReturnLine> Input,
    decimal OutputCharged, decimal InputClaimable, decimal NetOwed);
