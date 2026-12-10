import { EscPos } from './escpos'
import { formatMoney } from './money'
import type { ReceiptDto } from '@/features/pos/types'
import type { PosConfig } from '@/features/pos/usePos'
import { evatFields } from '@/features/pos/receipt'

/**
 * Printer target strings (Settings → Terminals → Receipt printer):
 *   "TCP:192.168.1.50"  or  "TCP:192.168.1.50:9100"   → network printer (any platform via the desktop app)
 *   "USB:EPSON TM-T20"  or  just "EPSON TM-T20"        → Windows printer queue (desktop app only)
 *   empty                                              → browser print dialog
 */
export type PrintTarget = { kind: 'tcp'; host: string; port: number } | { kind: 'spooler'; printer: string } | { kind: 'browser' }

export function parseTarget(s: string | null | undefined): PrintTarget {
  const v = (s ?? '').trim()
  if (!v) return { kind: 'browser' }
  if (/^tcp:/i.test(v)) {
    const rest = v.slice(4)
    const [host, port] = rest.split(':')
    return { kind: 'tcp', host, port: Number(port) || 9100 }
  }
  return { kind: 'spooler', printer: v.replace(/^usb:/i, '') }
}

export function isDesktopApp(): boolean {
  return typeof window !== 'undefined' && '__TAURI_INTERNALS__' in window
}

async function invoke<T>(cmd: string, args: Record<string, unknown>): Promise<T> {
  const { invoke } = await import('@tauri-apps/api/core')
  return invoke<T>(cmd, args)
}

/** Sends raw bytes to the target. Throws with a readable message when the printer is unreachable. */
export async function printBytes(target: PrintTarget, data: Uint8Array): Promise<void> {
  if (!isDesktopApp()) throw new Error('Direct printing needs the desktop app; using the browser print dialog instead.')
  const payload = Array.from(data)
  if (target.kind === 'tcp') await invoke('print_tcp', { host: target.host, port: target.port, data: payload })
  else if (target.kind === 'spooler') await invoke('print_raw', { printer: target.printer, data: payload })
  else throw new Error('No printer configured for this terminal.')
}

export function openDrawer(target: PrintTarget) {
  return printBytes(target, new EscPos().drawer().build())
}

const METHOD_LABEL: Record<string, string> = { Cash: 'Cash', MobileMoney: 'Mobile Money', Card: 'Card', BankTransfer: 'Transfer', RoomCharge: 'Room', Voucher: 'Voucher', CustomerCredit: 'On account', Complimentary: 'Complimentary' }

/** ESC/POS version of receipt.ts (same content, printer-native). */
export function receiptBytes(r: ReceiptDto, cfg: PosConfig | undefined, copy = false, kickDrawer = false): Uint8Array {
  if (r.fiscal) return evatReceiptBytes(r, cfg, copy, kickDrawer)
  const o = r.order
  const p = new EscPos(r.paperWidthMm)
  if (kickDrawer) p.drawer()
  p.align('center').bold(true).size(1, 2).line(cfg?.companyName ?? '').size(1, 1).bold(false)
  p.line([cfg?.outletName, cfg?.branchName].filter(Boolean).join(' - '))
  if (r.header) p.wrap(r.header)
  if (copy) p.bold(true).line('*** COPY ***').bold(false)
  p.align('left').rule()
  p.row('Receipt', o.number)
  if (o.localNumber) p.row('Ref', o.localNumber)
  p.row('Date', new Date(o.closedAt ?? o.openedAt).toLocaleString('en-GH', { dateStyle: 'short', timeStyle: 'short' }))
  if (o.tableName) p.row('Table', o.tableName)
  if (o.customerName) p.row('Customer', o.customerName)
  p.rule()
  for (const l of o.lines.filter((x) => !x.isVoided)) {
    p.row(`${l.qty} x ${l.name}`, formatMoney(l.lineTotal + l.discountAmount))
    for (const m of l.modifiers) p.line(`  + ${m.name}${m.priceDelta ? ' ' + formatMoney(m.priceDelta) : ''}`)
    if (l.discountAmount) p.line(`  discount -${formatMoney(l.discountAmount)}`)
    if (l.notes) p.wrap(l.notes, 2)
  }
  p.rule()
  p.row('Subtotal', formatMoney(o.subtotal))
  if (o.discountAmount) p.row('Discount', '-' + formatMoney(o.discountAmount))
  if (o.serviceChargeAmount) p.row(`Service charge ${(o.serviceChargeRate * 100).toFixed(0)}%`, formatMoney(o.serviceChargeAmount))
  for (const t of o.taxLines) p.row(`${t.name} ${(t.rate * 100).toFixed(1)}%${o.pricesIncludeTax ? ' incl' : ''}`, formatMoney(t.amount))
  p.bold(true).size(1, 2).row('TOTAL', formatMoney(o.total)).size(1, 1).bold(false)
  p.rule()
  for (const pay of o.payments.filter((x) => x.status === 'Confirmed')) {
    p.row(`${METHOD_LABEL[pay.method] ?? pay.method}${pay.provider ? ' ' + pay.provider : ''}${pay.reference ? ' ' + pay.reference : ''}`, formatMoney(pay.tendered && pay.tendered > pay.amount ? pay.tendered : pay.amount))
    if (pay.change) p.row('Change', formatMoney(pay.change))
  }
  if (o.tipTotal) p.row('Tip (thank you)', formatMoney(o.tipTotal))
  const roomCharge = o.payments.find((x) => x.status === 'Confirmed' && x.method === 'RoomCharge')
  if (roomCharge) { p.feed(2).line(`Guest: ${roomCharge.note ?? ''}`).feed(2).line('Signature: ____________________') }
  if (o.status !== 'Closed') p.align('center').bold(true).line(o.status === 'Void' ? 'VOID' : o.status === 'Quotation' ? 'QUOTATION - NOT A RECEIPT' : `UNPAID - balance ${formatMoney(o.balance)}`).bold(false).align('left')
  p.rule()
  if (r.footer) p.align('center').wrap(r.footer)
  p.feed(3).cut()
  return p.build()
}

/** The GRA E-VAT layout on a thermal printer: the same order and wording as the printed page (see evatReceiptHtml). */
function evatReceiptBytes(r: ReceiptDto, cfg: PosConfig | undefined, copy: boolean, kickDrawer: boolean): Uint8Array {
  const o = r.order; const f = r.fiscal!
  const p = new EscPos(r.paperWidthMm)
  const num = (v: number) => v.toLocaleString('en-GH', { minimumFractionDigits: Number.isInteger(v) ? 0 : 2, maximumFractionDigits: 2 })
  const pct = (rate: number) => `${+(rate * 100).toFixed(2)}%`
  // Item | Qty | Rate | Amt: the numbers keep fixed widths and the name takes the rest, wrapping onto more lines.
  const wq = 4, wr = p.cols <= 32 ? 8 : 10, wa = p.cols <= 32 ? 9 : 11, wn = p.cols - wq - wr - wa
  const cols = (name: string, q: string, rate: string, amt: string) => {
    const parts: string[] = []
    for (const word of name.split(/\s+/).flatMap((w) => w.match(new RegExp(`.{1,${wn - 1}}`, 'g')) ?? [])) {
      const last = parts[parts.length - 1]
      if (last !== undefined && last.length + 1 + word.length <= wn - 1) parts[parts.length - 1] = `${last} ${word}`
      else parts.push(word)
    }
    if (parts.length === 0) parts.push('')
    parts.forEach((part, i) => p.line(part.padEnd(wn) + (i === 0 ? q.padStart(wq) + rate.padStart(wr) + amt.padStart(wa) : '')))
  }
  const wv = p.cols <= 32 ? 11 : 13
  const right = (label: string, value: string) => p.line(`${label}  ${value.padStart(wv)}`.padStart(p.cols).slice(-p.cols))
  if (kickDrawer) p.drawer()
  p.align('center').bold(true).size(1, 2).line(cfg?.companyName ?? '').size(1, 1).bold(false)
  p.line([cfg?.branchName, cfg?.outletName].filter(Boolean).join(' - '))
  if (r.header) p.wrap(r.header)
  if (copy) p.bold(true).line('*** COPY ***').bold(false)
  p.align('left').rule()
  p.bold(true).line(`Ref: ${o.number}`).bold(false)
  p.line(`Date: ${new Date(o.closedAt ?? o.openedAt).toLocaleString('sv-SE')}`)
  if (r.cashierName) p.line(`Cashier: ${r.cashierName}`)
  if (o.tableName) p.line(`Table: ${o.tableName}`)
  if (o.customerName) p.line(`Customer: ${o.customerName}`)
  p.rule()
  p.bold(true); cols('Item', 'Qty', 'Rate', 'Amt'); p.bold(false).rule()
  for (const l of o.lines.filter((x) => !x.isVoided)) {
    const gross = l.lineTotal + l.discountAmount
    cols(l.name, num(l.qty), num(l.qty ? gross / l.qty : gross), num(gross))
    for (const m of l.modifiers) p.line(`  + ${m.name}`)
    if (l.discountAmount) p.line(`  discount -${num(l.discountAmount)}`)
    if (l.notes) p.wrap(l.notes, 2)
  }
  p.rule()
  right('Subtotal', formatMoney(o.subtotal))
  if (o.discountAmount) right('Discount', '-' + num(o.discountAmount))
  if (o.serviceChargeAmount) right(`Service charge (${pct(o.serviceChargeRate)})`, num(o.serviceChargeAmount))
  if (o.taxLines.length) {
    p.align('center').bold(true).line(o.pricesIncludeTax ? '- Tax (included in prices) -' : '- Tax -').bold(false).align('left')
    for (const t of o.taxLines) right(`${t.name} (${pct(t.rate)})`, num(t.amount))
    p.bold(true); right('Total Tax', num(o.taxTotal)); p.bold(false)
  }
  p.rule('=').align('center').bold(true).size(1, 2).line(`TOTAL:  ${formatMoney(o.total)}`).size(1, 1).bold(false).align('left').rule('=')
  if (o.status !== 'Closed') p.align('center').bold(true).line(o.status === 'Void' ? 'VOID' : o.status === 'Quotation' ? 'QUOTATION - NOT A RECEIPT' : `UNPAID - balance ${formatMoney(o.balance)}`).bold(false).align('left')
  p.rule().align('center').bold(true).line('EVAT RECEIPT INFORMATION').bold(false).align('left').rule()
  if (f.status === 'Signed') {
    for (const [k, v] of evatFields(r)) p.wrap(`${k}: ${v}`)
    if (f.qrText) p.align('center').qr(f.qrText, p.cols <= 32 ? 5 : 6).align('left')
  } else p.align('center').wrap(f.status === 'Pending' ? 'Waiting for GRA to sign this receipt. Print it again in a moment for the signed copy.' : 'GRA has not signed this receipt yet. It is sent again automatically.').align('left')
  p.rule()
  const paid = o.payments.filter((x) => x.status === 'Confirmed')
  for (const pay of paid) {
    p.line(`Paid by: ${METHOD_LABEL[pay.method] ?? pay.method}${pay.provider ? ' ' + pay.provider : ''}${pay.reference ? ' ' + pay.reference : ''}${paid.length > 1 ? ' ' + formatMoney(pay.amount) : ''}`)
    if (pay.tendered && pay.tendered > pay.amount) p.line(`Tendered: ${formatMoney(pay.tendered)}`)
    if (pay.change) p.bold(true).line(`Change: ${formatMoney(pay.change)}`).bold(false)
  }
  if (o.tipTotal) p.line(`Tip (thank you): ${formatMoney(o.tipTotal)}`)
  const roomCharge = paid.find((x) => x.method === 'RoomCharge')
  if (roomCharge) { p.feed(2).line(`Guest: ${roomCharge.note ?? ''}`).feed(2).line('Signature: ____________________') }
  p.rule().align('center')
  if (r.footer) p.wrap(r.footer)
  p.line((o.localNumber || o.number).split('').join(' '))
  p.feed(3).cut()
  return p.build()
}

