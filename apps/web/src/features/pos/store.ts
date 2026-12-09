import { create } from 'zustand'
import { persist } from 'zustand/middleware'
import { uuid } from '@/lib/utils'
import { deviceNow } from '@/features/sync/engine'
import type { PriceLevel, Product } from '@/features/catalogue/types'
import type { DiscountType, OrderDto, OrderType } from './types'

export interface CartLine { id: string; productId: string; name: string; unitPrice: number; priceLevel: PriceLevel; qty: number; modifierIds: string[]; modifiers: { modifierId: string; name: string; priceDelta: number }[]; notes: string; discountType: DiscountType; discountValue: number; taxExempt: boolean; station?: string | null
  /** Already with the kitchen/bar; such a line can only be voided (with a reason), not removed. */
  sentQty?: number; promoName?: string | null; compReason?: string | null; isVoided?: boolean; voidReason?: string | null }

interface CartState {
  orderId: string
  localSeq: number
  localNumber: string | null
  serverNumber: string | null
  version: number | null
  openedAt: string
  type: OrderType
  priceLevel: PriceLevel
  customerName: string
  /** The guest's CRM profile (loyalty points, visit history); null for an anonymous bill. */
  customerId: string | null
  /** Coupon giving the order discount; the server checks it each time the bill is saved. */
  couponCode: string
  tableName: string
  tableId: string | null
  covers: number
  waiterId: string | null
  customerPhone: string
  deliveryAddress: string
  roomNumber: string
  notes: string
  discountType: DiscountType
  discountValue: number
  discountReason: string
  isQuotation: boolean
  /** Bar tab spending limit (null = none). */
  tabLimit: number | null
  lines: CartLine[]
  dirty: boolean
  /** Some of this order's steps are in the offline outbox (it may not exist on the server yet). */
  queued: boolean
  /** Payments already confirmed by the server (for an order resumed from the server). */
  amountPaid: number

  newOrder: (terminalCode?: string | null) => void
  /** weighedQty: kilograms from the scale (Sprint 5.3); a weighed item is always its own line. */
  addProduct: (p: Product, price: { amount: number; level: PriceLevel }, modifiers: CartLine['modifiers'], weighedQty?: number) => void
  setQty: (lineId: string, qty: number) => void
  removeLine: (lineId: string) => void
  voidLine: (lineId: string, reason: string) => void
  setLine: (lineId: string, patch: Partial<CartLine>) => void
  setMeta: (patch: Partial<Pick<CartState, 'type' | 'priceLevel' | 'customerName' | 'customerId' | 'couponCode' | 'tableName' | 'tableId' | 'covers' | 'waiterId' | 'customerPhone' | 'deliveryAddress' | 'roomNumber' | 'notes' | 'discountType' | 'discountValue' | 'discountReason' | 'isQuotation' | 'tabLimit'>>) => void
  loadFromOrder: (o: OrderDto) => void
  markSaved: (o: OrderDto) => void
  /** The save went to the outbox: nothing to re-send, but the server number/version are not known yet. */
  markQueued: () => void
  /** A replay finished: adopt the server number and version without touching unsaved edits. */
  markSynced: (o: OrderDto) => void
  /** Never number receipts below what the server has seen from this terminal (e.g. after app data was cleared). */
  ensureSequence: (next: number) => void
}

export const useCart = create<CartState>()(
  persist(
    (set, get) => ({
      orderId: uuid(), localSeq: 1, localNumber: null, serverNumber: null, version: null, openedAt: new Date(deviceNow()).toISOString(),
      type: 'Retail', priceLevel: 'Regular', customerName: '', customerId: null, couponCode: '', tableName: '', tableId: null, covers: 0, waiterId: null, customerPhone: '', deliveryAddress: '', roomNumber: '', notes: '', discountType: 'None', discountValue: 0, discountReason: '', isQuotation: false, tabLimit: null, lines: [], dirty: false, queued: false, amountPaid: 0,

      newOrder: (terminalCode) => {
        const seq = get().localSeq
        set({
          orderId: uuid(), localSeq: seq + 1, localNumber: terminalCode ? `${terminalCode}-${String(seq).padStart(6, '0')}` : null, serverNumber: null, version: null,
          openedAt: new Date(deviceNow()).toISOString(), type: get().type, priceLevel: 'Regular', customerName: '', customerId: null, couponCode: '', tableName: '', tableId: null, covers: 0, waiterId: null, customerPhone: '', deliveryAddress: '', roomNumber: '', notes: '', discountType: 'None', discountValue: 0, discountReason: '', isQuotation: false, tabLimit: null, lines: [], dirty: false, queued: false, amountPaid: 0,
        })
      },
      addProduct: (p, price, modifiers, weighedQty) => {
        const lines = [...get().lines]
        const key = modifiers.map((m) => m.modifierId).sort().join(',')
        const existing = weighedQty ? undefined : lines.find((l) => l.productId === p.id && l.modifierIds.slice().sort().join(',') === key && !l.notes && l.discountType === 'None')
        if (existing) existing.qty += 1
        else lines.push({ id: uuid(), productId: p.id, name: p.shortName || p.name, unitPrice: price.amount, priceLevel: price.level, qty: weighedQty ?? 1, modifierIds: modifiers.map((m) => m.modifierId), modifiers, notes: '', discountType: 'None', discountValue: 0, taxExempt: p.taxExempt, station: p.station })
        set({ lines, dirty: true })
      },
      setQty: (id, qty) => set({ lines: get().lines.map((l) => (l.id === id ? { ...l, qty: Math.max(0.001, qty) } : l)), dirty: true }),
      removeLine: (id) => set({ lines: get().lines.filter((l) => l.id !== id), dirty: true }),
      voidLine: (id, reason) => set({ lines: get().lines.map((l) => (l.id === id ? { ...l, isVoided: true, voidReason: reason } : l)), dirty: true }),
      setLine: (id, patch) => set({ lines: get().lines.map((l) => (l.id === id ? { ...l, ...patch } : l)), dirty: true }),
      setMeta: (patch) => set({ ...patch, dirty: true }),
      loadFromOrder: (o) => set({
        orderId: o.id, localNumber: o.localNumber ?? null, serverNumber: o.number, version: o.version, openedAt: o.openedAt, type: o.type, priceLevel: o.priceLevel,
        customerName: o.customerName ?? '', customerId: o.customerId ?? null, couponCode: o.couponCode ?? '', tableName: o.tableName ?? '', tableId: o.tableId ?? null, covers: o.covers, waiterId: o.waiterId ?? null, customerPhone: o.customerPhone ?? '', deliveryAddress: o.deliveryAddress ?? '', roomNumber: o.roomNumber ?? '', notes: o.notes ?? '', discountType: o.discountType, discountValue: o.discountValue, discountReason: o.discountReason ?? '', isQuotation: o.status === 'Quotation', tabLimit: o.tabLimit ?? null,
        lines: o.lines.filter((l) => !l.isVoided).map((l) => ({ id: l.id, productId: l.productId, name: l.name, unitPrice: l.unitPrice, priceLevel: l.priceLevel, qty: l.qty, modifierIds: l.modifiers.map((m) => m.modifierId), modifiers: l.modifiers, notes: l.notes ?? '', discountType: l.discountType, discountValue: l.discountValue, taxExempt: l.taxExempt, station: l.station, sentQty: l.sentQty ?? 0, promoName: l.promoName, compReason: l.compReason })),
        dirty: false, queued: false, amountPaid: o.amountPaid,
      }),
      // The server decides happy-hour prices, comps and what the kitchen has; voided lines leave the cart once saved.
      markSaved: (o) => set({
        serverNumber: o.number, version: o.version, dirty: false, amountPaid: o.amountPaid,
        // A coupon's discount is worked out by the server (it may change with the bill).
        ...(o.couponCode ? { couponCode: o.couponCode, discountType: o.discountType, discountValue: o.discountValue, discountReason: o.discountReason ?? '' } : {}),
        lines: get().lines.flatMap((l) => {
          const s = o.lines.find((x) => x.id === l.id)
          if (!s) return l.isVoided ? [] : [l]
          if (s.isVoided) return []
          return [{ ...l, sentQty: s.sentQty ?? 0, promoName: s.promoName, compReason: s.compReason, discountType: s.discountType, discountValue: s.discountValue }]
        }),
      }),
      markQueued: () => set({ dirty: false, queued: true }),
      markSynced: (o) => { if (get().orderId === o.id) set({ serverNumber: o.number, version: o.version, amountPaid: o.amountPaid }) },
      ensureSequence: (next) => { if (get().localSeq < next) set({ localSeq: next }) },
    }),
    { name: 'osampim.cart' },
  ),
)
