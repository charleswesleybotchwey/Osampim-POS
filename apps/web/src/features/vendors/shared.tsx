import { NavLink, Outlet } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { cn } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { Badge } from '@/components/ui/badge'
import { Select } from '@/components/ui/input'
import type { MoneyAccount, Statement, VendorSummary } from './types'

const TABS = [
  { to: 'list', label: 'Vendors', permission: 'vendors.view' },
  { to: 'statements', label: 'Statements', permission: 'vendors.view' },
  { to: 'utilities', label: 'Utilities & charges', permission: 'vendors.view' },
  { to: 'performance', label: 'Performance', permission: 'vendors.view' },
]

export function VendorsLayout() {
  const has = useSession((s) => s.has)
  return (
    <div className="space-y-5">
      <nav className="-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0">
        {TABS.filter((t) => has(t.permission)).map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>
            {t.label}
          </NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

export const useVendors = (includeInactive = false) =>
  useQuery({ queryKey: ['vendors', includeInactive], queryFn: () => get<VendorSummary[]>('/api/vendors', { includeInactive }) })
export const useMoneyAccounts = (enabled = true) =>
  useQuery({ queryKey: ['vendor-accounts'], enabled, queryFn: () => get<MoneyAccount[]>('/api/vendors/accounts'), staleTime: 5 * 60_000 })

export const money = (v: number) => formatMoney(v)
export const todayIso = () => new Date().toLocaleDateString('en-CA')
export const addDays = (iso: string, n: number) => { const d = new Date(iso + 'T12:00:00'); d.setDate(d.getDate() + n); return d.toLocaleDateString('en-CA') }
export const monthStart = (iso: string) => iso.slice(0, 8) + '01'
export const lastMonth = () => { const d = new Date(); d.setDate(1); d.setDate(0); const to = d.toLocaleDateString('en-CA'); return { from: monthStart(to), to } }
export const fmtDate = (iso: string | null) => (iso ? new Date(iso.length === 10 ? iso + 'T12:00:00' : iso).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }) : '—')

export function VendorSelect({ value, onChange, className, all }: { value: string; onChange: (id: string) => void; className?: string; all?: boolean }) {
  const v = useVendors()
  return (
    <Select className={className} value={value} onChange={(e) => onChange(e.target.value)} required={!all}>
      <option value="">{all ? 'All vendors' : 'Vendor…'}</option>
      {(v.data ?? []).map((x) => <option key={x.id} value={x.id}>{x.name} · {x.code}</option>)}
    </Select>
  )
}

const V: Record<string, 'warning' | 'success' | 'outline' | 'secondary' | 'destructive' | 'accent'> = {
  Draft: 'outline', Issued: 'warning', Settled: 'success', Cancelled: 'outline', Active: 'success', Terminated: 'outline',
}
export const StatusBadge = ({ status }: { status: string }) => <Badge variant={V[status] ?? 'outline'}>{status}</Badge>

/** Positive: the hotel owes the vendor; negative: the vendor owes the hotel. */
export const BalanceText = ({ value }: { value: number }) =>
  value === 0 ? <span className="text-muted-foreground">—</span>
    : <span className={cn('tabular-nums', value < 0 && 'text-destructive')}>{value > 0 ? `${money(value)} due to them` : `${money(-value)} owed by them`}</span>

const esc = (s: string) => s.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]!))

/** Prints a vendor statement on A4. */
export function printStatement(s: Statement, company = 'Osampim POS') {
  const html = `<!doctype html><html><head><meta charset="utf-8"><title>${esc(s.number)}</title><style>
    @page { size: A4; margin: 14mm } body { font: 10.5pt system-ui, sans-serif; color: #111 } h1 { font-size: 15pt; margin: 0 } .s { color: #555 }
    table { width: 100%; border-collapse: collapse; margin-top: 6mm } td, th { padding: 4px 6px; border-bottom: 1px solid #ddd; text-align: left } th { font-size: 9pt; color: #555 }
    .n { text-align: right; font-variant-numeric: tabular-nums } .t td { font-weight: 700; border-top: 1.5px solid #111 } .g { display: flex; justify-content: space-between; margin-top: 4mm }
  </style></head><body><h1>${esc(company)} — vendor statement</h1>
  <div class="g"><div><b>${esc(s.vendorName)}</b><br><span class="s">${fmtDate(s.periodFrom)} – ${fmtDate(s.periodTo)}</span></div>
  <div class="n">${esc(s.number)}<br><span class="s">${s.status}${s.issuedAt ? ' ' + fmtDate(s.issuedAt) : ''}</span></div></div>
  <table><tr><th>Item</th><th class="n">GH₵</th></tr>${s.lines.map((l) => `<tr><td>${esc(l.description)}</td><td class="n">${formatMoney(l.amount)}</td></tr>`).join('')}
  <tr class="t"><td>${s.net >= 0 ? 'Due to you' : 'Due from you'}</td><td class="n">${formatMoney(Math.abs(s.net))}</td></tr></table>
  ${s.settlements.length ? `<table><tr><th>Settled</th><th>Reference</th><th class="n">GH₵</th></tr>${s.settlements.map((x) => `<tr><td>${fmtDate(x.date)} · ${esc(x.number)}</td><td>${esc(x.reference ?? '')}</td><td class="n">${formatMoney(Math.abs(x.amount))}</td></tr>`).join('')}</table>` : ''}
  <p class="s">${s.bills} bills. Commission ${s.commissionPercent}% on ${formatMoney(s.commissionBase)}.${s.status === 'Issued' ? ` Outstanding ${formatMoney(Math.abs(s.outstanding))}.` : ''}</p></body></html>`
  const w = window.open('', '_blank'); if (!w) return
  w.document.write(html); w.document.close(); w.focus(); setTimeout(() => w.print(), 300)
}
