import { EscPos } from './escpos'
import { formatMoney } from './money'
import type { ReceiptDto } from '@/features/pos/types'
import type { PosConfig } from '@/features/pos/usePos'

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
  // GRA E-VAT stamp: printed only as GRA returned it.
  const f = r.fiscal
  if (f?.status === 'Signed') {
    p.align('center').bold(true).line('GRA E-VAT').bold(false)
    if (f.sdcId) p.line(`SDC ID: ${f.sdcId}`)
    if (f.receiptNumber) p.line(`SDC receipt: ${f.receiptNumber}`)
    if (f.signature) p.wrap(`Signature: ${f.signature}`)
    if (f.qrText) p.qr(f.qrText)
    p.align('left').rule()
  } else if (f && f.status === 'Pending') p.align('center').line('E-VAT signature pending').align('left').rule()
  if (r.footer) p.align('center').wrap(r.footer)
  p.feed(3).cut()
  return p.build()
}
