import { NavLink, Outlet } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { cn } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { Badge } from '@/components/ui/badge'
import type { EventDetail, Package, Settings, Venue } from './types'

const TABS = [{ to: 'overview', label: 'Overview' }, { to: 'bookings', label: 'Bookings' }, { to: 'calendar', label: 'Calendar' }, { to: 'setup', label: 'Venues & packages' }]

export function EventsLayout() {
  return (
    <div className="space-y-5">
      <nav className="-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0">
        {TABS.map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>{t.label}</NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

export const money = (v: number) => formatMoney(v)
export const fmtDate = (iso: string | null) => (iso ? new Date(iso.length === 10 ? iso + 'T12:00:00' : iso).toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' }) : '—')
export const fmtShort = (iso: string) => new Date(iso.length === 10 ? iso + 'T12:00:00' : iso).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })
export const fmtTime = (iso: string) => new Date(iso).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })
export const fmtSpan = (a: string, b: string) => {
  const s = new Date(a), e = new Date(b)
  return s.toDateString() === e.toDateString() ? `${fmtDate(a)}, ${fmtTime(a)}–${fmtTime(b)}` : `${fmtDate(a)} ${fmtTime(a)} – ${fmtDate(b)} ${fmtTime(b)}`
}
/** "2027-02-14T10:00" (datetime-local) ⇄ ISO */
export const toLocalInput = (iso: string) => { const d = new Date(iso); d.setMinutes(d.getMinutes() - d.getTimezoneOffset()); return d.toISOString().slice(0, 16) }
export const fromLocalInput = (v: string) => new Date(v).toISOString()

export const useSettings = () => useQuery({ queryKey: ['ev-settings'], queryFn: () => get<Settings>('/api/events/settings'), staleTime: 10 * 60_000 })
export const useVenues = () => useQuery({ queryKey: ['venues'], queryFn: () => get<Venue[]>('/api/events/venues') })
export const usePackages = () => useQuery({ queryKey: ['packages'], queryFn: () => get<Package[]>('/api/events/packages') })

const V: Record<string, 'warning' | 'success' | 'outline' | 'secondary' | 'destructive' | 'accent'> = { Enquiry: 'secondary', Quoted: 'warning', Confirmed: 'accent', Invoiced: 'success', Cancelled: 'outline' }
export const StatusBadge = ({ s }: { s: string }) => <Badge variant={V[s] ?? 'outline'}>{s}</Badge>

const esc = (s: string) => s.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]!))

/** Prints the quotation (before the invoice) or the consolidated final invoice. */
export function printEvent(e: EventDetail, settings: Settings | undefined, company = 'Osampim POS') {
  const s = e.summary
  const invoice = s.status === 'Invoiced'
  const title = invoice ? `Invoice ${s.invoiceNumber}` : s.status === 'Confirmed' ? `Booking confirmation ${s.number}` : `Quotation ${s.number}`
  const guests = e.finalGuests ?? s.guests
  const html = `<!doctype html><html><head><meta charset="utf-8"><title>${esc(title)}</title><style>
    @page { size: A4; margin: 14mm } body { font: 10.5pt system-ui, sans-serif; color: #111 } h1 { font-size: 16pt; margin: 0 } .s { color: #555 }
    table { width: 100%; border-collapse: collapse; margin-top: 5mm } td, th { padding: 4px 6px; border-bottom: 1px solid #ddd; text-align: left; vertical-align: top } th { font-size: 9pt; color: #555 }
    .n { text-align: right; font-variant-numeric: tabular-nums } .t td { font-weight: 700; border-top: 1.5px solid #111 } .g { display: flex; justify-content: space-between; gap: 8mm; margin-top: 4mm }
  </style></head><body><div class="g"><div><h1>${esc(company)}</h1><div class="s">${esc(title)}</div></div>
  <div class="n">${new Date().toLocaleDateString('en-GB')}${e.quoteValidUntil && !invoice ? `<br><span class="s">valid until ${fmtDate(e.quoteValidUntil)}</span>` : ''}</div></div>
  <div class="g"><div><b>${esc(s.clientCompany ?? s.clientName)}</b>${s.clientCompany ? `<br>${esc(s.clientName)}` : ''}${e.clientPhone ? `<br>${esc(e.clientPhone)}` : ''}${e.clientTin ? `<br>TIN ${esc(e.clientTin)}` : ''}</div>
  <div class="n"><b>${esc(s.title)}</b><br>${esc(fmtSpan(s.startAt, s.endAt))}<br>${guests} guests · ${esc(e.venueBookings.map((v) => v.venue).join(', ') || 'off-site')}</div></div>
  <table><tr><th>Item</th><th class="n">Qty</th><th class="n">Unit</th><th class="n">GH₵</th></tr>
  ${e.lines.map((l) => `<tr><td>${esc(l.description)}${l.perGuest ? ' <span class="s">(per guest)</span>' : ''}</td><td class="n">${l.perGuest ? guests * l.qty : l.qty}</td><td class="n">${formatMoney(l.unitPrice)}</td><td class="n">${formatMoney(l.amount)}</td></tr>`).join('')}
  <tr><td colspan="3" class="n">Subtotal</td><td class="n">${formatMoney(e.subtotal)}</td></tr>
  ${e.discount ? `<tr><td colspan="3" class="n">Discount</td><td class="n">-${formatMoney(e.discount)}</td></tr>` : ''}
  ${e.taxes.map((t) => `<tr><td colspan="3" class="n">${esc(t.name)} ${(t.rate * 100).toFixed(1)}%${e.pricesIncludeTax ? ' (included)' : ''}</td><td class="n">${formatMoney(t.amount)}</td></tr>`).join('')}
  <tr class="t"><td colspan="3">Total</td><td class="n">${formatMoney(s.total)}</td></tr>
  ${s.paid ? `<tr><td colspan="3" class="n">Paid</td><td class="n">${formatMoney(s.paid)}</td></tr><tr class="t"><td colspan="3">Balance</td><td class="n">${formatMoney(s.balance)}</td></tr>` : ''}</table>
  ${!invoice ? `<table><tr><th>Payment plan</th><th>Due</th><th class="n">GH₵</th></tr>${e.instalments.map((i) => `<tr><td>${esc(i.label)}</td><td>${fmtDate(i.dueDate)}</td><td class="n">${formatMoney(i.amount)}</td></tr>`).join('')}</table>
  <p class="s">The booking is confirmed on payment of the deposit of ${formatMoney(s.depositRequired)}${settings ? ` (${settings.depositPercent}%)` : ''}. Venues are held from the date of this quotation until it expires.</p>` : ''}
  ${e.notes ? `<p class="s">${esc(e.notes)}</p>` : ''}</body></html>`
  const w = window.open('', '_blank'); if (!w) return
  w.document.write(html); w.document.close(); w.focus(); setTimeout(() => w.print(), 300)
}
