export type AccountType = 'Asset' | 'Liability' | 'Equity' | 'Revenue' | 'Expense'
export type AccountSubType = 'None' | 'Cash' | 'Bank' | 'MobileMoney' | 'PettyCash' | 'Receivable' | 'Payable' | 'Tax' | 'Inventory' | 'CostOfSales'
export type JournalStatus = 'Draft' | 'Posted' | 'Reversed'
export type BillStatus = 'Open' | 'PartPaid' | 'Paid' | 'Void'
export type VoucherStatus = 'Pending' | 'Approved' | 'Rejected'

export interface Account { id: string; code: string; name: string; type: AccountType; subType: AccountSubType; parentId?: string | null; isGroup: boolean; isActive: boolean; isSystem: boolean; description?: string | null; balance: number }
export interface Mapping { key: string; label: string; group: string; accountId?: string | null; accountCode?: string | null; accountName?: string | null }
export interface JournalLine { id: string; accountId: string; accountCode: string; accountName: string; debit: number; credit: number; description?: string | null; outletId?: string | null; partyType?: string | null; partyId?: string | null; partyName?: string | null; matched: boolean; costCentreId?: string | null }
export interface Journal { id: string; number: string; date: string; originalDate?: string | null; source: string; sourceKey?: string | null; description: string; reference?: string | null; status: JournalStatus; total: number; createdAt: string; createdByName?: string | null; postedAt?: string | null; postedByName?: string | null; reversalOfId?: string | null; reversedById?: string | null; lines: JournalLine[] }
export interface JournalSummary { id: string; number: string; date: string; source: string; description: string; reference?: string | null; status: JournalStatus; total: number; createdAt: string }
export interface Paged<T> { items: T[]; total: number; page: number; pageSize: number }
export interface Period { year: number; month: number; status: 'Open' | 'Locked'; lockedAt?: string | null; lockedByName?: string | null; note?: string | null; journals: number }
export interface TrialBalance { from: string; to: string; rows: { accountId: string; code: string; name: string; type: AccountType; debit: number; credit: number }[]; totalDebit: number; totalCredit: number }
export interface LedgerRow { journalId: string; number: string; date: string; source: string; description: string; lineDescription?: string | null; partyName?: string | null; debit: number; credit: number; balance: number }
export interface Ledger { accountId: string; code: string; name: string; type: AccountType; from: string; to: string; opening: number; rows: LedgerRow[]; closing: number }
export interface AgingDoc { id: string; number: string; date: string; due: string; total: number; paid: number; balance: number; bucket: string }
export interface AgingRow { partyId: string; partyName: string; current: number; d30: number; d60: number; d90: number; over90: number; total: number; documents: AgingDoc[] }
export interface Supplier { id: string; code: string; name: string; tin?: string | null; contactName?: string | null; phone?: string | null; email?: string | null; address?: string | null; momoNumber?: string | null; bankDetails?: string | null; paymentTermsDays: number; defaultExpenseAccountId?: string | null; isActive: boolean; notes?: string | null; balance: number }
export interface Bill {
  id: string; number: string; supplierId: string; supplierName: string; supplierRef?: string | null; billDate: string; dueDate: string; subtotal: number; taxTotal: number; total: number; amountPaid: number; balance: number
  status: BillStatus; journalId?: string | null; notes?: string | null; overdue: boolean
  lines: { id: string; accountId: string; accountCode: string; accountName: string; description: string; amount: number; taxAmount: number }[]
  payments: { id: string; date: string; amount: number; paidFromAccountId: string; paidFrom: string; reference?: string | null; journalId?: string | null }[]
}
export interface Fund { accountId: string; code: string; name: string; balance: number; pending: number; pendingCount: number }
export interface Voucher { id: string; number: string; fundAccountId: string; fundName: string; date: string; payee: string; description: string; expenseAccountId: string; expenseAccount: string; amount: number; receiptRef?: string | null; status: VoucherStatus; requestedByName?: string | null; decidedByName?: string | null; rejectReason?: string | null; journalId?: string | null }
export interface StatementLine { id: string; date: string; description: string; reference?: string | null; amount: number; matched: boolean; bookLineIds: string[] }
export interface BookLine { id: string; journalId: string; number: string; date: string; description: string; amount: number; bankLineId?: string | null }
export interface BankWorkspace { accountId: string; accountName: string; bookBalance: number; statement: StatementLine[]; book: BookLine[]; lastReconciled?: string | null; lastStatementBalance?: number | null }
export interface Reconciliation { id: string; statementDate: string; statementBalance: number; bookBalance: number; unpresentedPayments: number; uncreditedReceipts: number; completedAt: string; completedByName?: string | null }

export const TYPE_ORDER: AccountType[] = ['Asset', 'Liability', 'Equity', 'Revenue', 'Expense']
export const SOURCE_LABEL: Record<string, string> = {
  Manual: 'Manual', Sales: 'POS sale', Refund: 'POS refund', CashSession: 'Drawer variance', FrontOffice: 'Front office', Stock: 'Stock', Bill: 'Supplier bill', BillPayment: 'Bill payment',
  BillVoid: 'Bill void', PettyCash: 'Petty cash', PettyCashTopUp: 'Petty cash top-up', Bank: 'Bank', Reversal: 'Reversal',
}
export const MONEY_SUBTYPES: AccountSubType[] = ['Cash', 'Bank', 'MobileMoney', 'PettyCash']

// ---- statements (Sprint 3.6) ----
export interface StatementLine { accountId: string | null; code: string; name: string; amount: number; compare: number | null; budget: number | null }
export interface StatementSection { key: string; title: string; lines: StatementLine[]; total: number; compareTotal: number | null; budgetTotal: number | null }
export interface IncomeStatement {
  from: string; to: string; compareFrom: string | null; compareTo: string | null; costCentreId: string | null; costCentre: string | null; hasBudget: boolean
  revenue: StatementSection; costOfSales: StatementSection; expenses: StatementSection
  grossProfit: number; grossProfitCompare: number | null; grossProfitBudget: number | null; netProfit: number; netProfitCompare: number | null; netProfitBudget: number | null
  grossMarginPercent: number | null; netMarginPercent: number | null
}
export interface BalanceSheet {
  asOf: string; compareAsOf: string | null; currentAssets: StatementSection; nonCurrentAssets: StatementSection; liabilities: StatementSection; equity: StatementSection
  totalAssets: number; totalAssetsCompare: number | null; totalLiabilitiesAndEquity: number; totalLiabilitiesAndEquityCompare: number | null; balanced: boolean
}
export interface CashFlow { from: string; to: string; operating: StatementSection; investing: StatementSection; financing: StatementSection; netChange: number; openingCash: number; closingCash: number; cashAccounts: StatementLine[]; netProfit: number }
export interface DepartmentRow { costCentreId: string | null; code: string; name: string; revenue: number; costOfSales: number; expenses: number; profit: number; budget: number | null; marginPercent: number | null }
export interface Departments { from: string; to: string; rows: DepartmentRow[]; revenue: number; profit: number }
export interface CostCentre { id: string; code: string; name: string; outletId: string | null; sources: string[]; isActive: boolean; notes: string | null }
export interface BudgetRow { accountId: string; code: string; name: string; type: AccountType; months: number[]; total: number; lastYearActual: number }
export interface Budget { year: number; costCentreId: string | null; rows: BudgetRow[] }
export interface YearClosing { id: string; year: number; status: 'Closed' | 'Reopened'; netProfit: number; closedAt: string; closedByName: string; reopenedAt: string | null; reopenedByName: string | null; reopenReason: string | null }
export interface YearStatus { year: number; closed: boolean; revenue: number; expenses: number; netProfit: number; lockedMonths: number; drafts: number; closedAt: string | null; closedByName: string | null; canClose: boolean; blocker: string | null; history: YearClosing[] }
