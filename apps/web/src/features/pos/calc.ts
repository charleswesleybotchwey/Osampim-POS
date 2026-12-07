import { computeTax, round2, type TaxComponent } from '@/lib/money'
import type { DiscountType } from './types'

/** Mirror of Osampim.Modules.Sales.Services.OrderCalculator for instant cart totals; the server's figures win at payment time. */
export interface CalcLine { qty: number; unitPrice: number; modifiersTotal: number; discountType: DiscountType; discountValue: number; taxExempt: boolean }
export interface CalcResult { subtotal: number; discountAmount: number; serviceChargeAmount: number; taxTotal: number; total: number; lines: { gross: number; discountAmount: number; lineTotal: number }[]; taxLines: { code: string; name: string; rate: number; amount: number }[] }

export function computeOrder(lines: CalcLine[], orderDiscountType: DiscountType, orderDiscountValue: number, taxes: TaxComponent[], pricesIncludeTax: boolean, serviceChargeRate: number): CalcResult {
  let subtotal = 0, taxable = 0
  const out = lines.map((l) => {
    const gross = round2(l.qty * (l.unitPrice + l.modifiersTotal))
    const discountAmount = l.discountType === 'Percent' ? round2(gross * Math.min(Math.max(l.discountValue, 0), 100) / 100) : l.discountType === 'Amount' ? Math.min(round2(l.discountValue), gross) : 0
    const lineTotal = gross - discountAmount
    subtotal += lineTotal
    if (!l.taxExempt) taxable += lineTotal
    return { gross, discountAmount, lineTotal }
  })
  subtotal = round2(subtotal)
  const discountAmount = orderDiscountType === 'Percent' ? round2(subtotal * Math.min(Math.max(orderDiscountValue, 0), 100) / 100) : orderDiscountType === 'Amount' ? Math.min(round2(orderDiscountValue), subtotal) : 0
  const afterDiscount = subtotal - discountAmount
  const serviceChargeAmount = round2(afterDiscount * serviceChargeRate)
  const taxableAfter = subtotal === 0 ? 0 : afterDiscount * (taxable / subtotal)
  const tax = computeTax(round2(taxableAfter), taxes, pricesIncludeTax)
  const taxTotal = round2(tax.totalTax)
  const total = round2(afterDiscount + serviceChargeAmount + (pricesIncludeTax ? 0 : taxTotal))
  return { subtotal, discountAmount, serviceChargeAmount, taxTotal, total, lines: out, taxLines: tax.lines.map((l) => ({ ...l, amount: round2(l.amount) })) }
}
