import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { DEPOSIT_LABEL, fmtDay, type DepositMethod } from './types'

export type StayStatus = 'InHouse' | 'CheckedOut'
export type FolioStatus = 'Open' | 'Closed'
export type PostingKind = 'Room' | 'Tax' | 'Extra' | 'Pos' | 'Deposit' | 'Payment' | 'Refund' | 'Adjustment' | 'Transfer' | 'Fee' | 'CityLedger'
export type InvoiceStatus = 'Open' | 'PartPaid' | 'Paid' | 'Void'

export interface Stay {
  id: string; reservationId: string; reservationNumber: string; reservationRoomId: string; roomId: string; roomNumber: string; roomTypeName: string; guestId: string; guestName: string
  arrival: string; departure: string; adults: number; children: number; status: StayStatus; checkedInAt: string; checkedOutAt?: string | null; allowCharges: boolean
  folioId: string; folioNumber: string; balance: number; corporateAccountId?: string | null; corporateName?: string | null; isVip: boolean
}
export interface Posting {
  id: string; businessDate: string; kind: PostingKind; description: string; quantity: number; amount: number; taxAmount: number; method?: DepositMethod | null; reference?: string | null
  sourceType?: string | null; sourceId?: string | null; sourceDate?: string | null; reversalOfId?: string | null; isReversed: boolean; transferFolioId?: string | null; postedAt: string; postedByName?: string | null; note?: string | null; gatewayChargeId?: string | null
}
export interface Folio {
  id: string; number: string; name: string; status: FolioStatus; reservationId?: string | null; reservationNumber?: string | null; stayId?: string | null; guestId?: string | null
  corporateAccountId?: string | null; corporateName?: string | null; charges: number; credits: number; balance: number; closedAt?: string | null; postings: Posting[]
}
export interface BusinessDate { date: string; today: string; auditDue: boolean }
export interface AuditPreview { businessDate: string; canRun: boolean; blocker?: string | null; inHouse: number; roomsToPost: number; pendingArrivals: number; overstays: number; dueDepartures: number; autoNoShow: boolean; warnings: string[] }
export interface AuditLine { label: string; detail?: string | null; amount: number }
export interface AuditReport {
  businessDate: string; runAt: string; runBy?: string | null; roomsAvailable: number; roomsSold: number; occupancy: number; adr: number; revPar: number; roomRevenue: number; taxTotal: number
  otherRevenue: number; payments: number; arrivals: number; departures: number; noShows: number; outOfOrder: number; revenueByKind: AuditLine[]; paymentsByMethod: AuditLine[]
  inHouse: { roomNumber: string; guestName: string; reservationNumber: string; rate: number; balance: number }[]; noShowBookings: string[]; notes: string[]
}
export interface AuditSummary { id: string; businessDate: string; runAt: string; runBy?: string | null; roomsSold: number; roomsAvailable: number; roomRevenue: number; otherRevenue: number; payments: number }
export interface Invoice {
  id: string; number: string; corporateAccountId: string; corporateName: string; corporateTin?: string | null; corporateAddress?: string | null; issueDate: string; dueDate: string
  total: number; amountPaid: number; balance: number; status: InvoiceStatus; notes?: string | null; isOverdue: boolean
  lines: { id: string; folioId?: string | null; description: string; amount: number }[]; payments: { id: string; amount: number; method: DepositMethod; reference?: string | null; receivedAt: string; gatewayChargeId?: string | null }[]
}
export interface CorporateBalance { corporateAccountId: string; name: string; creditLimit: number; outstanding: number; overdue: number; openInvoices: number }
export interface CashierReport { from: string; to: string; lines: { user: string; method: DepositMethod; kind: string; count: number; amount: number }[]; total: number }

export const KIND_LABEL: Record<PostingKind, string> = { Room: 'Room', Tax: 'Tax', Extra: 'Extra', Pos: 'Outlet bill', Deposit: 'Deposit', Payment: 'Payment', Refund: 'Refund', Adjustment: 'Adjustment', Transfer: 'Transfer', Fee: 'Fee', CityLedger: 'Company account' }
export const INVOICE_VARIANT: Record<InvoiceStatus, 'warning' | 'accent' | 'success' | 'secondary'> = { Open: 'warning', PartPaid: 'accent', Paid: 'success', Void: 'secondary' }
export const INVOICE_LABEL: Record<InvoiceStatus, string> = { Open: 'Open', PartPaid: 'Part paid', Paid: 'Paid', Void: 'Void' }

export const useBusinessDate = () => useQuery({ queryKey: ['fd-business-date'], queryFn: () => get<BusinessDate>('/api/frontdesk/business-date'), staleTime: 30_000 })
export const useStays = (status: StayStatus = 'InHouse') => useQuery({ queryKey: ['fd-stays', status], queryFn: () => get<Stay[]>('/api/frontdesk/stays', { status }) })

const esc = (s: string) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
const STYLE = `@page { size: A4; margin: 14mm } body { font: 10.5pt/1.4 system-ui, "Segoe UI", Roboto, sans-serif; color: #111 } h1 { font-size: 17pt; margin: 0 } h2 { font-size: 12pt; margin: 14px 0 4px }
  .muted { color: #555 } table { width: 100%; border-collapse: collapse; margin-top: 6px } th, td { text-align: left; padding: 4px 6px; border-bottom: 1px solid #ddd; vertical-align: top }
  .n { text-align: right; font-variant-numeric: tabular-nums; white-space: nowrap } .box { border: 1px solid #ccc; border-radius: 6px; padding: 8px 10px; margin-top: 10px }
  .grid { display: grid; grid-template-columns: repeat(4, 1fr); gap: 8px } .grid2 { display: grid; grid-template-columns: 1fr 1fr; gap: 10px } .big { font-size: 14pt; font-weight: 600 } tfoot td { font-weight: 600 }`

export function printHtml(title: string, body: string) {
  const html = `<!doctype html><html><head><meta charset="utf-8"><title>${esc(title)}</title><style>${STYLE}</style></head><body>${body}</body></html>`
  const frame = document.createElement('iframe')
  Object.assign(frame.style, { position: 'fixed', right: '0', bottom: '0', width: '0', height: '0', border: '0' })
  document.body.appendChild(frame)
  const doc = frame.contentDocument!
  doc.open(); doc.write(html); doc.close()
  setTimeout(() => { frame.contentWindow?.focus(); frame.contentWindow?.print(); setTimeout(() => frame.remove(), 1000) }, 250)
}

const branch = () => useSession.getState().user?.branchName ?? 'Osampim Hotel'
const m = (n: number) => esc(formatMoney(n))

/** Guest bill on A4: every posting, taxes and the balance. */
export function printFolio(f: Folio, stay?: Stay) {
  const live = f.postings.filter((p) => !p.isReversed && !p.reversalOfId)
  const tax = live.reduce((s, p) => s + p.taxAmount, 0)
  printHtml(`Folio ${f.number}`, `<h1>${esc(branch())}</h1><div class="muted">Guest folio ${esc(f.number)}${f.reservationNumber ? ` · booking ${esc(f.reservationNumber)}` : ''}</div>
    <div class="grid2 box"><div><b>${esc(f.name)}</b>${f.corporateName ? `<br>${esc(f.corporateName)}` : ''}</div>
    <div>${stay ? `Room ${esc(stay.roomNumber)} · ${esc(stay.roomTypeName)}<br>${esc(fmtDay(stay.arrival, { day: 'numeric', month: 'short', year: 'numeric' }))} – ${esc(fmtDay(stay.departure, { day: 'numeric', month: 'short', year: 'numeric' }))}` : ''}</div></div>
    <table><thead><tr><th>Date</th><th>Description</th><th class="n">Charges</th><th class="n">Credits</th></tr></thead><tbody>
    ${live.map((p) => `<tr><td>${esc(fmtDay(p.businessDate))}</td><td>${esc(p.description)}${p.reference && p.kind !== 'Pos' ? ` <span class="muted">(${esc(p.reference)})</span>` : ''}</td><td class="n">${p.amount > 0 ? m(p.amount) : ''}</td><td class="n">${p.amount < 0 ? m(-p.amount) : ''}</td></tr>`).join('')}
    </tbody><tfoot><tr><td></td><td>Totals</td><td class="n">${m(live.filter((p) => p.amount > 0).reduce((s, p) => s + p.amount, 0))}</td><td class="n">${m(-live.filter((p) => p.amount < 0).reduce((s, p) => s + p.amount, 0))}</td></tr>
    <tr><td></td><td>Balance due</td><td class="n" colspan="2">${m(f.balance)}</td></tr></tfoot></table>
    <p class="muted">Includes taxes and levies of ${m(tax)} (VAT, NHIL, GETFund, COVID-19 levy and tourism levy as applicable).</p>
    <p style="margin-top:28px">Guest signature: ______________________________</p>`)
}

export function printInvoice(i: Invoice) {
  printHtml(`Invoice ${i.number}`, `<h1>${esc(branch())}</h1><div class="muted">Invoice ${esc(i.number)}${i.status === 'Void' ? ' · VOID' : ''}</div>
    <div class="grid2 box"><div><b>Bill to</b><br>${esc(i.corporateName)}${i.corporateAddress ? `<br>${esc(i.corporateAddress)}` : ''}${i.corporateTin ? `<br>TIN ${esc(i.corporateTin)}` : ''}</div>
    <div>Issued: ${esc(fmtDay(i.issueDate, { day: 'numeric', month: 'long', year: 'numeric' }))}<br>Due: <b>${esc(fmtDay(i.dueDate, { day: 'numeric', month: 'long', year: 'numeric' }))}</b></div></div>
    <table><thead><tr><th>Description</th><th class="n">Amount</th></tr></thead><tbody>${i.lines.map((l) => `<tr><td>${esc(l.description)}</td><td class="n">${m(l.amount)}</td></tr>`).join('')}</tbody>
    <tfoot><tr><td>Total (taxes included)</td><td class="n">${m(i.total)}</td></tr>${i.amountPaid ? `<tr><td>Paid</td><td class="n">${m(i.amountPaid)}</td></tr>` : ''}<tr><td>Balance due</td><td class="n">${m(i.balance)}</td></tr></tfoot></table>
    ${i.payments.length ? `<h2>Payments</h2><table>${i.payments.map((p) => `<tr><td>${esc(fmtDay(p.receivedAt.slice(0, 10)))}</td><td>${esc(DEPOSIT_LABEL[p.method])}${p.reference ? ` · ${esc(p.reference)}` : ''}</td><td class="n">${m(p.amount)}</td></tr>`).join('')}</table>` : ''}
    <p class="muted">Guest folios are available on request.</p>`)
}

export function printAudit(r: AuditReport) {
  const stat = (label: string, value: string) => `<div class="box"><div class="muted">${esc(label)}</div><div class="big">${esc(value)}</div></div>`
  const lines = (rows: AuditLine[]) => rows.map((l) => `<tr><td>${esc(l.label)}</td><td class="muted">${esc(l.detail ?? '')}</td><td class="n">${m(l.amount)}</td></tr>`).join('')
  printHtml(`Night audit ${r.businessDate}`, `<h1>${esc(branch())}</h1><div class="muted">Night audit · business date ${esc(fmtDay(r.businessDate, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }))} · run ${esc(new Date(r.runAt).toLocaleString('en-GH'))}${r.runBy ? ` by ${esc(r.runBy)}` : ''}</div>
    <div class="grid">${stat('Occupancy', `${r.occupancy}% (${r.roomsSold}/${r.roomsAvailable})`)}${stat('ADR', formatMoney(r.adr))}${stat('RevPAR', formatMoney(r.revPar))}${stat('Room revenue', formatMoney(r.roomRevenue))}
    ${stat('Other revenue', formatMoney(r.otherRevenue))}${stat('Taxes', formatMoney(r.taxTotal))}${stat('Money received', formatMoney(r.payments))}${stat('Arr / dep / no-show', `${r.arrivals} / ${r.departures} / ${r.noShows}`)}</div>
    <h2>Revenue</h2><table>${lines(r.revenueByKind)}</table><h2>Money received</h2><table>${lines(r.paymentsByMethod)}</table>
    <h2>In house (${r.inHouse.length})</h2><table><thead><tr><th>Room</th><th>Guest</th><th>Booking</th><th class="n">Rate</th><th class="n">Balance</th></tr></thead><tbody>
    ${r.inHouse.map((x) => `<tr><td>${esc(x.roomNumber)}</td><td>${esc(x.guestName)}</td><td>${esc(x.reservationNumber)}</td><td class="n">${m(x.rate)}</td><td class="n">${m(x.balance)}</td></tr>`).join('')}</tbody></table>
    ${r.noShowBookings.length ? `<h2>No-shows</h2><ul>${r.noShowBookings.map((x) => `<li>${esc(x)}</li>`).join('')}</ul>` : ''}
    ${r.notes.length ? `<h2>Notes</h2><ul>${r.notes.map((x) => `<li>${esc(x)}</li>`).join('')}</ul>` : ''}
    ${r.outOfOrder ? `<p class="muted">${r.outOfOrder} room(s) out of order.</p>` : ''}
    <p style="margin-top:24px">Night auditor: ______________________ &nbsp; Manager: ______________________</p>`)
}
