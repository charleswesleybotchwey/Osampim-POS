/**
 * Money helpers mirroring Osampim.Shared.Domain.Money.
 * Amounts are handled as numbers with 4 dp internally and displayed at 2 dp (pesewas).
 */
export const DEFAULT_CURRENCY = 'GHS'

export function round2(n: number) {
  return Math.round((n + Number.EPSILON) * 100) / 100
}

export function formatMoney(amount: number, currency = DEFAULT_CURRENCY) {
  const symbol = currency === 'GHS' ? 'GH₵' : currency + ' '
  return symbol + round2(amount).toLocaleString('en-GH', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}

export type TaxComponent = {
  code: string
  name: string
  rate: number
  mode: 'Flat' | 'Cascading'
  applyOrder: number
  isActive: boolean
  includedInPrice: boolean
}

export type TaxLine = { code: string; name: string; rate: number; amount: number }

/** Same algorithm as the server's TaxCalculator so offline receipts match. */
export function computeTax(amount: number, components: TaxComponent[], amountIncludesTax: boolean) {
  const active = components.filter((c) => c.isActive).sort((a, b) => a.applyOrder - b.applyOrder || a.code.localeCompare(b.code))
  if (active.length === 0) return { net: amount, gross: amount, lines: [] as TaxLine[], totalTax: 0 }
  let m = 1
  const flatSum = active.filter((c) => c.mode === 'Flat').reduce((s, c) => s + c.rate, 0)
  for (const c of active) if (c.mode === 'Cascading') m *= 1 + c.rate
  m *= 1 + flatSum
  const net = amountIncludesTax ? amount / m : amount
  const lines: TaxLine[] = []
  let running = net
  for (const c of active.filter((c) => c.mode === 'Cascading')) {
    const tax = running * c.rate
    lines.push({ code: c.code, name: c.name, rate: c.rate, amount: round4(tax) })
    running += tax
  }
  for (const c of active.filter((c) => c.mode === 'Flat')) lines.push({ code: c.code, name: c.name, rate: c.rate, amount: round4(running * c.rate) })
  const totalTax = lines.reduce((s, l) => s + l.amount, 0)
  const gross = amountIncludesTax ? amount : round4(net + totalTax)
  return { net: round4(net), gross, lines, totalTax: round4(totalTax) }
}

function round4(n: number) {
  return Math.round((n + Number.EPSILON) * 10000) / 10000
}
