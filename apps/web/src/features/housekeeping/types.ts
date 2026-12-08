import type { HousekeepingStatus } from '@/features/frontdesk/types'

export type HkTaskKind = 'Departure' | 'Stayover' | 'Touchup' | 'Deep' | 'Turndown'
export type HkTaskStatus = 'Pending' | 'InProgress' | 'Cleaned' | 'Passed' | 'Skipped'
export type LostItemStatus = 'Stored' | 'Returned' | 'Disposed'
export type LaundryStatus = 'Received' | 'Processing' | 'Ready' | 'Delivered' | 'Cancelled'
export type LaundryServiceKind = 'Wash' | 'DryClean' | 'Press'
export type LinenState = 'Store' | 'Floors' | 'Laundry'
export type LinenMoveKind = 'Purchase' | 'Issue' | 'Soiled' | 'Laundered' | 'Discard'

export interface HkTaskItem { id: string; label: string; done: boolean }
export interface HkTask {
  id: string; roomId: string; roomNumber: string; floor: number; roomType: string; date: string; kind: HkTaskKind; status: HkTaskStatus; priority: boolean
  assignedTo?: string | null; assignedName?: string | null; startedAt?: string | null; cleanedAt?: string | null; inspectedAt?: string | null; inspectorName?: string | null
  inspectionNote?: string | null; failCount: number; skipReason?: string | null; notes?: string | null; doNotDisturb: boolean; occupied: boolean; guestName?: string | null; items: HkTaskItem[]
}
export interface HkRoom {
  roomId: string; number: string; floor: number; roomType: string; housekeeping: HousekeepingStatus; occupied: boolean; doNotDisturb: boolean; dndSince?: string | null
  block?: string | null; arrivalToday: boolean; departureToday: boolean; guestName?: string | null; stayId?: string | null; task?: HkTask | null
}
export interface HkBoard { date: string; rooms: HkRoom[]; dirty: number; clean: number; inspected: number; pending: number; inProgress: number; awaitingInspection: number }
export interface Staff { id: string; name: string; jobs: number; credits: number; done: number }
export interface Checklist { kind: HkTaskKind; items: string[] }
export interface MinibarItem { id: string; name: string; price: number; par: number; sortOrder: number; isActive: boolean }
export interface MinibarCharge { id: string; roomNumber: string; folioId: string; total: number; postedAt: string; postedByName?: string | null; lines: { itemId: string; name: string; qty: number; price: number }[] }
export interface MinibarConsumption { itemId: string; name: string; qty: number; amount: number }
export interface LostItem {
  id: string; number: string; foundOn: string; roomId?: string | null; roomNumber?: string | null; place?: string | null; description: string; category: string; foundBy: string
  storedAt?: string | null; status: LostItemStatus; guestName?: string | null; contactPhone?: string | null; returnedTo?: string | null; returnedAt?: string | null; notes?: string | null; daysHeld: number
}
export interface LaundryPrice { id: string; name: string; washPrice?: number | null; dryCleanPrice?: number | null; pressPrice?: number | null; sortOrder: number; isActive: boolean }
export interface LaundryLine { id: string; itemName: string; service: LaundryServiceKind; qty: number; unitPrice: number; amount: number; note?: string | null }
export interface LaundryOrder {
  id: string; number: string; roomId: string; roomNumber: string; stayId: string; folioId: string; guestName: string; status: LaundryStatus; express: boolean
  receivedAt: string; dueAt: string; readyAt?: string | null; deliveredAt?: string | null; subtotal: number; expressCharge: number; total: number; notes?: string | null; overdue: boolean; lines: LaundryLine[]
}
export interface LinenType { id: string; name: string; parPerRoom: number; sortOrder: number; isActive: boolean }
export interface LinenSummary { linenTypeId: string; name: string; parPerRoom: number; store: number; floors: number; laundry: number; discarded: number; inCirculation: number; required: number; shortage: number }
export interface LinenMovement { id: string; linenTypeId: string; linenType: string; kind: LinenMoveKind; fromState?: LinenState | null; qty: number; note?: string | null; at: string; byName?: string | null }

export const KIND_LABEL: Record<HkTaskKind, string> = { Departure: 'Departure clean', Stayover: 'Stay-over', Touchup: 'Touch-up', Deep: 'Deep clean', Turndown: 'Turndown' }
export const STATUS_LABEL: Record<HkTaskStatus, string> = { Pending: 'To do', InProgress: 'Cleaning', Cleaned: 'Awaiting inspection', Passed: 'Inspected', Skipped: 'Skipped' }
export const SERVICE_LABEL: Record<LaundryServiceKind, string> = { Wash: 'Wash & iron', DryClean: 'Dry clean', Press: 'Press only' }
export const LOST_CATEGORIES = ['Electronics', 'Clothing', 'Jewellery', 'Documents', 'Money / cards', 'Accessories', 'Toiletries', 'Other']
