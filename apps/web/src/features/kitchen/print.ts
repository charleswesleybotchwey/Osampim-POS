import { EscPos } from '@/lib/escpos'
import type { Ticket } from './types'
import { ORDER_LABEL } from './types'

/** Kitchen order ticket (KOT) for a station printer: big table/number, items in double height, notes indented. */
export function ticketBytes(t: Ticket, paperWidthMm = 80): Uint8Array {
  const p = new EscPos(paperWidthMm)
  p.align('center').bold(true).size(2, 2).line(t.isVoid ? 'VOID' : t.rush ? 'RUSH' : t.station.toUpperCase()).size(1, 1)
  p.line(`${ORDER_LABEL[t.orderType] ?? t.orderType}${t.tableName ? ` - ${t.tableName}` : ''}`).bold(false)
  if (t.customerName) p.line(t.customerName)
  p.align('left').rule()
  p.row(`KOT ${t.number}`, `Bill ${t.orderNumber}`)
  p.row(t.waiterName ?? '', new Date(t.createdAt).toLocaleTimeString('en-GH', { hour: '2-digit', minute: '2-digit' }))
  p.rule()
  for (const i of t.items) {
    p.bold(true).size(1, 2).line(`${fmtQty(i.qty)} x ${i.name}`).size(1, 1).bold(false)
    if (i.modifiers) p.wrap(`+ ${i.modifiers}`, 4)
    if (i.notes) p.wrap(`! ${i.notes}`, 4)
  }
  p.rule().feed(3).cut()
  return p.build()
}

const fmtQty = (q: number) => (Number.isInteger(q) ? String(q) : q.toFixed(2).replace(/0+$/, ''))

/** Plain HTML version for the browser print dialog. */
export function ticketHtml(t: Ticket): string {
  const esc = (s: string) => s.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]!)
  const items = t.items.map((i) => `<div class="i">${fmtQty(i.qty)} × ${esc(i.name)}</div>${i.modifiers ? `<div class="n">+ ${esc(i.modifiers)}</div>` : ''}${i.notes ? `<div class="n">! ${esc(i.notes)}</div>` : ''}`).join('')
  return `<!doctype html><html><head><title>KOT ${esc(t.number)}</title><style>body{font-family:monospace;width:72mm;margin:0 auto}h1{text-align:center;margin:4px 0}.c{text-align:center}.i{font-size:18px;font-weight:bold;margin-top:6px}.n{padding-left:16px}hr{border:0;border-top:1px dashed #000}</style></head><body>
<h1>${t.isVoid ? 'VOID' : t.rush ? 'RUSH' : esc(t.station.toUpperCase())}</h1><div class="c"><b>${esc(ORDER_LABEL[t.orderType] ?? t.orderType)}${t.tableName ? ` – ${esc(t.tableName)}` : ''}</b>${t.customerName ? `<br>${esc(t.customerName)}` : ''}</div><hr>
<div>KOT ${esc(t.number)} · Bill ${esc(t.orderNumber)}<br>${esc(t.waiterName ?? '')} ${new Date(t.createdAt).toLocaleTimeString('en-GH', { hour: '2-digit', minute: '2-digit' })}</div><hr>${items}<hr></body></html>`
}
