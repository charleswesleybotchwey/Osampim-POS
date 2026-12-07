import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { DEPOSIT_LABEL, STATUS_LABEL, fmtDay, type Reservation } from './types'

const esc = (s: string) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')

/** Booking confirmation on A4 (Print → Save as PDF to e-mail it). */
export function printConfirmation(r: Reservation) {
  const branch = useSession.getState().user?.branchName ?? 'Osampim Hotel'
  const long = (d: string) => fmtDay(d, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' })
  const html = `<!doctype html><html><head><meta charset="utf-8"><title>Booking ${esc(r.number)}</title><style>
    @page { size: A4; margin: 16mm } body { font: 11pt/1.45 system-ui, "Segoe UI", Roboto, sans-serif; color: #111 }
    h1 { font-size: 18pt; margin: 0 } .muted { color: #555 } table { width: 100%; border-collapse: collapse; margin-top: 10px }
    th, td { text-align: left; padding: 5px 6px; border-bottom: 1px solid #ddd } .n { text-align: right; font-variant-numeric: tabular-nums }
    .box { border: 1px solid #ccc; border-radius: 6px; padding: 10px 12px; margin-top: 12px } .grid { display: grid; grid-template-columns: 1fr 1fr; gap: 10px }
  </style></head><body>
    <h1>${esc(branch)}</h1><div class="muted">Booking ${esc(STATUS_LABEL[r.status].toLowerCase())} · ${esc(r.number)}</div>
    <div class="grid box">
      <div><b>Guest</b><br>${esc(r.guest.fullName)}${r.guest.phone ? `<br>${esc(r.guest.phone)}` : ''}${r.guest.email ? `<br>${esc(r.guest.email)}` : ''}${r.corporateName ? `<br>${esc(r.corporateName)}` : ''}${r.groupName ? `<br>Group: ${esc(r.groupName)}` : ''}</div>
      <div><b>Stay</b><br>Arrival: ${esc(long(r.arrival))}${r.eta ? ` (ETA ${esc(r.eta.slice(0, 5))})` : ''}<br>Departure: ${esc(long(r.departure))}<br>${r.nights} night${r.nights === 1 ? '' : 's'}</div>
    </div>
    <table><thead><tr><th>Room</th><th>Rate plan</th><th>Guests</th><th>Dates</th><th class="n">Amount</th></tr></thead><tbody>
      ${r.rooms.filter((x) => !x.isCancelled).map((x) => `<tr><td>${esc(x.roomTypeName)}${x.roomNumber ? ` · ${esc(x.roomNumber)}` : ''}${x.guestName ? `<br><span class="muted">${esc(x.guestName)}</span>` : ''}</td><td>${esc(x.ratePlanName)}</td><td>${x.adults} adult${x.adults === 1 ? '' : 's'}${x.children ? `, ${x.children} child${x.children === 1 ? '' : 'ren'}` : ''}</td><td>${esc(fmtDay(x.arrival))} – ${esc(fmtDay(x.departure))}</td><td class="n">${esc(formatMoney(x.total))}</td></tr>`).join('')}
    </tbody><tfoot><tr><td colspan="4"><b>Room charges</b></td><td class="n"><b>${esc(formatMoney(r.totalAmount))}</b></td></tr></tfoot></table>
    <div class="box">Deposit required: <b>${esc(formatMoney(r.depositRequired))}</b> · received: <b>${esc(formatMoney(r.depositBalance))}</b>
      ${r.deposits.filter((d) => d.amount > 0).map((d) => `<br><span class="muted">${esc(fmtDay(d.receivedAt.slice(0, 10)))} · ${esc(DEPOSIT_LABEL[d.method])}${d.reference ? ` · ${esc(d.reference)}` : ''} · ${esc(formatMoney(d.amount))}</span>`).join('')}
    </div>
    ${r.specialRequests ? `<div class="box"><b>Special requests</b><br>${esc(r.specialRequests)}</div>` : ''}
    <p class="muted">Taxes and levies are shown on your bill at check-out. Please present a valid ID (Ghana Card or passport) at check-in.</p>
  </body></html>`
  const frame = document.createElement('iframe')
  Object.assign(frame.style, { position: 'fixed', right: '0', bottom: '0', width: '0', height: '0', border: '0' })
  document.body.appendChild(frame)
  const doc = frame.contentDocument!
  doc.open(); doc.write(html); doc.close()
  setTimeout(() => { frame.contentWindow?.focus(); frame.contentWindow?.print(); setTimeout(() => frame.remove(), 1000) }, 250)
}
