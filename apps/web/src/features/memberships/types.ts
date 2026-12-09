// Sprint 5.1 — guest memberships (mirrors Osampim.Modules.Memberships.Services).
export type MemberStatus = 'Pending' | 'Active' | 'PastDue' | 'Lapsed' | 'Cancelled'
export type InvoiceStatus = 'Open' | 'Paid' | 'Void'

export interface Plan {
  id: string; code: string; name: string; description: string | null; price: number; joiningFee: number; periodMonths: number; visitsPerPeriod: number
  benefits: string[]; isActive: boolean; sortOrder: number; members: number; facilityIds: string[]
}
export interface MemberRow {
  id: string; number: string; code: string; fullName: string; phone: string | null; email: string | null; planId: string; planName: string; status: MemberStatus
  paidThrough: string | null; autoRenew: boolean; branchId: string; balance: number
}
export interface Invoice {
  id: string; number: string; periodFrom: string; periodTo: string; amount: number; joiningFee: number; total: number; paid: number; status: InvoiceStatus; dueOn: string
  createdAt: string; reminderSentAt: string | null
}
export interface Payment { id: string; number: string; invoiceId: string; date: string; amount: number; method: string; reference: string | null; recordedAt: string; recordedByName: string }
export interface Visit { id: string; at: string; facility: string | null; byName: string }
export interface MemberDetail {
  member: MemberRow; guestId: string | null; joinedOn: string; periodFrom: string | null; notes: string | null; createdAt: string; createdByName: string
  cancelledAt: string | null; cancelReason: string | null; visitsUsed: number; visitsLeft: number | null; invoices: Invoice[]; payments: Payment[]; visits: Visit[]
}
export interface CheckInResult {
  member: MemberRow | null; planName: string; allowed: boolean; reason: string | null; warning: string | null; visitsLeft: number | null; visit: Visit | null
  dayPass: DayPass | null; facilityName: string | null
}
// Sprint 5.5 — facilities and day passes.
export interface Facility {
  id: string; code: string; name: string; description: string | null; dayPassEnabled: boolean; dayPassPrice: number; isActive: boolean; sortOrder: number
  staffIds: string[]; visitsToday: number
}
export interface DayPass {
  id: string; number: string; code: string; facilityId: string; facilityName: string; fullName: string; phone: string | null; validOn: string; price: number; method: string
  reference: string | null; soldAt: string; soldByName: string; usedAt: string | null; usedByName: string | null; voidedAt: string | null; voidReason: string | null
}
export interface Desk { facilities: Facility[]; restricted: boolean; accounts: MoneyAccount[]; canSell: boolean; canManage: boolean }
export interface Summary { active: number; pastDue: number; lapsed: number; pending: number; cancelled: number; dueThisWeek: number; outstanding: number; collectedThisMonth: number; visitsToday: number }
export interface MoneyAccount { id: string; code: string; name: string; type: string; subType: string }

export const STATUS_LABEL: Record<MemberStatus, string> = { Pending: 'Awaiting payment', Active: 'Active', PastDue: 'Renewal due', Lapsed: 'Lapsed', Cancelled: 'Cancelled' }
export const PERIOD_LABEL: Record<number, string> = { 1: 'Monthly', 3: 'Quarterly', 6: 'Half-yearly', 12: 'Yearly' }
