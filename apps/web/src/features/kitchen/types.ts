import type { OrderType } from '@/features/pos/types'

export type TicketStatus = 'New' | 'Preparing' | 'Ready' | 'Served'
export interface TicketItem { id: string; orderLineId: string; name: string; qty: number; modifiers?: string | null; notes?: string | null; done: boolean }
export interface Ticket {
  id: string; number: string; outletId: string; orderId: string; orderNumber: string; station: string; orderType: OrderType
  tableName?: string | null; customerName?: string | null; waiterName?: string | null; status: TicketStatus; rush: boolean; isVoid: boolean
  createdAt: string; startedAt?: string | null; readyAt?: string | null; servedAt?: string | null; items: TicketItem[]
}
export interface KitchenConfig { warnMinutes: number; lateMinutes: number }

/** Board order: rush first, then oldest first — the cook works top-left to bottom-right. */
export function sortTickets(a: Ticket, b: Ticket) {
  if (a.rush !== b.rush) return a.rush ? -1 : 1
  return a.createdAt.localeCompare(b.createdAt)
}

/** Merge a pushed ticket into the board list (replace by id, or add). */
export function upsertTicket(list: Ticket[], t: Ticket): Ticket[] {
  const i = list.findIndex((x) => x.id === t.id)
  if (i < 0) return [...list, t]
  const next = list.slice(); next[i] = t; return next
}

export function ageMinutes(t: Ticket, now: number) {
  const end = t.readyAt ? Date.parse(t.readyAt) : now
  return Math.max(0, (end - Date.parse(t.createdAt)) / 60_000)
}

export function urgency(t: Ticket, now: number, cfg: KitchenConfig): 'ok' | 'warn' | 'late' {
  if (t.status === 'Ready' || t.status === 'Served') return 'ok'
  const m = ageMinutes(t, now)
  return m >= cfg.lateMinutes ? 'late' : m >= cfg.warnMinutes ? 'warn' : 'ok'
}

export const ORDER_LABEL: Record<string, string> = { Retail: 'Counter', DineIn: 'Dine-in', Takeaway: 'Takeaway', Delivery: 'Delivery', RoomService: 'Room service', Tab: 'Bar tab' }
