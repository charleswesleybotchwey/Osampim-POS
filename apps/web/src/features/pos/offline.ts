import { round2 } from '@/lib/money'
import { uuid } from '@/lib/utils'
import { deviceNow } from '@/features/sync/engine'
import type { CalcResult } from './calc'
import type { CartLine } from './store'
import type { OrderDto, PaymentDto, PaymentRequest, ReceiptDto } from './types'
import type { PosConfig } from './usePos'

/**
 * Stand-ins for server answers while a sale is in the offline outbox. Totals come from the same calculator as the
 * server (calc.ts mirrors OrderCalculator); the server re-prices on replay and its figures become the record.
 */
export interface CartSnapshot {
  orderId: string; localNumber: string | null; serverNumber: string | null; version: number | null; openedAt: string
  type: OrderDto['type']; priceLevel: OrderDto['priceLevel']; customerName: string; tableName: string; notes: string
  discountType: OrderDto['discountType']; discountValue: number; discountReason: string; amountPaid: number; lines: CartLine[]
}

export function localOrder(cart: CartSnapshot, totals: CalcResult, cfg: PosConfig | undefined, ids: { branchId?: string | null; outletId?: string | null }): OrderDto {
  return {
    id: cart.orderId, number: cart.serverNumber ?? cart.localNumber ?? 'OFFLINE', localNumber: cart.localNumber, branchId: ids.branchId ?? '', outletId: ids.outletId ?? '',
    type: cart.type, status: 'Open', priceLevel: cart.priceLevel, customerName: cart.customerName || null, tableName: cart.tableName || null, covers: 0, notes: cart.notes || null,
    discountType: cart.discountType, discountValue: cart.discountValue, discountReason: cart.discountReason || null,
    subtotal: totals.subtotal, discountAmount: totals.discountAmount, serviceChargeRate: serviceRate(cart.type, cfg), serviceChargeAmount: totals.serviceChargeAmount,
    taxTotal: totals.taxTotal, pricesIncludeTax: cfg?.pricesIncludeTax ?? true, total: totals.total, taxLines: totals.taxLines,
    amountPaid: cart.amountPaid, changeDue: 0, balance: round2(totals.total - cart.amountPaid), openedAt: cart.openedAt, closedAt: null, voidReason: null, version: cart.version ?? 0,
    lines: cart.lines.map((l, i) => ({
      id: l.id, productId: l.productId, sku: '', name: l.name, station: l.station ?? null, qty: l.qty, unitPrice: l.unitPrice, priceLevel: l.priceLevel,
      modifiersTotal: l.modifiers.reduce((s, m) => s + m.priceDelta, 0), discountType: l.discountType, discountValue: l.discountValue,
      discountAmount: totals.lines[i]?.discountAmount ?? 0, lineTotal: totals.lines[i]?.lineTotal ?? 0, taxExempt: l.taxExempt, notes: l.notes || null,
      sortOrder: i, isVoided: false, voidReason: null, modifiers: l.modifiers,
    })),
    payments: [], amountRefunded: 0, quoteValidUntil: null, refunds: [], capturedOfflineAt: new Date(deviceNow()).toISOString(),
  }
}

function serviceRate(type: OrderDto['type'], cfg: PosConfig | undefined) {
  return type === 'DineIn' || type === 'RoomService' ? (cfg?.serviceChargePct ?? 0) / 100 : 0
}

/** Applies tendered payments the way PayAsync does: the last cash payment absorbs any over-payment as change. */
export function applyLocalPayments(order: OrderDto, payments: PaymentRequest[]): OrderDto {
  const at = new Date(deviceNow()).toISOString()
  const added: PaymentDto[] = payments.map((p) => ({
    id: p.id || uuid(), method: p.method, amount: round2(p.amount), tendered: p.method === 'Cash' ? (p.tendered ?? p.amount) : null, change: null, status: 'Confirmed',
    reference: p.reference ?? null, provider: p.provider ?? null, note: p.note ?? null, receivedAt: at, reversalOfId: null, refundId: null, cashSessionId: null,
  }))
  const all = [...order.payments, ...added]
  let paid = round2(order.amountPaid + added.reduce((s, p) => s + p.amount, 0))
  let changeDue = order.changeDue
  if (paid > order.total + 0.005) {
    const cash = [...added].reverse().find((p) => p.method === 'Cash')
    if (cash) {
      const excess = round2(paid - order.total)
      cash.tendered = cash.tendered ?? cash.amount
      cash.amount = round2(cash.amount - excess)
      cash.change = round2((cash.tendered ?? cash.amount) - cash.amount)
      changeDue = round2(changeDue + cash.change)
      paid = order.total
    }
  }
  const closed = paid >= order.total - 0.005
  return { ...order, payments: all, amountPaid: paid, changeDue, balance: round2(order.total - paid), status: closed ? 'Closed' : order.status, closedAt: closed ? at : null }
}

export function localReceipt(order: OrderDto, cfg: PosConfig | undefined): ReceiptDto {
  const note = 'Recorded offline on this till · sent to the server when the connection returns'
  return { order, header: cfg?.receiptHeader ?? '', footer: cfg?.receiptFooter ? `${cfg.receiptFooter}\n${note}` : note, paperWidthMm: cfg?.paperWidthMm ?? 80, currency: 'GHS' }
}
