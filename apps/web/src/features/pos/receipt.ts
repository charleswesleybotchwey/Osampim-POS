import { brand, logoSrc } from '@/lib/branding'
import { formatMoney } from '@/lib/money'
import type { PosConfig } from './usePos'
import type { ReceiptDto } from './types'
import { qrSvg } from '@/features/hr/shared'

const METHOD_LABEL: Record<string, string> = { Cash: 'Cash', MobileMoney: 'Mobile Money', Card: 'Card', BankTransfer: 'Bank transfer', RoomCharge: 'Room charge', Voucher: 'Voucher', CustomerCredit: 'On account', Complimentary: 'Complimentary' }

/** Builds a self-contained HTML receipt for 58/80 mm thermal printers (browser print; ESC/POS via Tauri in Sprint 1.2). */
export function receiptHtml(r: ReceiptDto, cfg: PosConfig | undefined, copy = false): string {
  if (r.fiscal) return evatReceiptHtml(r, cfg, copy)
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
  ${r.footer ? `<div class="c">${esc(r.footer)}</div>` : ''}
  ${brand().showPoweredBy ? `<div class="c" style="font-size:9px;margin-top:4px">Powered by ${esc(brand().whiteLabel ? 'Osampim' : brand().productName)}</div>` : ''}
  </body></html>`
}

const num = (v: number) => v.toLocaleString('en-GH', { minimumFractionDigits: Number.isInteger(v) ? 0 : 2, maximumFractionDigits: 2 })
const pct = (rate: number) => `${+(rate * 100).toFixed(2)}%`

/** What the E-VAT block shows, in GRA's order. Shared by the printed page and the thermal printer. */
export function evatFields(r: ReceiptDto): [string, string][] {
  const f = r.fiscal
  if (!f || f.status !== 'Signed') return []
  const lines = r.order.lines.filter((l) => !l.isVoided).length
  const when = f.fiscalTime || (f.signedAt ? new Date(f.signedAt).toLocaleString('en-GB', { hour12: false }).replace(',', '') : '')
  return ([['SDC ID', f.sdcId], ['Receipt No', f.receiptNumber], ['Internal Data', f.internalData], ['Signature', f.signature], ['MRC', f.mrc], ['Date & Time', when],
    ['Line Item Count', String(f.lineItemCount ?? lines)]] as [string, string | null | undefined][]).filter((x): x is [string, string] => !!x[1])
}

/**
 * The receipt GRA expects when E-VAT is on: items in columns (item, quantity, rate, amount), the taxes listed one by one with their total,
 * then the E-VAT block (SDC id, receipt number, internal data, signature, MRC, GRA's date and time, line count) and its QR code, then how it was paid.
 */
function evatReceiptHtml(r: ReceiptDto, cfg: PosConfig | undefined, copy: boolean): string {
  const o = r.order; const f = r.fiscal!; const b = brand()
  const width = r.paperWidthMm <= 58 ? '48mm' : '72mm'
  const esc = (s: string | null | undefined) => (s ?? '').replace(/[&<>]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;' })[c]!)
  const live = o.lines.filter((l) => !l.isVoided)
  const items = live.map((l) => {
    const gross = l.lineTotal + l.discountAmount
    const extra = [...l.modifiers.map((m) => `+ ${m.name}`), l.discountAmount ? `discount −${num(l.discountAmount)}` : '', l.notes ?? ''].filter(Boolean)
    return `<tr><td>${esc(l.name)}${extra.map((x) => `<div class="sub">${esc(x)}</div>`).join('')}</td><td class="n">${num(l.qty)}</td><td class="n">${num(l.qty ? gross / l.qty : gross)}</td><td class="n">${num(gross)}</td></tr>`
  }).join('')
  const sum = (l: string, v: string, bold = false) => `<div class="sum${bold ? ' b' : ''}"><span>${esc(l)}</span><span>${esc(v)}</span></div>`
  const taxes = o.taxLines.map((t) => sum(`${t.name} (${pct(t.rate)})`, num(t.amount))).join('')
  const paid = o.payments.filter((p) => p.status === 'Confirmed')
  const pays = paid.map((p) => `<div>Paid by: <b>${esc(METHOD_LABEL[p.method] ?? p.method)}</b>${p.provider ? ' · ' + esc(p.provider) : ''}${p.reference ? ' ' + esc(p.reference) : ''}${paid.length > 1 ? ' ' + formatMoney(p.amount) : ''}</div>`
    + (p.tendered && p.tendered > p.amount ? `<div>Tendered: ${formatMoney(p.tendered)}</div>` : '') + (p.change ? `<div class="b">Change: ${formatMoney(p.change)}</div>` : '')).join('')
  const roomCharge = paid.find((p) => p.method === 'RoomCharge')
  const fields = evatFields(r).map(([k, v]) => `<div class="kv"><b>${esc(k)}:</b> ${esc(v)}</div>`).join('')
  const evat = f.status === 'Signed'
    ? `<div class="dash"></div><div class="c b box">EVAT RECEIPT INFORMATION</div><div class="dash"></div>${fields}${f.qrText ? `<div class="qr">${qrSvg(f.qrText, 3)}</div>` : ''}`
    : `<div class="dash"></div><div class="c b box">EVAT RECEIPT INFORMATION</div><div class="dash"></div><div class="c">${f.status === 'Pending' ? 'Waiting for GRA to sign this receipt. Print it again in a moment for the signed copy.' : 'GRA has not signed this receipt yet. It is sent again automatically.'}</div>`
  const ref = o.localNumber || o.number
  return `<!doctype html><html><head><meta charset="utf-8"><title>${esc(o.number)}</title><style>
  @page { margin: 4mm; size: ${r.paperWidthMm}mm auto; }
  body { font-family: Arial, Helvetica, sans-serif; font-size: 12px; line-height: 1.35; width: ${width}; margin: 0 auto; color: #000; }
  .c { text-align: center; } .b { font-weight: bold; } .h { font-size: 15px; }
  .logo { display: block; max-width: 34mm; max-height: 22mm; margin: 0 auto 6px; }
  .dash { border-top: 1px dashed #000; margin: 5px 0; } .solid { border-top: 1.5px solid #000; margin: 5px 0; }
  table { width: 100%; border-collapse: collapse; } th { text-align: left; font-size: 11px; border-top: 1.5px solid #000; border-bottom: 1.5px solid #000; padding: 2px 0; }
  td { vertical-align: top; padding: 3px 0; border-bottom: 1px solid #bbb; } .n, th.n { text-align: right; white-space: nowrap; padding-left: 6px; font-family: "Courier New", monospace; }
  .sub { font-size: 10.5px; color: #333; padding-left: 8px; }
  .sum { display: flex; justify-content: flex-end; gap: 8px; } .sum span:last-child { min-width: 22mm; text-align: right; font-family: "Courier New", monospace; }
  .total { display: flex; justify-content: center; gap: 14px; font-size: 16px; font-weight: bold; padding: 2px 0; }
  .box { font-size: 13px; letter-spacing: .3px; } .kv { font-size: 11px; overflow-wrap: anywhere; }
  .qr { width: ${r.paperWidthMm <= 58 ? '34mm' : '40mm'}; margin: 8px auto 6px; } .qr svg { width: 100%; height: auto; display: block; }
  .spaced { letter-spacing: 3px; font-size: 10px; }
  </style></head><body>
  ${b.logoUrl ? `<img class="logo" src="${esc(logoSrc(b))}" alt="">` : ''}
  <div class="c b h">${esc(cfg?.companyName ?? '')}</div>
  <div class="c">${esc([cfg?.branchName, cfg?.outletName].filter(Boolean).join(' · '))}</div>
  ${r.header ? `<div class="c">${esc(r.header)}</div>` : ''}
  ${copy ? '<div class="c b">*** COPY ***</div>' : ''}
  <div class="dash"></div>
  <div class="b">Ref: ${esc(o.number)}</div>
  <div>Date: ${esc(new Date(o.closedAt ?? o.openedAt).toLocaleString('sv-SE'))}</div>
  ${r.cashierName ? `<div>Cashier: ${esc(r.cashierName)}</div>` : ''}
  ${o.tableName ? `<div>Table: ${esc(o.tableName)}</div>` : ''}${o.customerName ? `<div>Customer: ${esc(o.customerName)}</div>` : ''}
  <div class="dash"></div>
  <table><thead><tr><th>Item</th><th class="n">Qty</th><th class="n">Rate</th><th class="n">Amt</th></tr></thead><tbody>${items}</tbody></table>
  <div style="margin-top:4px">
  ${sum('Subtotal', formatMoney(o.subtotal))}
  ${o.discountAmount ? sum('Discount', '−' + num(o.discountAmount)) : ''}
  ${o.serviceChargeAmount ? sum(`Service charge (${pct(o.serviceChargeRate)})`, num(o.serviceChargeAmount)) : ''}
  ${o.taxLines.length ? `<div class="c b" style="margin-top:2px">— Tax${o.pricesIncludeTax ? ' (included in prices)' : ''} —</div>${taxes}${sum('Total Tax', num(o.taxTotal), true)}` : ''}
  </div>
  <div class="solid"></div><div class="total"><span>TOTAL:</span><span>${formatMoney(o.total)}</span></div><div class="solid"></div>
  ${o.status !== 'Closed' ? `<div class="c b">${o.status === 'Void' ? 'VOID' : 'UNPAID — balance ' + formatMoney(o.balance)}</div>` : ''}
  ${evat}
  <div class="dash"></div>
  ${pays}${o.tipTotal ? `<div>Tip (thank you): ${formatMoney(o.tipTotal)}</div>` : ''}${roomCharge ? `<br><div>Guest: ${esc(roomCharge.note ?? '')}</div><br><div>Signature: ____________________</div>` : ''}
  <div class="dash"></div>
  ${r.footer ? `<div class="c">${esc(r.footer)}</div>` : ''}
  <div class="c spaced">${esc(ref)}</div>
  ${b.showPoweredBy ? `<div class="c" style="font-size:10px;margin-top:6px">Powered by ${esc(b.whiteLabel ? 'Osampim' : b.productName)}</div>` : ''}
  </body></html>`
}

export function printHtml(html: string) {
  const w = window.open('', '_blank', 'width=420,height=640')
  if (!w) return false
  w.document.open(); w.document.write(html); w.document.close()
  w.focus()
  setTimeout(() => { w.print(); w.close() }, 250)
  return true
}
