export type EventKind = 'Wedding' | 'Conference' | 'Party' | 'Meeting' | 'Funeral' | 'Outdoor' | 'Other'
export type EventStatus = 'Enquiry' | 'Quoted' | 'Confirmed' | 'Invoiced' | 'Cancelled'
export type LineCategory = 'Venue' | 'Catering' | 'Beverage' | 'Equipment' | 'Decor' | 'Staff' | 'Accommodation' | 'Other'
export const KINDS: EventKind[] = ['Wedding', 'Conference', 'Party', 'Meeting', 'Funeral', 'Outdoor', 'Other']
export const CATEGORIES: LineCategory[] = ['Venue', 'Catering', 'Beverage', 'Equipment', 'Decor', 'Staff', 'Accommodation', 'Other']

export interface Settings { depositPercent: number; quoteValidDays: number; pricesIncludeTax: boolean; balanceDueDays: number; taxes: { code: string; name: string; rate: number }[] }
export interface Venue { id: string; code: string; name: string; capacitySeated: number; capacityStanding: number; hourlyRate: number; halfDayRate: number; fullDayRate: number; bufferMinutes: number; isActive: boolean; notes: string | null }
export interface PackageItem { category: LineCategory; description: string; qty: number; unitPrice: number; perGuest: boolean }
export interface Package { id: string; name: string; kind: EventKind; description: string | null; minimumGuests: number; isActive: boolean; pricePerGuest: number; fixedPrice: number; items: PackageItem[] }
export interface EventSummary {
  id: string; number: string; title: string; kind: EventKind; status: EventStatus; clientName: string; clientCompany: string | null; guests: number; startAt: string; endAt: string; venues: string[]
  total: number; paid: number; balance: number; depositRequired: number; depositMet: boolean; overdue: number; invoiceNumber: string | null
}
export interface EventVenue { id: string; venueId: string; venue: string; startAt: string; endAt: string; layout: string | null }
export interface EventLine { id: string; category: LineCategory; description: string; qty: number; unitPrice: number; perGuest: boolean; amount: number }
export interface EventStaff { id: string; name: string; role: string; userId: string | null; hours: number; cost: number }
export interface Instalment { id: string; label: string; dueDate: string; amount: number; paidTowards: number; overdue: boolean }
export interface Payment { id: string; number: string; date: string; amount: number; accountId: string; reference: string | null; kind: string; recordedByName: string; gatewayChargeId?: string | null }
export interface Expense { id: string; date: string; category: LineCategory; description: string; amount: number; posted: boolean; recordedByName: string }
export interface Profit { revenue: number; expenses: number; staffCost: number; profit: number; marginPercent: number | null; perGuestRevenue: number; byCategory: { category: LineCategory; revenue: number; cost: number }[] }
export interface EventDetail {
  summary: EventSummary; clientPhone: string | null; clientEmail: string | null; clientTin: string | null; finalGuests: number | null; packageId: string | null; notes: string | null
  pricesIncludeTax: boolean; subtotal: number; discount: number; net: number; taxes: { code: string; name: string; rate: number; amount: number }[]; taxTotal: number
  quoteValidUntil: string | null; quotedAt: string | null; confirmedAt: string | null; invoicedAt: string | null; cancelledReason: string | null; cancellationFee: number; createdByName: string
  venueBookings: EventVenue[]; lines: EventLine[]; staff: EventStaff[]; instalments: Instalment[]; payments: Payment[]; expenses: Expense[]; profit: Profit
  guestId?: string | null
}
export interface CalendarEntry { eventId: string; number: string; title: string; status: EventStatus; venueId: string; venue: string; startAt: string; endAt: string; guests: number; clientName: string }
export interface Availability { venueId: string; venue: string; free: boolean; clashWith: string | null; suggestedCharge: number; capacitySeated: number; capacityStanding: number }
export interface Dashboard {
  enquiries: number; quoted: number; confirmed: number; thisMonth: number; pipelineValue: number; depositsHeld: number; receivable: number; overdueInstalments: number
  upcoming: EventSummary[]; needAction: EventSummary[]
}
export interface MoneyAccount { id: string; code: string; name: string }
