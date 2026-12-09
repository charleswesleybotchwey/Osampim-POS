import { NavLink, Outlet, useSearchParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { FileSpreadsheet, FileText, Printer } from 'lucide-react'
import { get } from '@/lib/api'
import { cn } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { exportCsv, exportXlsx, printTables, type ReportMeta, type ReportTable } from '@/lib/export'
import { useSession } from '@/stores/session'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import type { Outlet as OutletDto } from '@/features/settings/types'

const TABS = [
  { to: 'sales', label: 'Sales', permission: 'reports.view' },
  { to: 'group', label: 'All branches', permission: 'reports.view' },
  { to: 'products', label: 'Products & margins', permission: 'reports.view' },
  { to: 'cashiers', label: 'Cashiers', permission: 'reports.view' },
  { to: 'tips', label: 'Tips', permission: 'reports.view' },
  { to: 'staff', label: 'Staff', permission: 'reports.view' },
  { to: 'kitchen', label: 'Kitchen times', permission: 'reports.view' },
  { to: 'stock-value', label: 'Stock value', permission: 'inventory.valuation' },
  { to: 'stock-movement', label: 'Stock movement', permission: 'inventory.valuation' },
]

export function ReportsLayout() {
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

// ---------- period & outlet filters (kept in the URL so a report can be bookmarked or shared) ----------

export const isoDay = (d: Date) => d.toLocaleDateString('en-CA')
const addDays = (d: Date, n: number) => { const x = new Date(d); x.setDate(x.getDate() + n); return x }

export const PRESETS: { key: string; label: string; range: () => [Date, Date] }[] = [
  { key: 'today', label: 'Today', range: () => [new Date(), new Date()] },
  { key: 'yesterday', label: 'Yesterday', range: () => [addDays(new Date(), -1), addDays(new Date(), -1)] },
  { key: 'week', label: 'This week', range: () => { const d = new Date(); const monday = addDays(d, -((d.getDay() + 6) % 7)); return [monday, d] } },
  { key: '7d', label: 'Last 7 days', range: () => [addDays(new Date(), -6), new Date()] },
  { key: 'month', label: 'This month', range: () => { const d = new Date(); return [new Date(d.getFullYear(), d.getMonth(), 1), d] } },
  { key: 'lastmonth', label: 'Last month', range: () => { const d = new Date(); return [new Date(d.getFullYear(), d.getMonth() - 1, 1), new Date(d.getFullYear(), d.getMonth(), 0)] } },
  { key: '30d', label: 'Last 30 days', range: () => [addDays(new Date(), -29), new Date()] },
]

export function useReportFilters() {
  const [params, setParams] = useSearchParams()
  const today = isoDay(new Date())
  const from = params.get('from') ?? today
  const to = params.get('to') ?? from
  const outletId = params.get('outlet') ?? ''
  const locationId = params.get('location') ?? ''
  const set = (patch: Record<string, string>) => {
    const next = new URLSearchParams(params)
    for (const [k, v] of Object.entries(patch)) { if (v) next.set(k, v); else next.delete(k) }
    setParams(next, { replace: true })
  }
  return { from, to, outletId, locationId, set }
}

export function periodLabel(from: string, to: string) {
  const f = (s: string) => new Date(`${s}T00:00:00`).toLocaleDateString('en-GH', { day: 'numeric', month: 'short', year: 'numeric' })
  return from === to ? f(from) : `${f(from)} – ${f(to)}`
}

export function useOutlets() {
  const canOrg = useSession((s) => s.has('org.view'))
  return useQuery({ queryKey: ['outlets'], enabled: canOrg, queryFn: () => get<OutletDto[]>('/api/outlets'), staleTime: 5 * 60_000 })
}

/** Period presets, from/to dates and (optionally) an outlet or location picker. */
export function FilterBar({ outlet = true, location, children }: { outlet?: boolean; location?: { id: string; name: string }[]; children?: React.ReactNode }) {
  const { from, to, outletId, locationId, set } = useReportFilters()
  const outlets = useOutlets()
  const active = PRESETS.find((p) => { const [a, b] = p.range(); return isoDay(a) === from && isoDay(b) === to })?.key ?? ''
  return (
    <div className="flex flex-wrap items-end gap-2 rounded-xl border bg-card p-3">
      <Select className="h-9 w-40" value={active} onChange={(e) => { const p = PRESETS.find((x) => x.key === e.target.value); if (p) { const [a, b] = p.range(); set({ from: isoDay(a), to: isoDay(b) }) } }} aria-label="Period">
        <option value="">Custom dates</option>
        {PRESETS.map((p) => <option key={p.key} value={p.key}>{p.label}</option>)}
      </Select>
      <Input type="date" className="h-9 w-40" value={from} max={to} onChange={(e) => e.target.value && set({ from: e.target.value })} aria-label="From" />
      <span className="pb-2 text-sm text-muted-foreground">to</span>
      <Input type="date" className="h-9 w-40" value={to} min={from} onChange={(e) => e.target.value && set({ to: e.target.value })} aria-label="To" />
      {outlet && outlets.data && outlets.data.length > 1 && (
        <Select className="h-9 w-48" value={outletId} onChange={(e) => set({ outlet: e.target.value })} aria-label="Outlet">
          <option value="">All outlets</option>
          {outlets.data.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}
        </Select>
      )}
      {location && (
        <Select className="h-9 w-48" value={locationId} onChange={(e) => set({ location: e.target.value })} aria-label="Location">
          <option value="">All locations</option>
          {location.map((l) => <option key={l.id} value={l.id}>{l.name}</option>)}
        </Select>
      )}
      <div className="ml-auto flex flex-wrap gap-2">{children}</div>
    </div>
  )
}

/** Excel / CSV / Print buttons for users with reports.export. */
// eslint-disable-next-line @typescript-eslint/no-explicit-any
export function ExportButtons({ meta, tables, summary, csv }: { meta: ReportMeta; tables: ReportTable<any>[]; summary?: { label: string; value: string }[]; csv?: ReportTable<any> }) {
  const can = useSession((s) => s.has('reports.export'))
  const company = useSession((s) => s.user?.branchName ?? undefined)
  if (!can) return null
  const m = { ...meta, company: meta.company ?? company }
  const disabled = tables.every((t) => t.rows.length === 0)
  return (
    <>
      <Button variant="outline" size="sm" disabled={disabled} onClick={() => exportXlsx(m, tables)}><FileSpreadsheet /> Excel</Button>
      {csv && <Button variant="outline" size="sm" disabled={csv.rows.length === 0} onClick={() => exportCsv(m, csv)}><FileText /> CSV</Button>}
      <Button variant="outline" size="sm" disabled={disabled} onClick={() => printTables(m, tables, summary)}><Printer /> Print / PDF</Button>
    </>
  )
}

export function Kpi({ label, value, hint, tone }: { label: string; value: string; hint?: string; tone?: 'good' | 'bad' }) {
  return (
    <div className="rounded-xl border bg-card p-4">
      <div className="text-xs text-muted-foreground">{label}</div>
      <div className={cn('mt-1 text-xl font-semibold tabular-nums', tone === 'good' && 'text-success', tone === 'bad' && 'text-destructive')}>{value}</div>
      {hint && <div className="mt-0.5 text-xs text-muted-foreground">{hint}</div>}
    </div>
  )
}

/** Simple column chart (no chart library): one bar per point, value on hover. */
export function Columns({ points, format = formatMoney, height = 140 }: { points: { label: string; value: number; title?: string }[]; format?: (v: number) => string; height?: number }) {
  const max = Math.max(...points.map((p) => p.value), 0)
  const step = Math.max(1, Math.ceil(points.length / 8))
  return (
    <div>
      <div className="flex items-end gap-[2px]" style={{ height }}>
        {points.map((p, i) => (
          <div key={i} className="group relative flex h-full flex-1 items-end" title={`${p.title ?? p.label}: ${format(p.value)}`}>
            <div className="w-full rounded-t bg-accent/80 transition-colors group-hover:bg-accent" style={{ height: max > 0 ? `${Math.max(p.value > 0 ? 2 : 0, (p.value / max) * 100)}%` : 0 }} />
          </div>
        ))}
      </div>
      <div className="mt-1 flex gap-[2px] text-[10px] text-muted-foreground">
        {points.map((p, i) => <div key={i} className="flex-1 truncate text-center">{i % step === 0 ? p.label : ''}</div>)}
      </div>
    </div>
  )
}

/** Horizontal share bars for a ranked list. */
export function ShareBars({ rows, format = formatMoney }: { rows: { label: string; value: number; extra?: string }[]; format?: (v: number) => string }) {
  const total = rows.reduce((s, r) => s + Math.max(0, r.value), 0)
  return (
    <div className="space-y-2">
      {rows.map((r) => (
        <div key={r.label}>
          <div className="flex justify-between gap-2 text-sm"><span className="truncate">{r.label}</span><span className="tabular-nums text-muted-foreground">{format(r.value)}{total > 0 ? ` · ${((r.value / total) * 100).toFixed(1)}%` : ''}{r.extra ? ` · ${r.extra}` : ''}</span></div>
          <div className="mt-1 h-1.5 rounded-full bg-muted"><div className="h-1.5 rounded-full bg-accent" style={{ width: total > 0 ? `${(Math.max(0, r.value) / total) * 100}%` : 0 }} /></div>
        </div>
      ))}
      {rows.length === 0 && <div className="text-sm text-muted-foreground">No sales in this period.</div>}
    </div>
  )
}

export function Panel({ title, children, className, actions }: { title: string; children: React.ReactNode; className?: string; actions?: React.ReactNode }) {
  return (
    <section className={cn('min-w-0 rounded-xl border bg-card p-4', className)}>
      <div className="mb-3 flex items-center justify-between gap-2"><h2 className="font-semibold">{title}</h2>{actions}</div>
      <div className="min-w-0 overflow-x-auto">{children}</div>
    </section>
  )
}

export const pct = (v: number) => `${(v * 100).toFixed(1)}%`
export const qty = (v: number) => v.toLocaleString('en-GH', { maximumFractionDigits: 3 })
