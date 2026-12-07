import { create } from 'zustand'
import { persist } from 'zustand/middleware'
import { uuid } from '@/lib/utils'
import { deviceNow } from '@/features/sync/engine'
import type { PriceLevel, Product } from '@/features/catalogue/types'
import type { DiscountType, OrderDto, OrderType } from './types'

export interface CartLine { id: string; productId: string; name: string; unitPrice: number; priceLevel: PriceLevel; qty: number; modifierIds: string[]; modifiers: { modifierId: string; name: string; priceDelta: number }[]; notes: string; discountType: DiscountType; discountValue: number; taxExempt: boolean; station?: string | null }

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
  lines: CartLine[]
  dirty: boolean
  /** Some of this order's steps are in the offline outbox (it may not exist on the server yet). */
  queued: boolean
  /** Payments already confirmed by the server (for an order resumed from the server). */
  amountPaid: number

  newOrder: (terminalCode?: string | null) => void
  addProduct: (p: Product, price: { amount: number; level: PriceLevel }, modifiers: CartLine['modifiers']) => void
  setQty: (lineId: string, qty: number) => void
  removeLine: (lineId: string) => void
  setLine: (lineId: string, patch: Partial<CartLine>) => void
  setMeta: (patch: Partial<Pick<CartState, 'type' | 'priceLevel' | 'customerName' | 'tableName' | 'tableId' | 'covers' | 'waiterId' | 'customerPhone' | 'deliveryAddress' | 'roomNumber' | 'notes' | 'discountType' | 'discountValue' | 'discountReason' | 'isQuotation'>>) => void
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
      type: 'Retail', priceLevel: 'Regular', customerName: '', tableName: '', tableId: null, covers: 0, waiterId: null, customerPhone: '', deliveryAddress: '', roomNumber: '', notes: '', discountType: 'None', discountValue: 0, discountReason: '', isQuotation: false, lines: [], dirty: false, queued: false, amountPaid: 0,

      newOrder: (terminalCode) => {
        const seq = get().localSeq
        set({
          orderId: uuid(), localSeq: seq + 1, localNumber: terminalCode ? `${terminalCode}-${String(seq).padStart(6, '0')}` : null, serverNumber: null, version: null,
          openedAt: new Date(deviceNow()).toISOString(), type: get().type, priceLevel: 'Regular', customerName: '', tableName: '', tableId: null, covers: 0, waiterId: null, customerPhone: '', deliveryAddress: '', roomNumber: '', notes: '', discountType: 'None', discountValue: 0, discountReason: '', isQuotation: false, lines: [], dirty: false, queued: false, amountPaid: 0,
        })
      },
      addProduct: (p, price, modifiers) => {
        const lines = [...get().lines]
        const key = modifiers.map((m) => m.modifierId).sort().join(',')
        const existing = lines.find((l) => l.productId === p.id && l.modifierIds.slice().sort().join(',') === key && !l.notes && l.discountType === 'None')
        if (existing) existing.qty += 1
        else lines.push({ id: uuid(), productId: p.id, name: p.shortName || p.name, unitPrice: price.amount, priceLevel: price.level, qty: 1, modifierIds: modifiers.map((m) => m.modifierId), modifiers, notes: '', discountType: 'None', discountValue: 0, taxExempt: p.taxExempt, station: p.station })
        set({ lines, dirty: true })
      },
      setQty: (id, qty) => set({ lines: get().lines.map((l) => (l.id === id ? { ...l, qty: Math.max(0.001, qty) } : l)), dirty: true }),
      removeLine: (id) => set({ lines: get().lines.filter((l) => l.id !== id), dirty: true }),
      setLine: (id, patch) => set({ lines: get().lines.map((l) => (l.id === id ? { ...l, ...patch } : l)), dirty: true }),
      setMeta: (patch) => set({ ...patch, dirty: true }),
      loadFromOrder: (o) => set({
        orderId: o.id, localNumber: o.localNumber ?? null, serverNumber: o.number, version: o.version, openedAt: o.openedAt, type: o.type, priceLevel: o.priceLevel,
        customerName: o.customerName ?? '', tableName: o.tableName ?? '', tableId: o.tableId ?? null, covers: o.covers, waiterId: o.waiterId ?? null, customerPhone: o.customerPhone ?? '', deliveryAddress: o.deliveryAddress ?? '', roomNumber: o.roomNumber ?? '', notes: o.notes ?? '', discountType: o.discountType, discountValue: o.discountValue, discountReason: o.discountReason ?? '', isQuotation: o.status === 'Quotation',
        lines: o.lines.filter((l) => !l.isVoided).map((l) => ({ id: l.id, productId: l.productId, name: l.name, unitPrice: l.unitPrice, priceLevel: l.priceLevel, qty: l.qty, modifierIds: l.modifiers.map((m) => m.modifierId), modifiers: l.modifiers, notes: l.notes ?? '', discountType: l.discountType, discountValue: l.discountValue, taxExempt: l.taxExempt, station: l.station })),
        dirty: false, queued: false, amountPaid: o.amountPaid,
      }),
      markSaved: (o) => set({ serverNumber: o.number, version: o.version, dirty: false, amountPaid: o.amountPaid }),
      markQueued: () => set({ dirty: false, queued: true }),
      markSynced: (o) => { if (get().orderId === o.id) set({ serverNumber: o.number, version: o.version, amountPaid: o.amountPaid }) },
      ensureSequence: (next) => { if (get().localSeq < next) set({ localSeq: next }) },
    }),
    { name: 'osampim.cart' },
  ),
)
