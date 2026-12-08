export type RentPeriod = 'Monthly' | 'Quarterly' | 'Annual'
export type ContractStatus = 'Active' | 'Terminated'
export type MeterKind = 'Electricity' | 'Water' | 'Gas'
export type StatementStatus = 'Draft' | 'Issued' | 'Settled' | 'Cancelled'

export interface Ref { id: string; name: string }

export interface Contract {
  id: string; vendorId: string; number: string; startDate: string; endDate: string | null; rent: number; rentPeriod: RentPeriod; monthlyRent: number
  revenueSharePercent: number; minimumMonthlyCommission: number; commissionOnNetSales: boolean; securityDeposit: number; status: ContractStatus
  terminatedOn: string | null; notes: string | null; currentlyActive: boolean; daysToExpiry: number | null
}

export interface VendorSummary {
  id: string; code: string; name: string; businessType: string; contactName: string | null; phone: string | null; isActive: boolean
  outlets: Ref[]; contract: Contract | null; balance: number; lastStatementTo: string | null
}

export interface DocumentInfo { id: string; name: string; kind: string; contentType: string; size: number; expiresOn: string | null; uploadedAt: string }

export interface Meter {
  id: string; vendorId: string; kind: MeterKind; serial: string; unit: string; rate: number; fixedCharge: number; initialReading: number; isActive: boolean
  lastReading: number | null; lastReadingDate: string | null
}

export interface Vendor {
  id: string; code: string; name: string; businessType: string; contactName: string | null; phone: string | null; email: string | null; tin: string | null
  bankName: string | null; bankAccount: string | null; momoNumber: string | null; isActive: boolean; notes: string | null
  outlets: Ref[]; users: Ref[]; contracts: Contract[]; documents: DocumentInfo[]; meters: Meter[]; balance: number
}

export interface Reading {
  id: string; meterId: string; serial: string; kind: MeterKind; vendorId: string; vendorName: string; date: string; reading: number; previous: number
  units: number; rate: number; amount: number; billed: boolean; note: string | null
}

export interface Charge { id: string; vendorId: string; vendorName: string; date: string; description: string; amount: number; billed: boolean }

export interface StatementLine { kind: string; description: string; amount: number }
export interface SettlementInfo { id: string; number: string; date: string; amount: number; accountId: string; reference: string | null; recordedByName: string }

export interface Statement {
  id: string; number: string; vendorId: string; vendorName: string; periodFrom: string; periodTo: string; bills: number; sales: number; refunds: number; taxes: number
  commissionBase: number; commissionPercent: number; commission: number; rent: number; utilities: number; otherCharges: number; net: number; settled: number
  outstanding: number; status: StatementStatus; preparedAt: string; preparedByName: string; issuedAt: string | null; issuedByName: string | null
  lines: StatementLine[]; settlements: SettlementInfo[]
}

export interface SalesDay { date: string; outletId: string; outlet: string; bills: number; sales: number; refunds: number }

export interface Performance {
  vendorId: string; code: string; name: string; businessType: string; bills: number; sales: number; averageBill: number; commission: number; rent: number
  utilities: number; hotelIncome: number; previousSales: number; growthPercent: number | null; balance: number
}

export interface Portal { vendor: Vendor; sales: SalesDay[]; statements: Statement[]; readings: Reading[]; charges: Charge[] }

export interface MoneyAccount { id: string; code: string; name: string; type: string; subType: string }
