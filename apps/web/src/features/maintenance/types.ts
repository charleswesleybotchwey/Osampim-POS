export type AssetStatus = 'InService' | 'UnderRepair' | 'Retired' | 'Disposed'
export type TicketPriority = 'Low' | 'Normal' | 'High' | 'Urgent'
export type TicketStatus = 'Open' | 'Assigned' | 'InProgress' | 'OnHold' | 'Resolved' | 'Closed' | 'Cancelled'
export type UtilityKind = 'Electricity' | 'Water' | 'Gas' | 'GeneratorHours' | 'Other'

export interface Settings { categories: string[]; responseHours: Record<string, number>; scheduleLeadDays: number }
export interface Room { id: string; number: string; floor: number; roomType: string; isOccupied: boolean }
export interface Person { id: string; name: string }
export interface MoneyAccount { id: string; code: string; name: string; subType: string }

export interface Asset {
  id: string; branchId: string; code: string; name: string; category: string; location: string | null; roomId: string | null; roomNumber: string | null; serial: string | null
  make: string | null; model: string | null; supplier: string | null; purchaseDate: string | null; cost: number; salvageValue: number; usefulLifeMonths: number
  depreciationStart: string | null; monthlyDepreciation: number; accumulatedDepreciation: number; bookValue: number; depreciatedTo: string | null; warrantyUntil: string | null
  underWarranty: boolean; status: AssetStatus; disposedOn: string | null; disposalProceeds: number; meterUnit: string | null; currentMeter: number; isCritical: boolean
  notes: string | null; openTickets: number; repairCost: number
}
export interface AssetHistory { asset: Asset; tickets: TicketSummary[]; schedules: Schedule[]; fuel: Fuel[]; depreciation: { year: number; month: number; amount: number }[] }
export interface DepLine { assetId: string; code: string; name: string; amount: number; months: number; bookValueAfter: number }
export interface DepPreview { year: number; month: number; total: number; lines: DepLine[]; alreadyPosted: boolean }
export interface DepRun { id: string; year: number; month: number; total: number; assets: number; postedAt: string; postedByName: string; lines: DepLine[] }

export interface TicketSummary {
  id: string; number: string; title: string; category: string; priority: TicketPriority; status: TicketStatus; location: string | null; roomNumber: string | null; assetId: string | null
  assetName: string | null; assignedToName: string | null; reportedByName: string; reportedAt: string; dueAt: string | null; overdue: boolean; roomBlocked: boolean; blockedUntil: string | null
  photos: number; totalCost: number; preventive: boolean
}
export interface TicketLog { at: string; byName: string; kind: string; text: string; minutes: number; amount: number }
export interface TicketPart { id: string; itemName: string; qty: number; amount: number; stockDocumentNumber: string; issuedAt: string }
export interface Photo { id: string; name: string; contentType: string; uploadedAt: string }
export interface Ticket {
  summary: TicketSummary; description: string | null; roomId: string | null; assignedTo: string | null; startedAt: string | null; resolvedAt: string | null; closedAt: string | null
  resolution: string | null; labourMinutes: number; labourCost: number; partsCost: number; externalCost: number; photoList: Photo[]; log: TicketLog[]; parts: TicketPart[]
}
export interface CategoryCount { category: string; open: number; closed30: number; cost30: number; averageHoursToResolve: number | null }
export interface Dashboard {
  open: number; overdue: number; urgent: number; unassigned: number; roomsBlocked: number; schedulesDue: number; warrantiesEnding: number; costThisMonth: number
  attention: TicketSummary[]; byCategory: CategoryCount[]
}
export interface Schedule {
  id: string; assetId: string | null; assetName: string | null; title: string; instructions: string | null; category: string; priority: TicketPriority; everyDays: number; everyMeter: number
  nextDue: string; lastDone: string | null; lastMeter: number; assignedTo: string | null; assignedToName: string | null; isActive: boolean; due: boolean; openTicketId: string | null; openTicketNumber: string | null
}
export interface UtilityMeter {
  id: string; name: string; kind: UtilityKind; unit: string; rate: number; initialReading: number; isActive: boolean; lastReading: number | null; lastDate: string | null
  unitsThisMonth: number; unitsLastMonth: number; costThisMonth: number
}
export interface UtilityReading { id: string; meterId: string; meter: string; unit: string; date: string; reading: number; previous: number; units: number; cost: number; perDay: number | null; note: string | null; recordedByName: string }
export interface Fuel {
  id: string; assetId: string; assetName: string; meterUnit: string | null; date: string; litres: number; unitPrice: number; amount: number; meter: number; consumption: number | null
  supplier: string | null; posted: boolean; note: string | null; recordedByName: string
}
export interface StockItem { id: string; sku: string; name: string; baseUnit: string; lastCost: number }
export interface StockLocation { id: string; code: string; name: string; isDefault: boolean }
