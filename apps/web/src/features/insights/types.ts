// Sprint 5.2 — insights (mirrors Osampim.Modules.Intelligence.Services).
export interface AiSettings {
  provider: 'None' | 'Anthropic' | 'OpenAI'; apiKeyHint: string | null; model: string | null; baseUrl: string | null; shareNames: boolean
  briefEnabled: boolean; briefEmails: string[]; briefHour: number; maxChangePercent: number; aiReady: boolean; updatedAt: string | null; updatedByName: string | null
}
export interface Brief { id: string; branchId: string; date: string; source: string; text: string; createdAt: string; sentAt: string | null }
export interface Turn { id: string; question: string; answer: string; source: string; createdAt: string; userName: string }
export interface DayValue { date: string; value: number }
export interface ForecastDay { date: string; expected: number; low: number; high: number; basis: number }
export interface Demand { takings: DayValue[]; takingsForecast: ForecastDay[]; sales: DayValue[]; salesForecast: ForecastDay[]; currency: string }
export interface NightType { roomTypeId: string; roomType: string; rooms: number; onBooks: number; rate: number; forecast: number }
export interface Night { night: string; rooms: number; onBooks: number; onBooksPercent: number; forecast: number; types: NightType[] }
export interface Occupancy { nights: Night[]; past: DayValue[] }
export interface Reorder { itemId: string; sku: string; name: string; group: string | null; unit: string; onHand: number; onOrder: number; dailyUse: number; daysLeft: number | null; suggestedQty: number; estimatedCost: number; reason: string }
export type SuggestionStatus = 'Open' | 'Applied' | 'Dismissed' | 'Expired'
export interface Price { id: string; roomTypeId: string; roomType: string; night: string; currentRate: number; suggestedRate: number; changePercent: number; occupancy: number; onBooks: number; rooms: number; reason: string; status: SuggestionStatus; createdAt: string; decidedAt: string | null; decidedByName: string | null }
export type FlagStatus = 'Open' | 'Cleared' | 'Confirmed'
export interface Flag { id: string; date: string; userId: string; userName: string; kind: string; label: string; severity: 'Info' | 'Warning' | 'High'; value: number; peerValue: number; detail: string; status: FlagStatus; reviewNote: string | null; reviewedAt: string | null; reviewedByName: string | null }
export interface InvoiceLine { description: string; qty: number; unitPrice: number; amount: number; taxAmount: number }
export interface InvoiceDraft { supplierName: string | null; supplierTin: string | null; invoiceNumber: string | null; invoiceDate: string | null; dueDate: string | null; currency: string | null; lines: InvoiceLine[]; subtotal: number | null; tax: number | null; total: number | null; notes: string | null }
export type ScanStatus = 'Read' | 'Failed' | 'Billed' | 'Discarded'
export interface Scan { id: string; fileName: string; contentType: string; status: ScanStatus; method: string; draft: InvoiceDraft | null; supplierId: string | null; error: string | null; billId: string | null; billNumber: string | null; createdAt: string; createdByName: string }
export interface ScanOptions { suppliers: { id: string; code: string; name: string }[]; accounts: { id: string; code: string; name: string; type: string }[] }
