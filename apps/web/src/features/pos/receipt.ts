import { brand } from '@/lib/branding'
import { formatMoney } from '@/lib/money'
import type { PosConfig } from './usePos'
import type { ReceiptDto } from './types'
import { qrSvg } from '@/features/hr/shared'

const METHOD_LABEL: Record<string, string> = { Cash: 'Cash', MobileMoney: 'Mobile Money', Card: 'Card', BankTransfer: 'Bank transfer', RoomCharge: 'Room charge', Voucher: 'Voucher', CustomerCredit: 'On account', Complimentary: 'Complimentary' }

/** Builds a self-contained HTML receipt for 58/80 mm thermal printers (browser print; ESC/POS via Tauri in Sprint 1.2). */
export function receiptHtml(r: ReceiptDto, cfg: PosConfig | undefined, copy = false): string {
  const o = r.order
  const width = r.paperWidthMm <= 58 ? '48mm' : '72mm'
  const esc = (s: string | null | undefined) => (s ?? '').replace(/[&<>]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;' })[c]!)
  const row = (l: string, v: string, bold = false) => `<div class="row${bold ? ' b' : ''}"><span>${esc(l)}</span><span>${esc(v)}</span></div>`
  const lines = o.lines.filter((l) => !l.isVoided).map((l) => {
    const mods = l.modifiers.map((m) => `<div class="sub">+ ${esc(m.name)}${m.priceDelta ? ' ' + formatMoney(m.priceDelta) : ''}</div>`).join('')
    const disc = l.discountAmount ? `<div class="sub">discount −${formatMoney(l.discountAmount)}</div>` : ''
    const note = l.notes ? `<div class="sub">${esc(l.notes)}</div>` : ''
    return `<div class="row"><span>${l.qty} × ${esc(l.name)}</span><span>${formatMoney(l.lineTotal + l.discountAmount)}</span></div>${mods}${disc}${note}`
  }).join('')
  const taxes = o.taxLines.map((t) => row(`${t.name} ${(t.rate * 100).toFixed(1)}%${o.pricesIncludeTax ? ' (incl.)' : ''}`, formatMoney(t.amount))).join('')
  const roomCharge = o.payments.find((p) => p.status === 'Confirmed' && p.method === 'RoomCharge')
  const pays = o.payments.filter((p) => p.status === 'Confirmed').map((p) => row(`${METHOD_LABEL[p.method] ?? p.method}${p.provider ? ' · ' + p.provider : ''}${p.reference ? ' ' + p.reference : ''}`, formatMoney(p.tendered && p.tendered > p.amount ? p.tendered : p.amount)) + (p.change ? row('Change', formatMoney(p.change)) : '')).join('')
  return `<!doctype html><html><head><meta charset="utf-8"><title>${esc(o.number)}</title><style>
  @page { margin: 4mm; size: ${r.paperWidthMm}mm auto; }
  body { font-family: "Courier New", monospace; font-size: 12px; width: ${width}; margin: 0 auto; color: #000; }
  .c { text-align: center; } .b { font-weight: bold; } .h { font-size: 15px; }
  .row { display: flex; justify-content: space-between; gap: 6px; } .row span:last-child { white-space: nowrap; }
  .sub { padding-left: 12px; font-size: 11px; color: #333; }
  hr { border: 0; border-top: 1px dashed #000; margin: 6px 0; }
  </style></head><body>
  <div class="c b h">${esc(cfg?.companyName ?? '')}</div>
  <div class="c">${esc(cfg?.outletName ?? '')}${cfg?.branchName ? ' · ' + esc(cfg.branchName) : ''}</div>
  ${r.header ? `<div class="c">${esc(r.header)}</div>` : ''}
  ${copy ? '<div class="c b">*** COPY ***</div>' : ''}
  <hr>
  ${row('Receipt', o.number)}${o.localNumber ? row('Ref', o.localNumber) : ''}
  ${row('Date', new Date(o.closedAt ?? o.openedAt).toLocaleString('en-GH'))}
  ${o.tableName ? row('Table', o.tableName) : ''}${o.customerName ? row('Customer', o.customerName) : ''}
  <hr>${lines}<hr>
  ${row('Subtotal', formatMoney(o.subtotal))}
  ${o.discountAmount ? row('Discount', '−' + formatMoney(o.discountAmount)) : ''}
  ${o.serviceChargeAmount ? row(`Service charge ${(o.serviceChargeRate * 100).toFixed(0)}%`, formatMoney(o.serviceChargeAmount)) : ''}
  ${taxes}
  ${row('TOTAL', formatMoney(o.total), true)}
  <hr>${pays}${o.tipTotal ? row('Tip (thank you)', formatMoney(o.tipTotal)) : ''}${roomCharge ? `<br><div>Guest: ${esc(roomCharge.note ?? "")}</div><br><div>Signature: ____________________</div>` : ""}
  ${o.status !== 'Closed' ? `<div class="c b">${o.status === 'Void' ? 'VOID' : 'UNPAID — balance ' + formatMoney(o.balance)}</div>` : ''}
  <hr>
  ${fiscal(r, esc)}
  ${r.footer ? `<div class="c">${esc(r.footer)}</div>` : ''}
  ${brand().showPoweredBy ? `<div class="c" style="font-size:9px;margin-top:4px">Powered by ${esc(brand().whiteLabel ? 'Osampim' : brand().productName)}</div>` : ''}
  </body></html>`
}

/** GRA E-VAT stamp exactly as GRA returned it (SDC id, receipt number, signature, QR). */
function fiscal(r: ReceiptDto, esc: (s: string | null | undefined) => string): string {
  const f = r.fiscal
  if (!f) return ''
  if (f.status === 'Pending') return '<div class="c">E-VAT signature pending</div><hr>'
  if (f.status !== 'Signed') return ''
  return `<div class="c b">GRA E-VAT</div>${f.sdcId ? `<div class="c">SDC ID: ${esc(f.sdcId)}</div>` : ''}${f.receiptNumber ? `<div class="c">SDC receipt: ${esc(f.receiptNumber)}</div>` : ''}`
    + `${f.signature ? `<div class="c" style="word-break:break-all">Signature: ${esc(f.signature)}</div>` : ''}${f.qrText ? `<div class="c" style="width:30mm;margin:4px auto">${qrSvg(f.qrText, 3)}</div>` : ''}<hr>`
}

export function printHtml(html: string) {
  const w = window.open('', '_blank', 'width=420,height=640')
  if (!w) return false
  w.document.open(); w.document.write(html); w.document.close()
  w.focus()
  setTimeout(() => { w.print(); w.close() }, 250)
  return true
}
