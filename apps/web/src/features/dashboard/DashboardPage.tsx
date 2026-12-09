import { useEffect, useMemo, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, Navigate } from 'react-router-dom'
import { Store, MonitorSmartphone, Users, DatabaseBackup, Server, Boxes, Wallet, ReceiptText, Calculator, Undo2, TrendingUp, TrendingDown, type LucideIcon } from 'lucide-react'
import { PageHeader } from '@/components/ui/page'
import { Card, CardContent, CardHeader, CardTitle, CardDescription } from '@/components/ui/card'
import { Badge } from '@/components/ui/badge'
import { useSession } from '@/stores/session'
import { get } from '@/lib/api'
import type { Outlet, Terminal, Paged, User } from '@/features/settings/types'
import { cn, formatDateTime } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import type { SalesSummary } from '@/features/reports/types'

type SystemInfo = { product: string; version: string; environment: string; deploymentMode: string; modules: string[]; serverTime: string }
type BackupStatus = { lastRunAt?: string | null; isStale: boolean; lastError?: string | null }


/** The kit's tinted icon tiles, in its four colours. */
const TONES = {
  violet: 'bg-[#e4e4ff] text-[#8280ff] dark:bg-[#8280ff] dark:text-white',
  amber: 'bg-[#fff3d6] text-[#fec53d] dark:bg-[#fec53d] dark:text-white',
  green: 'bg-[#d9f7e8] text-[#4ad991] dark:bg-[#4ad991] dark:text-white',
  coral: 'bg-[#ffded1] text-[#ff9066] dark:bg-[#ff9066] dark:text-white',
} as const

/** A figure with its icon and, when there is one, the change against a comparison ("8.5% Up from yesterday"). */
function StatCard({ label, value, icon: Icon, tone, change, compare, note, to }: {
  label: string; value: string; icon: LucideIcon; tone: keyof typeof TONES; change?: number | null; compare?: string; note?: React.ReactNode; to?: string
}) {
  const body = (
    <Card className="h-full p-4 transition hover:-translate-y-0.5 sm:p-5">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <div className="text-xs font-semibold text-muted-foreground sm:text-sm">{label}</div>
          <div className="mt-2 truncate text-lg font-bold sm:mt-3 sm:text-2xl leading-none tracking-tight tabular-nums">{value}</div>
        </div>
        <div className={cn('hidden h-12 w-12 shrink-0 items-center justify-center rounded-2xl sm:flex', TONES[tone])}><Icon className="h-6 w-6" /></div>
      </div>
      {change != null && Number.isFinite(change) ? (
        <div className="mt-3 flex flex-wrap items-center gap-x-1.5 text-xs sm:mt-5 sm:text-sm">
          {change >= 0 ? <TrendingUp className="h-4 w-4 text-success" /> : <TrendingDown className="h-4 w-4 text-destructive" />}
          <span className={cn('font-semibold', change >= 0 ? 'text-success' : 'text-destructive')}>{Math.abs(change).toFixed(1)}%</span>
          <span className="text-muted-foreground">{change >= 0 ? 'Up' : 'Down'} from {compare}</span>
        </div>
      ) : note ? <div className="mt-3 text-xs text-muted-foreground sm:mt-5 sm:text-sm">{note}</div> : null}
    </Card>
  )
  return to ? <Link to={to} className="block">{body}</Link> : body
}

const pct = (now?: number, before?: number) => (now == null || before == null || before === 0 ? null : ((now - before) / before) * 100)
const iso = (d: Date) => d.toLocaleDateString('en-CA')

/** Takings per day, as an area under a line, with the day under the pointer called out. */
function SalesChart({ days }: { days: { day: string; total: number }[] }) {
  const [hover, setHover] = useState<number | null>(null)
  const box = useRef<HTMLDivElement>(null)
  const [W, setW] = useState(1000)
  useEffect(() => {
    if (!box.current) return
    const ro = new ResizeObserver(([e]) => setW(Math.max(280, Math.round(e.contentRect.width))))
    ro.observe(box.current)
    return () => ro.disconnect()
  }, [])
  const H = W < 600 ? 220 : 300, P = { l: 48, r: 12, t: 24, b: 30 }
  const ticks = Math.max(3, Math.min(8, Math.floor(W / 110)))
  const max = Math.max(1, ...days.map((d) => d.total))
  const top = Math.pow(10, Math.floor(Math.log10(max))) * Math.ceil(max / Math.pow(10, Math.floor(Math.log10(max))))
  const x = (i: number) => P.l + (i * (W - P.l - P.r)) / Math.max(1, days.length - 1)
  const y = (v: number) => H - P.b - (v / top) * (H - P.t - P.b)
  const line = days.map((d, i) => `${i ? 'L' : 'M'}${x(i).toFixed(1)},${y(d.total).toFixed(1)}`).join(' ')
  const area = `${line} L${x(days.length - 1)},${H - P.b} L${x(0)},${H - P.b} Z`
  const h = hover != null ? days[hover] : null
  return (
    <div ref={box} className="w-full">
    <svg viewBox={`0 0 ${W} ${H}`} width={W} height={H} className="block h-auto w-full" role="img" aria-label="Takings per day"
      onMouseMove={(e) => { const r = (e.currentTarget as SVGSVGElement).getBoundingClientRect(); const px = ((e.clientX - r.left) / r.width) * W; setHover(Math.max(0, Math.min(days.length - 1, Math.round(((px - P.l) / (W - P.l - P.r)) * (days.length - 1))))) }}
      onMouseLeave={() => setHover(null)}>
      <defs>
        <linearGradient id="dash-area" x1="0" x2="0" y1="0" y2="1">
          <stop offset="0%" stopColor="var(--primary)" stopOpacity="0.28" />
          <stop offset="100%" stopColor="var(--primary)" stopOpacity="0" />
        </linearGradient>
      </defs>
      {[0, 0.25, 0.5, 0.75, 1].map((f) => (
        <g key={f}>
          <line x1={P.l} x2={W - P.r} y1={y(top * f)} y2={y(top * f)} stroke="var(--border)" strokeDasharray={f ? '0' : '0'} />
          <text x={P.l - 10} y={y(top * f) + 4} textAnchor="end" fontSize="12" fill="var(--muted-foreground)">{top * f >= 1000 ? `${(top * f / 1000).toFixed(top * f % 1000 ? 1 : 0)}k` : Math.round(top * f)}</text>
        </g>
      ))}
      {days.map((d, i) => (i % Math.ceil(days.length / ticks) === 0 || (i === days.length - 1 && i % Math.ceil(days.length / ticks) > Math.ceil(days.length / ticks) / 2)) && (
        <text key={d.day} x={x(i)} y={H - 10} textAnchor={i === days.length - 1 ? 'end' : i === 0 ? 'start' : 'middle'} fontSize="12" fill="var(--muted-foreground)">{new Date(d.day).toLocaleDateString('en-GH', { day: 'numeric', month: 'short' })}</text>
      ))}
      <path d={area} fill="url(#dash-area)" />
      <path d={line} fill="none" stroke="var(--primary)" strokeWidth="2.5" strokeLinejoin="round" />
      {days.map((d, i) => (W >= 600 || hover === i) && <circle key={d.day} cx={x(i)} cy={y(d.total)} r={hover === i ? 5 : 3} fill="var(--card)" stroke="var(--primary)" strokeWidth="2" />)}
      {h && hover != null && (
        <g>
          <line x1={x(hover)} x2={x(hover)} y1={P.t} y2={H - P.b} stroke="var(--primary)" strokeOpacity="0.3" />
          <g transform={`translate(${Math.min(Math.max(x(hover), P.l + 70), W - P.r - 70)},${Math.max(y(h.total) - 22, 18)})`}>
            <rect x="-70" y="-18" width="140" height="30" rx="8" fill="var(--primary)" />
            <text y="2" textAnchor="middle" fontSize="13" fontWeight="700" fill="white">{formatMoney(h.total)}</text>
          </g>
        </g>
      )}
    </svg>
    </div>
  )
}

/**
 * Dashboard: shows live configuration and system health only. Revenue, occupancy, stock and vendor tiles
 * are added by the sprints that make those numbers real (blueprint area 02).
 */
/** Sprint 5.5: staff who only work a facility desk (gym, pool) start at the desk; everyone else at the dashboard. */
export function HomePage() {
  const has = useSession((s) => s.has)
  const deskOnly = !has('memberships.view') && has('memberships.checkin|memberships.daypass') && !has('org.view') && !has('reports.view') && !has('sales.sell') && !has('frontdesk.view')
  return deskOnly ? <Navigate to="/memberships/check-in" replace /> : <DashboardPage />
}

export function DashboardPage() {
  const user = useSession((s) => s.user)
  const has = useSession((s) => s.has)
  const canOrg = has('org.view')
  const info = useQuery({ queryKey: ['system-info'], queryFn: () => get<SystemInfo>('/api/system/info') })
  const outlets = useQuery({ queryKey: ['outlets'], enabled: canOrg, queryFn: () => get<Outlet[]>('/api/outlets') })
  const terminals = useQuery({ queryKey: ['terminals'], enabled: canOrg, queryFn: () => get<Terminal[]>('/api/terminals') })
  const users = useQuery({ queryKey: ['users', '', false], enabled: has('identity.users.view'), queryFn: () => get<Paged<User>>('/api/users', { pageSize: 1 }) })
  const backups = useQuery({ queryKey: ['backups'], enabled: has('system.backups.manage'), queryFn: () => get<BackupStatus>('/api/system/backups') })
  const canReports = has('reports.view')
  const today = new Date(), yesterday = new Date(Date.now() - 86_400_000), monthAgo = new Date(Date.now() - 29 * 86_400_000)
  const salesToday = useQuery({ queryKey: ['dash-sales', iso(today)], enabled: canReports, queryFn: () => get<SalesSummary>('/api/reports/sales/summary', { from: iso(today), to: iso(today) }), refetchInterval: 120_000 })
  const salesYesterday = useQuery({ queryKey: ['dash-sales', iso(yesterday)], enabled: canReports, queryFn: () => get<SalesSummary>('/api/reports/sales/summary', { from: iso(yesterday), to: iso(yesterday) }) })
  const sales30 = useQuery({ queryKey: ['dash-sales-30', iso(today)], enabled: canReports, queryFn: () => get<SalesSummary>('/api/reports/sales/summary', { from: iso(monthAgo), to: iso(today) }) })
  const days = useMemo(() => {
    const by = new Map((sales30.data?.days ?? []).map((d) => [d.day.slice(0, 10), d.total]))
    return Array.from({ length: 30 }, (_, i) => { const d = iso(new Date(monthAgo.getTime() + i * 86_400_000)); return { day: d, total: by.get(d) ?? 0 } })
  }, [sales30.data]) // eslint-disable-line react-hooks/exhaustive-deps
  const t = salesToday.data, y = salesYesterday.data
  const stockAlerts = useQuery({ queryKey: ['inv-alerts'], enabled: has('inventory.view'), queryFn: () => get<{ lowStock: unknown[]; expiring: unknown[]; negativeCount: number }>('/api/inventory/alerts') })

  const hour = new Date().getHours()
  const greeting = hour < 12 ? 'Good morning' : hour < 17 ? 'Good afternoon' : 'Good evening'
  const tenMinAgo = Date.now() - 10 * 60 * 1000
  const onlineTerminals = terminals.data?.filter((t) => t.lastSeenAt && new Date(t.lastSeenAt).getTime() > tenMinAgo).length

  const tiles = [
    has('inventory.view') && { label: 'Stock alerts', value: stockAlerts.data ? String(stockAlerts.data.lowStock.length + stockAlerts.data.expiring.length + stockAlerts.data.negativeCount) : '…', icon: Boxes, to: '/inventory/stock', warn: !!stockAlerts.data && stockAlerts.data.lowStock.length + stockAlerts.data.negativeCount > 0 },
    canOrg && { label: 'Active outlets', value: outlets.data ? String(outlets.data.filter((o) => o.isActive).length) : '…', icon: Store, to: '/settings/outlets' },
    canOrg && { label: 'Terminals online', value: terminals.data ? `${onlineTerminals} / ${terminals.data.length}` : '…', icon: MonitorSmartphone, to: '/settings/terminals' },
    has('identity.users.view') && { label: 'Active users', value: users.data ? String(users.data.totalCount) : '…', icon: Users, to: '/settings/users' },
    has('system.backups.manage') && { label: 'Last backup', value: backups.data ? (backups.data.lastRunAt ? formatDateTime(backups.data.lastRunAt) : 'Never') : '…', icon: DatabaseBackup, to: '/settings/system', warn: backups.data?.isStale },
  ].filter(Boolean) as { label: string; value: string; icon: typeof Store; to: string; warn?: boolean }[]

  return (
    <>
      <PageHeader title={`${greeting}, ${user?.fullName.split(' ')[0] ?? ''}`} description={[user?.branchName, user?.outletName, user?.terminalCode].filter(Boolean).join(' · ') || 'Back office'} />
      {canReports && (
        <>
          <div className="grid grid-cols-2 gap-3 sm:gap-5 xl:grid-cols-4">
            <StatCard label="Takings today" value={t ? formatMoney(t.total) : '…'} icon={Wallet} tone="violet" change={pct(t?.total, y?.total)} compare="yesterday" to="/reports/sales" />
            <StatCard label="Bills today" value={t ? String(t.bills) : '…'} icon={ReceiptText} tone="amber" change={pct(t?.bills, y?.bills)} compare="yesterday" to="/reports/sales" />
            <StatCard label="Average bill" value={t ? formatMoney(t.averageBill) : '…'} icon={Calculator} tone="green" change={pct(t?.averageBill, y?.averageBill)} compare="yesterday" to="/reports/sales" />
            <StatCard label="Refunds today" value={t ? formatMoney(t.refundTotal) : '…'} icon={Undo2} tone="coral" note={t ? `${t.refunds} refund${t.refunds === 1 ? '' : 's'}, ${t.voids} void${t.voids === 1 ? '' : 's'}` : undefined} to="/reports/sales" />
          </div>
          <Card className="mt-5 p-4 sm:mt-6 md:p-6">
            <div className="mb-4 flex items-center justify-between gap-3">
              <h2 className="text-lg font-bold">Sales details</h2>
              <span className="rounded-lg border bg-field px-3 py-1 text-xs font-semibold text-muted-foreground">Last 30 days · {sales30.data ? formatMoney(sales30.data.total) : '…'}</span>
            </div>
            {sales30.isLoading ? <div className="py-16 text-center text-sm text-muted-foreground">Loading…</div> : <SalesChart days={days} />}
          </Card>
        </>
      )}
      {tiles.length > 0 && (
        <div className={cn('grid grid-cols-2 gap-3 sm:gap-5 xl:grid-cols-4', canReports && 'mt-6')}>
          {tiles.map((x, i) => (
            <StatCard key={x.label} label={x.label} value={x.value} icon={x.icon} tone={(['violet', 'amber', 'green', 'coral'] as const)[i % 4]} to={x.to}
              note={x.warn ? <Badge variant="warning">{x.label === 'Stock alerts' ? 'Needs attention' : 'Backup overdue'}</Badge> : undefined} />
          ))}
        </div>
      )}
      <div className="mt-6 grid gap-4 lg:grid-cols-2">
        <Card>
          <CardHeader>
            <CardTitle className="flex items-center gap-2"><Server className="h-4 w-4" /> Server</CardTitle>
            <CardDescription>Connection and deployment details</CardDescription>
          </CardHeader>
          <CardContent className="text-sm">
            {info.data ? (
              <dl className="grid grid-cols-2 gap-y-2">
                <dt className="text-muted-foreground">Version</dt><dd>{info.data.version}</dd>
                <dt className="text-muted-foreground">Mode</dt><dd>{info.data.deploymentMode}</dd>
                <dt className="text-muted-foreground">Environment</dt><dd>{info.data.environment}</dd>
                <dt className="text-muted-foreground">Modules</dt><dd>{info.data.modules.join(', ')}</dd>
              </dl>
            ) : info.error ? <span className="text-destructive">Server unreachable — working offline.</span> : 'Loading…'}
          </CardContent>
        </Card>
        {canOrg && (
          <Card>
            <CardHeader>
              <CardTitle>Getting started</CardTitle>
              <CardDescription>What to set up before the first sale</CardDescription>
            </CardHeader>
            <CardContent className="text-sm space-y-2">
              <p>1. Fill in the company details and tax numbers under <Link className="underline" to="/settings/company">Settings → Company</Link>.</p>
              <p>2. Create the outlets you operate, then connect each till and tablet under <Link className="underline" to="/settings/terminals">Terminals</Link> (they ask to join; you approve).</p>
              <p>3. Add staff <Link className="underline" to="/settings/users">users</Link> with roles and PINs.</p>
              <p>4. Confirm the <Link className="underline" to="/settings/taxes">tax components</Link> match your GRA registration.</p>
            </CardContent>
          </Card>
        )}
      </div>
    </>
  )
}
