import { useState } from 'react'
import { Link, NavLink, Outlet, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { AlertTriangle, ArrowLeft, Check, ChevronLeft, ChevronRight, ClipboardCopy, DatabaseBackup, KeyRound, Plus, ShieldOff } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { cn, formatDateTime } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { BarChart, LineChart, Spark } from './charts'
import type { CloudAlert, CloudSite, Metrics, Overview, SiteCard, SiteDetail, SiteKey, SystemInfo } from './types'

const iso = (d: Date) => { const x = new Date(d); x.setMinutes(x.getMinutes() - x.getTimezoneOffset()); return x.toISOString().slice(0, 10) }
const shift = (day: string, n: number) => { const d = new Date(day + 'T12:00:00'); d.setDate(d.getDate() + n); return iso(d) }
const dayLabel = (day: string) => new Date(day + 'T12:00:00').toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short' })
const short = (day: string) => new Date(day + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })
const m = (x: Metrics, k: string) => x[k] ?? 0
const pct = (v: number) => `${v.toFixed(v >= 10 ? 0 : 1)}%`
const ago = (at: string | null) => {
  if (!at) return 'never'
  const min = Math.round((Date.now() - new Date(at).getTime()) / 60_000)
  return min < 2 ? 'just now' : min < 90 ? `${min} min ago` : min < 48 * 60 ? `${Math.round(min / 60)} h ago` : `${Math.round(min / 1440)} days ago`
}

const SEVERITY: Record<CloudAlert['severity'], 'destructive' | 'warning' | 'secondary'> = { Critical: 'destructive', Warning: 'warning', Info: 'secondary' }

export function useSystemInfo() {
  return useQuery({ queryKey: ['system-info'], queryFn: () => get<SystemInfo>('/api/system/info'), staleTime: 10 * 60_000 })
}

/** The owners' area on the cloud hub. */
export function CloudLayout() {
  const has = useSession((s) => s.has)
  const info = useSystemInfo()
  if (info.isLoading) return <Loading />
  if (!info.data?.cloudHub)
    return (
      <PageHeader title="All properties"
        description="This page is on your cloud hub: the server in the cloud that every property reports to. To send this property's figures to your hub, open Settings → Cloud." />
    )
  const tabs = [{ to: 'overview', label: 'Overview', p: 'cloud.view' }, { to: 'alerts', label: 'Alerts', p: 'cloud.view' }, { to: 'properties', label: 'Properties', p: 'cloud.manage' }]
  return (
    <div className="space-y-5">
      <nav className="-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0">
        {tabs.filter((t) => has(t.p)).map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>
            {t.label}
          </NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

function Tile({ label, value, note, tone }: { label: string; value: string; note?: string; tone?: 'bad' }) {
  return (
    <div className="rounded-xl border bg-card px-4 py-3">
      <div className="text-sm text-muted-foreground">{label}</div>
      <div className={cn('mt-0.5 text-2xl font-semibold tabular-nums', tone === 'bad' && 'text-destructive')}>{value}</div>
      {note && <div className="text-xs text-muted-foreground">{note}</div>}
    </div>
  )
}

function DayPicker({ day, setDay }: { day: string; setDay: (d: string) => void }) {
  const today = iso(new Date())
  return (
    <div className="flex items-center gap-1">
      <Button size="icon" variant="outline" aria-label="Day before" onClick={() => setDay(shift(day, -1))}><ChevronLeft /></Button>
      <Input type="date" className="h-9 w-40" value={day} max={today} onChange={(e) => e.target.value && setDay(e.target.value)} aria-label="Day" />
      <Button size="icon" variant="outline" aria-label="Next day" disabled={day >= today} onClick={() => setDay(shift(day, 1))}><ChevronRight /></Button>
      {day !== today && <Button size="sm" variant="ghost" onClick={() => setDay(today)}>Today</Button>}
    </div>
  )
}

function useAck() {
  const qc = useQueryClient()
  return useMutation({
    mutationFn: (id: string) => post(`/api/cloud/alerts/${id}/ack`),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['cloud-overview'] }); qc.invalidateQueries({ queryKey: ['cloud-alerts'] }); qc.invalidateQueries({ queryKey: ['cloud-site'] }) },
    onError: (e) => toast.error(e.message),
  })
}

function AlertList({ alerts, showSite = true }: { alerts: CloudAlert[]; showSite?: boolean }) {
  const ack = useAck()
  if (alerts.length === 0) return <p className="text-sm text-muted-foreground">Nothing needs your attention.</p>
  return (
    <ul className="divide-y divide-border">
      {alerts.map((a) => (
        <li key={a.id} className="flex items-start justify-between gap-3 py-2 text-sm">
          <div className="min-w-0">
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant={SEVERITY[a.severity]}>{a.severity}</Badge>
              {showSite && <Link to={`/cloud/sites/${a.siteId}`} className="font-medium hover:underline">{a.siteName}</Link>}
              <span className="text-xs text-muted-foreground">since {formatDateTime(a.raisedAt)}{a.clearedAt ? `, cleared ${formatDateTime(a.clearedAt)}` : ''}</span>
            </div>
            <p className="mt-0.5">{a.message}</p>
          </div>
          {!a.clearedAt && (a.acknowledgedAt
            ? <span className="shrink-0 text-xs text-muted-foreground">Seen by {a.acknowledgedByName}</span>
            : <Button size="sm" variant="ghost" onClick={() => ack.mutate(a.id)}><Check /> Seen</Button>)}
        </li>
      ))}
    </ul>
  )
}

export function OverviewPage() {
  const [day, setDay] = useState(iso(new Date()))
  const q = useQuery({ queryKey: ['cloud-overview', day], queryFn: () => get<Overview>('/api/cloud/overview', { date: day }), refetchInterval: 60_000 })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const o = q.data!
  const cur = o.currencies.length === 1 ? o.currencies[0] : undefined
  const money = (v: number) => formatMoney(v, cur)
  const t = o.totals
  const days = Array.from({ length: 14 }, (_, i) => shift(o.date, i - 13))
  const totalByDay = days.map((d) => o.trend.filter((p) => p.date === d).reduce((a, p) => a + p.sales + p.rooms, 0))
  const offline = o.sites.filter((s) => !s.online).length
  return (
    <>
      <PageHeader title="All properties" description={`${o.sites.length} propert${o.sites.length === 1 ? 'y' : 'ies'} reporting to this hub${offline ? `, ${offline} not heard from` : ''}. Figures arrive every few minutes.`}
        actions={<DayPicker day={day} setDay={setDay} />} />
      {o.currencies.length > 1 && <p className="mb-3 text-sm text-destructive">The properties use different currencies ({o.currencies.join(', ')}); totals add them as they are.</p>}
      {o.sites.length === 0 ? (
        <div className="rounded-xl border bg-card p-6 text-sm text-muted-foreground">
          No property reports here yet. Add one under <Link className="underline" to="/cloud/properties">Properties</Link>, then enter its key on that property's server (Settings → Cloud).
        </div>
      ) : (
        <>
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Tile label="Takings" value={money(m(t, 'revenue.total'))} note="Outlets, rooms, folio extras and events" />
            <Tile label="Outlet sales" value={money(m(t, 'sales.total'))} note={`${m(t, 'sales.bills')} bills`} />
            <Tile label="Rooms sold" value={m(t, 'rooms.available') ? pct(m(t, 'rooms.occupancy')) : '—'}
              note={m(t, 'rooms.available') ? `${m(t, 'rooms.occupied')} of ${m(t, 'rooms.available')} rooms, ADR ${money(m(t, 'rooms.adr'))}${m(t, 'rooms.revenue_estimated') ? ' (before the night audit)' : ''}` : 'No rooms'} />
            <Tile label="Till variance" value={money(m(t, 'cash.variance'))} tone={m(t, 'cash.variance') < 0 ? 'bad' : undefined} note={`${m(t, 'cash.sessions')} till(s) closed`} />
          </div>

          <div className="mt-5 grid gap-5 lg:grid-cols-[1.4fr_1fr]">
            <section className="rounded-xl border bg-card p-4">
              <h2 className="mb-2 font-semibold">Takings, last 14 days</h2>
              <BarChart label="Takings across all properties by day" format={money} points={days.map((d, i) => ({ label: dayLabel(d), value: totalByDay[i] }))} />
            </section>
            <section className="rounded-xl border bg-card p-4">
              <h2 className="mb-2 flex items-center gap-2 font-semibold"><AlertTriangle className="h-4 w-4" /> Needs attention</h2>
              <AlertList alerts={o.alerts.filter((a) => !a.acknowledgedAt).slice(0, 8)} />
              {o.alerts.length > 0 && <Link to="/cloud/alerts" className="mt-2 inline-block text-sm underline">All alerts</Link>}
            </section>
          </div>

          <div className="mt-5 overflow-x-auto">
            <Table>
              <THead><TR><TH>Property</TH><TH className="text-right">Takings</TH><TH className="text-right">Outlets</TH><TH className="text-right">Rooms</TH><TH className="text-right">Occupancy</TH>
                <TH className="text-right">Till variance</TH><TH>14 days</TH><TH>Backups</TH></TR></THead>
              <TBody>
                {o.sites.map((s) => <SiteRow key={s.id} s={s} money={money} trend={days.map((d) => o.trend.filter((p) => p.siteId === s.id && p.date === d).reduce((a, p) => a + p.sales + p.rooms, 0))} />)}
                <TR className="font-semibold">
                  <TD>All properties</TD><TD className="text-right tabular-nums">{money(m(t, 'revenue.total'))}</TD><TD className="text-right tabular-nums">{money(m(t, 'sales.total'))}</TD>
                  <TD className="text-right tabular-nums">{money(m(t, 'rooms.revenue'))}</TD><TD className="text-right tabular-nums">{m(t, 'rooms.available') ? pct(m(t, 'rooms.occupancy')) : '—'}</TD>
                  <TD className={cn('text-right tabular-nums', m(t, 'cash.variance') < 0 && 'text-destructive')}>{money(m(t, 'cash.variance'))}</TD><TD /><TD />
                </TR>
              </TBody>
            </Table>
          </div>
        </>
      )}
    </>
  )
}

function backupState(b: SiteCard['backup']): { label: string; tone: 'success' | 'warning' | 'destructive' | 'secondary' } {
  if (!b) return { label: 'Unknown', tone: 'secondary' }
  if (b.lastError) return { label: 'Failing', tone: 'destructive' }
  if (!b.lastRunAt || Date.now() - new Date(b.lastRunAt).getTime() > 26 * 3600_000) return { label: 'Stale', tone: 'warning' }
  if (!b.offsiteTarget) return { label: 'On site only', tone: 'warning' }
  if (b.offsiteError) return { label: 'Off-site failing', tone: 'destructive' }
  return { label: 'Off-site, encrypted', tone: 'success' }
}

function SiteRow({ s, money, trend }: { s: SiteCard; money: (v: number) => string; trend: number[] }) {
  const b = backupState(s.backup)
  return (
    <TR>
      <TD>
        <Link to={`/cloud/sites/${s.id}`} className="flex items-center gap-2 font-medium hover:underline">
          <span className={cn('h-2 w-2 shrink-0 rounded-full', s.online ? 'bg-success' : 'bg-destructive')} aria-hidden />{s.name}
        </Link>
        <div className="text-xs text-muted-foreground">{s.online ? 'Online' : `Offline, last seen ${ago(s.lastSeenAt)}`}{s.openAlerts ? ` · ${s.openAlerts} alert${s.openAlerts === 1 ? '' : 's'}` : ''}</div>
      </TD>
      <TD className="text-right tabular-nums">{money(m(s.metrics, 'revenue.total'))}</TD>
      <TD className="text-right tabular-nums">{money(m(s.metrics, 'sales.total'))}</TD>
      <TD className="text-right tabular-nums">{m(s.metrics, 'rooms.available') ? money(m(s.metrics, 'rooms.revenue')) : '—'}</TD>
      <TD className="text-right tabular-nums">{m(s.metrics, 'rooms.available') ? pct(m(s.metrics, 'rooms.occupancy')) : '—'}</TD>
      <TD className={cn('text-right tabular-nums', m(s.metrics, 'cash.variance') < 0 && 'text-destructive')}>{money(m(s.metrics, 'cash.variance'))}</TD>
      <TD><Spark values={trend} label={`${s.name}: takings over 14 days`} /></TD>
      <TD><Badge variant={b.tone}>{b.label}</Badge></TD>
    </TR>
  )
}

export function AlertsPage() {
  const [open, setOpen] = useState(true)
  const q = useQuery({ queryKey: ['cloud-alerts', open], queryFn: () => get<CloudAlert[]>('/api/cloud/alerts', { open }) })
  return (
    <>
      <PageHeader title="Alerts" description="Raised from each property's reports: servers gone quiet, backups at risk, tills short, heavy voids. They clear by themselves when the cause goes away." />
      <div className="mb-3 flex gap-2">
        <Button size="sm" variant={open ? 'default' : 'secondary'} onClick={() => setOpen(true)}>Open</Button>
        <Button size="sm" variant={!open ? 'default' : 'secondary'} onClick={() => setOpen(false)}>Last 300</Button>
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : <div className="rounded-xl border bg-card px-4"><AlertList alerts={q.data!} /></div>}
    </>
  )
}

const LIVE: [string, string][] = [
  ['now.in_house', 'Guests in house'], ['now.open_bills', 'Open bills'], ['now.staff_on_duty', 'Staff on duty'], ['now.guest_requests_open', 'Guest requests open'],
  ['now.guest_orders_waiting', 'Guest orders waiting'], ['now.maint_open', 'Maintenance open'], ['now.maint_overdue', 'Maintenance overdue'],
  ['now.offline_pending', 'Till operations waiting to sync'], ['now.offline_failed', 'Till operations failed'], ['now.gateway_unapplied', 'Gateway payments not recorded'],
]

export function SitePage() {
  const { id = '' } = useParams()
  const [range, setRange] = useState(30)
  const q = useQuery({ queryKey: ['cloud-site', id, range], queryFn: () => get<SiteDetail>(`/api/cloud/sites/${id}`, { from: shift(iso(new Date()), -(range - 1)) }), refetchInterval: 60_000 })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const d = q.data!
  const s = d.site
  const money = (v: number) => formatMoney(v, s.currency ?? undefined)
  const t = d.periodTotals
  const b = backupState(s.backup)
  const outlets = d.breakdowns.filter((x) => x.key === 'sales.outlet')
  const methods = d.breakdowns.filter((x) => x.key === 'sales.method')
  const hasRooms = d.series.some((p) => m(p.metrics, 'rooms.available') > 0)
  return (
    <>
      <Link to="/cloud/overview" className="mb-2 inline-flex items-center gap-1 text-sm text-muted-foreground hover:underline"><ArrowLeft className="h-4 w-4" /> All properties</Link>
      <PageHeader title={s.name}
        description={`${s.online ? 'Online' : `Offline, last seen ${ago(s.lastSeenAt)}`}${s.appVersion ? ` · version ${s.appVersion}` : ''}${s.branchName && s.branchName !== s.name ? ` · ${s.branchName}` : ''}`}
        actions={<div className="flex gap-1">{[7, 30, 90].map((n) => <Button key={n} size="sm" variant={range === n ? 'default' : 'secondary'} onClick={() => setRange(n)}>{n} days</Button>)}</div>} />
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Tile label={`Takings, ${range} days`} value={money(m(t, 'revenue.total'))} />
        <Tile label="Outlet sales" value={money(m(t, 'sales.total'))} note={`${m(t, 'sales.bills')} bills, average ${money(m(t, 'sales.average_bill'))}`} />
        {hasRooms
          ? <Tile label="Occupancy" value={pct(m(t, 'rooms.occupancy'))} note={`ADR ${money(m(t, 'rooms.adr'))}, RevPAR ${money(m(t, 'rooms.revpar'))}`} />
          : <Tile label="Refunds" value={money(m(t, 'sales.refunds'))} note={`${m(t, 'sales.refund_count')} refund(s)`} />}
        <Tile label="Till variance" value={money(m(t, 'cash.variance'))} tone={m(t, 'cash.variance') < 0 ? 'bad' : undefined} note={`${m(t, 'cash.short_sessions')} short of ${m(t, 'cash.sessions')} till(s)`} />
      </div>

      <div className="mt-5 grid gap-5 lg:grid-cols-2">
        <section className="rounded-xl border bg-card p-4">
          <h2 className="mb-2 font-semibold">Takings by day</h2>
          <BarChart label={`${s.name}: takings by day`} format={money}
            points={d.series.map((p) => ({ label: dayLabel(p.date), value: m(p.metrics, 'revenue.total'), note: m(p.metrics, 'rooms.revenue_estimated') ? 'rooms before the audit' : undefined }))} />
        </section>
        {hasRooms && (
          <section className="rounded-xl border bg-card p-4">
            <h2 className="mb-2 font-semibold">Occupancy by night</h2>
            <LineChart label={`${s.name}: occupancy by night`} format={pct} max={100} points={d.series.map((p) => ({ label: dayLabel(p.date), value: m(p.metrics, 'rooms.occupancy') }))} />
          </section>
        )}
      </div>

      <div className="mt-5 grid gap-5 lg:grid-cols-3">
        <section className="rounded-xl border bg-card p-4">
          <h2 className="mb-2 font-semibold">{d.breakdownDate ? `Sales on ${short(d.breakdownDate)}` : 'Sales'}</h2>
          <Table><TBody>
            {outlets.length === 0 && <EmptyRow colSpan={2}>No sales.</EmptyRow>}
            {outlets.map((x) => <TR key={x.label}><TD>{x.label}</TD><TD className="text-right tabular-nums">{money(x.value)}</TD></TR>)}
          </TBody></Table>
          <h3 className="mb-1 mt-4 text-sm font-semibold text-muted-foreground">Paid by</h3>
          <Table><TBody>
            {methods.length === 0 && <EmptyRow colSpan={2}>No payments.</EmptyRow>}
            {methods.map((x) => <TR key={x.label}><TD>{x.label}</TD><TD className="text-right tabular-nums">{money(x.value)}</TD></TR>)}
          </TBody></Table>
        </section>
        <section className="rounded-xl border bg-card p-4">
          <h2 className="mb-2 font-semibold">Right now</h2>
          <dl className="grid grid-cols-[1fr_auto] gap-x-4 gap-y-1 text-sm">
            {LIVE.filter(([k]) => k in s.now).map(([k, label]) => (
              <div key={k} className="contents"><dt className="text-muted-foreground">{label}</dt><dd className={cn('text-right tabular-nums', /failed|overdue|unapplied/.test(k) && s.now[k] > 0 && 'text-destructive')}>{s.now[k]}</dd></div>
            ))}
            {Object.keys(s.now).length === 0 && <dd className="col-span-2 text-muted-foreground">Not reported yet.</dd>}
          </dl>
          <h3 className="mb-1 mt-4 flex items-center gap-2 text-sm font-semibold"><DatabaseBackup className="h-4 w-4" /> Backups <Badge variant={b.tone}>{b.label}</Badge></h3>
          {s.backup && (
            <dl className="grid grid-cols-[auto_1fr] gap-x-3 text-sm">
              <dt className="text-muted-foreground">On the server</dt><dd>{s.backup.lastRunAt ? ago(s.backup.lastRunAt) : 'none yet'}</dd>
              <dt className="text-muted-foreground">Off-site</dt><dd>{s.backup.offsiteTarget ? `${s.backup.lastOffsiteAt ? ago(s.backup.lastOffsiteAt) : 'not yet'} to ${s.backup.offsiteTarget}` : 'not set up'}</dd>
              {(s.backup.lastError || s.backup.offsiteError) && <dd className="col-span-2 text-destructive">{s.backup.lastError ?? s.backup.offsiteError}</dd>}
            </dl>
          )}
        </section>
        <section className="rounded-xl border bg-card p-4">
          <h2 className="mb-2 font-semibold">Alerts, last 14 days</h2>
          <AlertList alerts={d.alerts} showSite={false} />
        </section>
      </div>

      <details className="mt-5 rounded-xl border bg-card p-4">
        <summary className="cursor-pointer font-semibold">Figures by day</summary>
        <div className="mt-3 overflow-x-auto">
          <Table>
            <THead><TR><TH>Day</TH><TH className="text-right">Takings</TH><TH className="text-right">Outlets</TH><TH className="text-right">Bills</TH>{hasRooms && <><TH className="text-right">Rooms</TH><TH className="text-right">Sold</TH><TH className="text-right">Occupancy</TH><TH className="text-right">ADR</TH></>}<TH className="text-right">Till variance</TH><TH className="text-right">Voids</TH></TR></THead>
            <TBody>
              {[...d.series].reverse().map((p) => (
                <TR key={p.date}>
                  <TD className="whitespace-nowrap">{dayLabel(p.date)}</TD><TD className="text-right tabular-nums">{money(m(p.metrics, 'revenue.total'))}</TD>
                  <TD className="text-right tabular-nums">{money(m(p.metrics, 'sales.total'))}</TD><TD className="text-right tabular-nums">{m(p.metrics, 'sales.bills')}</TD>
                  {hasRooms && <><TD className="text-right tabular-nums">{money(m(p.metrics, 'rooms.revenue'))}{m(p.metrics, 'rooms.revenue_estimated') ? '*' : ''}</TD>
                    <TD className="text-right tabular-nums">{m(p.metrics, 'rooms.occupied')}/{m(p.metrics, 'rooms.available')}</TD><TD className="text-right tabular-nums">{pct(m(p.metrics, 'rooms.occupancy'))}</TD>
                    <TD className="text-right tabular-nums">{money(m(p.metrics, 'rooms.adr'))}</TD></>}
                  <TD className={cn('text-right tabular-nums', m(p.metrics, 'cash.variance') < 0 && 'text-destructive')}>{money(m(p.metrics, 'cash.variance'))}</TD>
                  <TD className="text-right tabular-nums">{m(p.metrics, 'sales.voids')}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
          {hasRooms && <p className="mt-2 text-xs text-muted-foreground">* Booked rates; replaced by the posted figures after the night audit.</p>}
        </div>
      </details>
    </>
  )
}

function KeyDialog({ k, onClose }: { k: SiteKey; onClose: () => void }) {
  const [copied, setCopied] = useState(false)
  const copy = async () => { try { await navigator.clipboard.writeText(k.key); setCopied(true) } catch { toast.error('Copy did not work; select the key and copy it') } }
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Key for ${k.site.name}`} description="Shown only now. On that property's server open Settings → Cloud, enter this hub's address and paste the key.">
        <div className="flex items-start gap-2 rounded-md border bg-muted/40 p-3">
          <code className="min-w-0 flex-1 select-all break-all text-sm">{k.key}</code>
          <Button size="sm" variant="ghost" onClick={copy} aria-label="Copy key">{copied ? <Check /> : <ClipboardCopy />}</Button>
        </div>
        <p className="text-sm text-muted-foreground">Hub address: <span className="font-mono">{window.location.origin}</span></p>
        <DialogFooter><Button onClick={onClose}>I have copied it</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

export function PropertiesPage() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['cloud-sites'], queryFn: () => get<CloudSite[]>('/api/cloud/sites') })
  const [adding, setAdding] = useState(false)
  const [name, setName] = useState('')
  const [shown, setShown] = useState<SiteKey | null>(null)
  const [revoking, setRevoking] = useState<CloudSite | null>(null)
  const [renaming, setRenaming] = useState<CloudSite | null>(null)
  const [newName, setNewName] = useState('')
  const refresh = () => { qc.invalidateQueries({ queryKey: ['cloud-sites'] }); qc.invalidateQueries({ queryKey: ['cloud-overview'] }) }
  const add = useMutation({ mutationFn: () => post<SiteKey>('/api/cloud/sites', { name }), onSuccess: (k) => { refresh(); setAdding(false); setName(''); setShown(k) }, onError: (e) => toast.error(e.message) })
  const newKey = useMutation({ mutationFn: (id: string) => post<SiteKey>(`/api/cloud/sites/${id}/key`), onSuccess: (k) => { refresh(); setShown(k) }, onError: (e) => toast.error(e.message) })
  const revoke = useMutation({ mutationFn: (id: string) => post(`/api/cloud/sites/${id}/revoke`), onSuccess: () => { refresh(); setRevoking(null); toast.success('Cut off') }, onError: (e) => toast.error(e.message) })
  const rename = useMutation({ mutationFn: (v: { id: string; name: string }) => put(`/api/cloud/sites/${v.id}`, { name: v.name }), onSuccess: () => { refresh(); setRenaming(null) }, onError: (e) => toast.error(e.message) })
  return (
    <>
      <PageHeader title="Properties" description="Each property's server reports here with its own key. Replace a key if it leaks or the server is replaced; cut a property off to stop its reports."
        actions={<Button onClick={() => setAdding(true)}><Plus /> Add property</Button>} />
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Property</TH><TH>Key</TH><TH>Server</TH><TH>Last report</TH><TH /></TR></THead>
            <TBody>
              {(q.data ?? []).length === 0 && <EmptyRow colSpan={5}>Add your first property to get its key.</EmptyRow>}
              {q.data?.map((s) => (
                <TR key={s.id} className={s.status === 'Revoked' ? 'opacity-60' : undefined}>
                  <TD>
                    <button type="button" className="font-medium hover:underline" title="Rename" onClick={() => { setRenaming(s); setNewName(s.name) }}>{s.name}</button>
                    {s.status === 'Revoked' && <Badge variant="outline" className="ml-2">Cut off</Badge>}
                    <div className="text-xs text-muted-foreground">Added by {s.createdByName}, {formatDateTime(s.createdAt)}</div>
                  </TD>
                  <TD className="font-mono text-xs">{s.keyPrefix}…</TD>
                  <TD className="text-sm">{s.linkedAt ? <>{s.branchName ?? '—'}{s.appVersion && <span className="text-muted-foreground"> · v{s.appVersion}</span>}<div className="text-xs text-muted-foreground">{s.lastAddress}</div></> : <span className="text-muted-foreground">Not connected yet</span>}</TD>
                  <TD className="text-sm">{ago(s.lastSeenAt)}{s.lastSnapshotDate && <div className="text-xs text-muted-foreground">Figures to {short(s.lastSnapshotDate)}</div>}</TD>
                  <TD className="whitespace-nowrap text-right">
                    <Button size="sm" variant="ghost" loading={newKey.isPending && newKey.variables === s.id} onClick={() => newKey.mutate(s.id)}><KeyRound /> {s.status === 'Revoked' ? 'Restore with new key' : 'New key'}</Button>
                    {s.status === 'Active' && <Button size="sm" variant="ghost" className="text-destructive" onClick={() => setRevoking(s)}><ShieldOff /> Cut off</Button>}
                  </TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      {adding && (
        <Dialog open onOpenChange={(o) => !o && setAdding(false)}>
          <DialogContent title="Add a property" description="You get a key to enter on that property's server.">
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); add.mutate() }}>
              <Field label="Name"><Input required maxLength={128} autoFocus placeholder="e.g. Osampim Lodge, Ada" value={name} onChange={(e) => setName(e.target.value)} /></Field>
              <DialogFooter><Button type="button" variant="ghost" onClick={() => setAdding(false)}>Cancel</Button><Button type="submit" loading={add.isPending}>Add and show key</Button></DialogFooter>
            </form>
          </DialogContent>
        </Dialog>
      )}
      {revoking && (
        <Dialog open onOpenChange={(o) => !o && setRevoking(null)}>
          <DialogContent title={`Cut off ${revoking.name}?`} description="Its key stops working at once and its reports are refused. Its figures so far stay here. You can restore it later with a new key.">
            <DialogFooter><Button variant="ghost" onClick={() => setRevoking(null)}>Keep</Button><Button variant="destructive" loading={revoke.isPending} onClick={() => revoke.mutate(revoking.id)}>Cut off</Button></DialogFooter>
          </DialogContent>
        </Dialog>
      )}
      {renaming && (
        <Dialog open onOpenChange={(o) => !o && setRenaming(null)}>
          <DialogContent title="Rename property">
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); rename.mutate({ id: renaming.id, name: newName }) }}>
              <Field label="Name"><Input required maxLength={128} autoFocus value={newName} onChange={(e) => setNewName(e.target.value)} /></Field>
              <DialogFooter><Button type="button" variant="ghost" onClick={() => setRenaming(null)}>Cancel</Button><Button type="submit" loading={rename.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        </Dialog>
      )}
      {shown && <KeyDialog k={shown} onClose={() => setShown(null)} />}
    </>
  )
}
