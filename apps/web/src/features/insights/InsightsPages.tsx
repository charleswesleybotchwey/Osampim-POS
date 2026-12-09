import { useRef, useState } from 'react'
import { NavLink, Outlet } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Check, FileUp, MessageSquareText, Play, RefreshCw, Send, ShieldCheck, X } from 'lucide-react'
import { apiBase, get, post } from '@/lib/api'
import { cn, formatDateTime, uuid } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card, CardContent } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import type { Brief, Demand, Flag, ForecastDay, Occupancy, Price, Reorder, Scan, ScanOptions, Turn, DayValue } from './types'

const TABS = [
  { to: 'assistant', label: 'Assistant', permission: 'intelligence.view' },
  { to: 'forecasts', label: 'Forecasts', permission: 'intelligence.view' },
  { to: 'pricing', label: 'Room prices', permission: 'intelligence.view' },
  { to: 'flags', label: 'Till flags', permission: 'intelligence.flags' },
  { to: 'scans', label: 'Scan invoices', permission: 'accounting.expense.create' },
]

export function InsightsLayout() {
  const has = useSession((s) => s.has)
  return (
    <div className="space-y-5">
      <nav className="-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0">
        {TABS.filter((t) => has(t.permission)).map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>{t.label}</NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

const short = (iso: string) => new Date(iso + 'T12:00:00').toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short' })
const useStatus = () => useQuery({ queryKey: ['intel-status'], queryFn: () => get<{ aiReady: boolean; provider: string }>('/api/intelligence/status'), staleTime: 60_000 })

// ===================== assistant and briefs =====================

const SAMPLES = ['How did we do yesterday?', 'How did the bar do last week?', 'What was occupancy this month?', 'Any refunds or voids this week?', 'How are memberships doing this month?']

export function AssistantPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const status = useStatus()
  const briefs = useQuery({ queryKey: ['intel-briefs'], queryFn: () => get<Brief[]>('/api/intelligence/briefs') })
  const history = useQuery({ queryKey: ['intel-history'], queryFn: () => get<Turn[]>('/api/intelligence/ask/history') })
  const [q, setQ] = useState('')
  const ask = useMutation({
    mutationFn: (question: string) => post<Turn>('/api/intelligence/ask', { question, branchId: null }),
    onSuccess: (t) => { qc.setQueryData<Turn[]>(['intel-history'], (old) => [t, ...(old ?? [])]); setQ('') },
    onError: (e) => toast.error(e.message),
  })
  const run = useMutation({
    mutationFn: () => post<{ flags: number; suggestions: number }>('/api/intelligence/run'),
    onSuccess: (r) => { qc.invalidateQueries({ queryKey: ['intel-briefs'] }); toast.success(`Brief written; ${r.flags} new till flag(s), ${r.suggestions} new price suggestion(s)`) },
    onError: (e) => toast.error(e.message),
  })
  const latest = briefs.data?.[0]
  return (
    <>
      <PageHeader title="Assistant" description={status.data?.aiReady
        ? `Ask about your figures in plain words. Answers use only this hotel's figures (sent to ${status.data.provider} without guest or staff names).`
        : 'Ask about your figures in plain words. Answers are put together from your reports on this server; set up an AI service under Settings → AI for fuller answers.'}
        actions={has('intelligence.manage') && <Button variant="outline" loading={run.isPending} onClick={() => run.mutate()}><Play /> Write yesterday's brief now</Button>} />
      <div className="grid gap-6 lg:grid-cols-[minmax(0,1fr)_380px]">
        <section className="space-y-4">
          <form className="flex gap-2" onSubmit={(e) => { e.preventDefault(); if (q.trim()) ask.mutate(q.trim()) }}>
            <Input autoFocus maxLength={1000} placeholder="e.g. How did the bar do last week?" value={q} onChange={(e) => setQ(e.target.value)} />
            <Button type="submit" loading={ask.isPending} disabled={!q.trim()}><Send /> Ask</Button>
          </form>
          <div className="flex flex-wrap gap-2">
            {SAMPLES.map((s) => <button key={s} type="button" onClick={() => ask.mutate(s)} className="rounded-full border px-3 py-1 text-sm text-muted-foreground hover:bg-secondary hover:text-foreground">{s}</button>)}
          </div>
          {history.isLoading ? <Loading /> : (history.data ?? []).length === 0 ? <p className="text-sm text-muted-foreground">Nothing asked yet.</p> : (
            <ol className="space-y-3">
              {history.data!.map((t) => (
                <li key={t.id} className="rounded-xl border bg-card p-4">
                  <div className="mb-2 flex items-start justify-between gap-3">
                    <p className="font-medium">{t.question}</p>
                    <Badge variant={t.source === 'AI' ? 'accent' : 'secondary'}>{t.source === 'AI' ? 'AI' : 'Built-in'}</Badge>
                  </div>
                  <p className="whitespace-pre-wrap text-sm leading-relaxed">{t.answer}</p>
                  <p className="mt-2 text-xs text-muted-foreground">{formatDateTime(t.createdAt)}</p>
                </li>
              ))}
            </ol>
          )}
        </section>
        <aside className="space-y-3">
          <h2 className="flex items-center gap-2 font-semibold"><MessageSquareText className="h-4 w-4" /> Morning brief</h2>
          {briefs.isLoading ? <Loading /> : !latest ? <p className="text-sm text-muted-foreground">The first brief is written tomorrow morning (or with "Write yesterday's brief now").</p> : (
            <Card>
              <CardContent className="space-y-2 pt-5">
                <p className="whitespace-pre-wrap text-sm leading-relaxed">{latest.text}</p>
                <p className="text-xs text-muted-foreground">{latest.source === 'AI' ? 'Phrased by the AI service' : 'Built-in'} · {formatDateTime(latest.createdAt)}{latest.sentAt ? ' · e-mailed' : ''}</p>
              </CardContent>
            </Card>
          )}
          {(briefs.data ?? []).length > 1 && (
            <details className="text-sm">
              <summary className="cursor-pointer text-muted-foreground">Earlier briefs</summary>
              <ul className="mt-2 space-y-3">{briefs.data!.slice(1).map((b) => <li key={b.id} className="whitespace-pre-wrap border-t pt-2">{b.text}</li>)}</ul>
            </details>
          )}
        </aside>
      </div>
    </>
  )
}

// ===================== forecasts =====================

/** Past days as solid bars, the next days as lighter bars with their likely range; one measure, one axis. */
function DemandChart({ past, forecast, currency, label }: { past: DayValue[]; forecast: ForecastDay[]; currency: string; label: string }) {
  const [hover, setHover] = useState<number | null>(null)
  const points = [...past.map((p) => ({ date: p.date, value: p.value, low: p.value, high: p.value, ahead: false })), ...forecast.map((f) => ({ date: f.date, value: f.expected, low: f.low, high: f.high, ahead: true }))]
  if (points.length === 0) return null
  const W = 640, H = 170, pad = 16
  const max = Math.max(...points.map((p) => p.high), 1)
  const slot = W / points.length, bw = Math.max(3, slot - 3)
  const y = (v: number) => H - pad - (v / max) * (H - pad * 2)
  const shown = points[hover ?? past.length] ?? points[points.length - 1]
  return (
    <figure>
      <div className="mb-1 flex items-baseline justify-between text-sm" aria-live="polite">
        <span className="text-muted-foreground">{short(shown.date)}{shown.ahead ? ' · forecast' : ''}</span>
        <span className="font-semibold tabular-nums">{formatMoney(shown.value, currency)}{shown.ahead && <span className="font-normal text-muted-foreground"> ({formatMoney(shown.low, currency)}–{formatMoney(shown.high, currency)})</span>}</span>
      </div>
      <svg viewBox={`0 0 ${W} ${H}`} className="h-auto w-full" role="img" aria-label={label} onMouseLeave={() => setHover(null)}>
        <line x1={0} x2={W} y1={H - pad} y2={H - pad} className="stroke-border" />
        <line x1={past.length * slot} x2={past.length * slot} y1={4} y2={H - pad} className="stroke-border" strokeDasharray="3 3" />
        {points.map((p, i) => (
          <g key={p.date} onMouseEnter={() => setHover(i)}>
            <rect x={i * slot} y={0} width={slot} height={H} fill="transparent" />
            {p.ahead && <line x1={i * slot + slot / 2} x2={i * slot + slot / 2} y1={y(p.high)} y2={y(p.low)} className="stroke-muted-foreground" strokeWidth={1} />}
            <rect x={i * slot + (slot - bw) / 2} y={y(p.value)} width={bw} height={Math.max(1, H - pad - y(p.value))} rx={2}
              className={cn(p.ahead ? 'fill-primary/35' : 'fill-primary', hover === i && 'fill-accent')} />
          </g>
        ))}
        <text x={2} y={H - 2} className="fill-muted-foreground text-[10px]">{short(points[0].date)}</text>
        <text x={past.length * slot + 4} y={H - 2} className="fill-muted-foreground text-[10px]">next 14 days</text>
      </svg>
    </figure>
  )
}

export function ForecastsPage() {
  const demand = useQuery({ queryKey: ['intel-demand'], queryFn: () => get<Demand>('/api/intelligence/forecast/demand') })
  const occ = useQuery({ queryKey: ['intel-occupancy'], queryFn: () => get<Occupancy>('/api/intelligence/forecast/occupancy') })
  const buy = useQuery({ queryKey: ['intel-buy'], queryFn: () => get<Reorder[]>('/api/intelligence/forecast/purchasing') })
  const d = demand.data
  const cur = d?.currency ?? 'GHS'
  return (
    <>
      <PageHeader title="Forecasts" description="Worked out from the last 8 weeks: each weekday's usual level, adjusted by the recent trend. A guide for staffing, buying and pricing, not a promise." />
      <div className="grid gap-6 xl:grid-cols-2">
        <Card><CardContent className="pt-5">
          <h2 className="mb-2 font-semibold">Takings</h2>
          {demand.isLoading ? <Loading /> : demand.error ? <ErrorBox error={demand.error} /> : <DemandChart past={d!.takings} forecast={d!.takingsForecast} currency={cur} label="Takings, last 28 days and next 14 days" />}
        </CardContent></Card>
        <Card><CardContent className="pt-5">
          <h2 className="mb-2 font-semibold">Outlet sales</h2>
          {demand.isLoading ? <Loading /> : d && <DemandChart past={d.sales} forecast={d.salesForecast} currency={cur} label="Outlet sales, last 28 days and next 14 days" />}
        </CardContent></Card>
      </div>
      {d && (
        <Table className="mt-4">
          <THead><TR><TH>Day</TH><TH className="text-right">Takings expected</TH><TH className="text-right">Likely range</TH><TH className="text-right">Outlet sales expected</TH></TR></THead>
          <TBody>{d.takingsForecast.map((f, i) => (
            <TR key={f.date}><TD>{short(f.date)}</TD><TD className="text-right tabular-nums">{formatMoney(f.expected, cur)}</TD>
              <TD className="text-right tabular-nums text-muted-foreground">{formatMoney(f.low, cur)} – {formatMoney(f.high, cur)}</TD>
              <TD className="text-right tabular-nums">{formatMoney(d.salesForecast[i]?.expected ?? 0, cur)}</TD></TR>
          ))}</TBody>
        </Table>
      )}

      <h2 className="mb-2 mt-8 font-semibold">Rooms, next 30 nights</h2>
      {occ.isLoading ? <Loading /> : occ.error ? <ErrorBox error={occ.error} /> : (occ.data!.nights.length === 0 ? <p className="text-sm text-muted-foreground">No rooms are set up at this branch.</p> : (
        <Table>
          <THead><TR><TH>Night</TH><TH className="text-right">Booked</TH><TH>Expected</TH><TH>By room type</TH></TR></THead>
          <TBody>{occ.data!.nights.map((n) => (
            <TR key={n.night}>
              <TD className="whitespace-nowrap">{short(n.night)}</TD>
              <TD className="text-right tabular-nums">{n.onBooks}/{n.rooms} <span className="text-muted-foreground">({n.onBooksPercent.toFixed(0)}%)</span></TD>
              <TD className="w-48">
                <div className="flex items-center gap-2">
                  <div className="h-2 flex-1 rounded-full bg-secondary" aria-hidden><div className={cn('h-2 rounded-full', n.forecast >= 80 ? 'bg-success' : n.forecast <= 35 ? 'bg-warning' : 'bg-primary')} style={{ width: `${Math.min(100, n.forecast)}%` }} /></div>
                  <span className="w-12 text-right tabular-nums">{n.forecast.toFixed(0)}%</span>
                </div>
              </TD>
              <TD className="text-xs text-muted-foreground">{n.types.map((t) => `${t.roomType} ${t.onBooks}/${t.rooms}`).join(' · ')}</TD>
            </TR>
          ))}</TBody>
        </Table>
      ))}

      <h2 className="mb-2 mt-8 font-semibold">To reorder</h2>
      <p className="mb-2 text-sm text-muted-foreground">Stock that will not last the delivery time (3 days) at the last 4 weeks' pace, or is below its reorder level. Quantities cover two weeks, or up to the maximum level where one is set; orders already on the way are counted.</p>
      {buy.isLoading ? <Loading /> : buy.error ? <ErrorBox error={buy.error} /> : (
        <Table>
          <THead><TR><TH>Item</TH><TH className="text-right">On hand</TH><TH className="text-right">Days left</TH><TH className="text-right">Order</TH><TH className="text-right">About</TH><TH>Why</TH></TR></THead>
          <TBody>
            {buy.data!.length === 0 && <EmptyRow colSpan={6}>Nothing needs ordering now.</EmptyRow>}
            {buy.data!.map((r) => (
              <TR key={r.itemId}>
                <TD><div className="font-medium">{r.name}</div><div className="text-xs text-muted-foreground">{r.sku}{r.group ? ` · ${r.group}` : ''}</div></TD>
                <TD className="text-right tabular-nums">{r.onHand} {r.unit}</TD>
                <TD className={cn('text-right tabular-nums', r.daysLeft != null && r.daysLeft <= 1 && 'font-semibold text-destructive')}>{r.daysLeft != null ? r.daysLeft.toFixed(1) : '—'}</TD>
                <TD className="text-right font-medium tabular-nums">{r.suggestedQty} {r.unit}</TD>
                <TD className="text-right tabular-nums">{formatMoney(r.estimatedCost)}</TD>
                <TD className="text-sm text-muted-foreground">{r.reason}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
    </>
  )
}

// ===================== pricing =====================

export function PricingPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has)('frontdesk.rates.manage')
  const [showDecided, setShowDecided] = useState(false)
  const list = useQuery({ queryKey: ['intel-prices', showDecided], queryFn: () => get<Price[]>('/api/intelligence/pricing', { decided: showDecided || undefined }) })
  const [editing, setEditing] = useState<Price | null>(null)
  const [rate, setRate] = useState('')
  const refresh = useMutation({ mutationFn: () => post<{ added: number }>('/api/intelligence/pricing/refresh'), onSuccess: (r) => { qc.invalidateQueries({ queryKey: ['intel-prices'] }); toast.success(`${r.added} new suggestion(s)`) }, onError: (e) => toast.error(e.message) })
  const decide = useMutation({
    mutationFn: ({ p, apply, rate }: { p: Price; apply: boolean; rate?: number }) => post<Price>(`/api/intelligence/pricing/${p.id}/${apply ? 'apply' : 'dismiss'}`, apply ? { rate: rate ?? null } : undefined),
    onSuccess: (p) => { qc.invalidateQueries({ queryKey: ['intel-prices'] }); setEditing(null); toast.success(p.status === 'Applied' ? `${p.roomType} on ${short(p.night)} is now ${formatMoney(p.suggestedRate)}` : 'Dismissed') },
    onError: (e) => toast.error(e.message),
  })
  return (
    <>
      <PageHeader title="Room prices" description="Suggested rack rates for the next 30 nights, from how full each night is expected to be. Nothing changes until you apply a suggestion; applying sets that night's rate (and updates the booking site and channels)."
        actions={<>
          <Button variant="ghost" className="whitespace-nowrap" onClick={() => setShowDecided((v) => !v)}>{showDecided ? 'Show waiting' : 'Show decided'}</Button>
          {can && <Button variant="outline" loading={refresh.isPending} onClick={() => refresh.mutate()}><RefreshCw /> Work out again</Button>}
        </>} />
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <Table>
          <THead><TR><TH>Night</TH><TH>Room type</TH><TH className="text-right">Now</TH><TH className="text-right">Suggested</TH><TH>Why</TH><TH /></TR></THead>
          <TBody>
            {list.data!.length === 0 && <EmptyRow colSpan={6}>{showDecided ? 'Nothing decided yet.' : 'No changes suggested: rates fit the expected demand.'}</EmptyRow>}
            {list.data!.map((p) => (
              <TR key={p.id}>
                <TD className="whitespace-nowrap">{short(p.night)}</TD>
                <TD>{p.roomType}</TD>
                <TD className="text-right tabular-nums">{formatMoney(p.currentRate)}</TD>
                <TD className="whitespace-nowrap text-right tabular-nums"><span className="font-semibold">{formatMoney(p.suggestedRate)}</span> <span className={p.changePercent > 0 ? 'text-success' : 'text-destructive'}>{p.changePercent > 0 ? '+' : ''}{p.changePercent.toFixed(0)}%</span></TD>
                <TD className="text-sm text-muted-foreground">{p.reason}{p.decidedByName && <div>{p.status} by {p.decidedByName}, {formatDateTime(p.decidedAt)}</div>}</TD>
                <TD className="whitespace-nowrap text-right">
                  {can && p.status === 'Open' && <>
                    <Button size="sm" onClick={() => decide.mutate({ p, apply: true })} loading={decide.isPending && decide.variables?.p.id === p.id && decide.variables.apply}><Check /> Apply</Button>
                    <Button size="sm" variant="ghost" onClick={() => { setEditing(p); setRate(String(p.suggestedRate)) }}>Other rate</Button>
                    <Button size="sm" variant="ghost" title="Dismiss" onClick={() => decide.mutate({ p, apply: false })}><X /></Button>
                  </>}
                </TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {editing && (
        <Dialog open onOpenChange={(o) => !o && setEditing(null)}>
          <DialogContent title={`${editing.roomType}, ${short(editing.night)}`} description={`Now ${formatMoney(editing.currentRate)}; suggested ${formatMoney(editing.suggestedRate)}.`}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); decide.mutate({ p: editing, apply: true, rate: Number(rate) }) }}>
              <Field label="Rate for that night"><Input autoFocus inputMode="decimal" value={rate} onChange={(e) => setRate(e.target.value)} /></Field>
              <DialogFooter><Button type="button" variant="ghost" onClick={() => setEditing(null)}>Cancel</Button><Button type="submit" loading={decide.isPending} disabled={!(Number(rate) > 0)}>Apply {formatMoney(Number(rate) || 0)}</Button></DialogFooter>
            </form>
          </DialogContent>
        </Dialog>
      )}
    </>
  )
}

// ===================== till flags =====================

const SEV: Record<Flag['severity'], 'destructive' | 'warning' | 'secondary'> = { High: 'destructive', Warning: 'warning', Info: 'secondary' }

export function FlagsPage() {
  const qc = useQueryClient()
  const [all, setAll] = useState(false)
  const list = useQuery({ queryKey: ['intel-flags', all], queryFn: () => get<Flag[]>('/api/intelligence/flags', { all: all || undefined }) })
  const [reviewing, setReviewing] = useState<Flag | null>(null)
  const [note, setNote] = useState('')
  const scan = useMutation({ mutationFn: () => post<{ added: number }>('/api/intelligence/flags/scan'), onSuccess: (r) => { qc.invalidateQueries({ queryKey: ['intel-flags'] }); toast.success(`${r.added} new flag(s) for yesterday`) }, onError: (e) => toast.error(e.message) })
  const review = useMutation({
    mutationFn: (status: 'Cleared' | 'Confirmed') => post<Flag>(`/api/intelligence/flags/${reviewing!.id}/review`, { status, note }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['intel-flags'] }); setReviewing(null); setNote('') },
    onError: (e) => toast.error(e.message),
  })
  return (
    <>
      <PageHeader title="Till flags" description="Each morning yesterday's till activity is checked person by person against colleagues: voids, discounts, free items, refunds, short tills and mobile money recorded by hand. A flag asks you to look; most have an ordinary explanation."
        actions={<>
          <Button variant="ghost" className="whitespace-nowrap" onClick={() => setAll((v) => !v)}>{all ? 'Show to review' : 'Show all flags'}</Button>
          <Button variant="outline" loading={scan.isPending} onClick={() => scan.mutate()}><RefreshCw /> Check yesterday again</Button>
        </>} />
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <Table>
          <THead><TR><TH>Day</TH><TH>Who</TH><TH>What</TH><TH>Details</TH><TH /></TR></THead>
          <TBody>
            {list.data!.length === 0 && <EmptyRow colSpan={5}>{all ? 'No flags yet.' : 'Nothing to review.'}</EmptyRow>}
            {list.data!.map((f) => (
              <TR key={f.id}>
                <TD className="whitespace-nowrap">{short(f.date)}</TD>
                <TD className="font-medium">{f.userName}</TD>
                <TD><Badge variant={SEV[f.severity]}>{f.label}</Badge></TD>
                <TD className="text-sm">{f.detail}{f.status !== 'Open' && <div className="text-muted-foreground">{f.status} by {f.reviewedByName}: {f.reviewNote}</div>}</TD>
                <TD className="text-right">{f.status === 'Open' && <Button size="sm" variant="outline" onClick={() => setReviewing(f)}><ShieldCheck /> Review</Button>}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {reviewing && (
        <Dialog open onOpenChange={(o) => !o && setReviewing(null)}>
          <DialogContent title={`${reviewing.label}: ${reviewing.userName}`} description={reviewing.detail}>
            <div className="space-y-3">
              <Field label="What you found"><Textarea autoFocus rows={3} maxLength={512} placeholder="e.g. Voids were a wrong table; checked the kitchen tickets." value={note} onChange={(e) => setNote(e.target.value)} /></Field>
              <DialogFooter>
                <Button variant="ghost" onClick={() => setReviewing(null)}>Later</Button>
                <Button variant="outline" disabled={!note.trim()} loading={review.isPending && review.variables === 'Confirmed'} onClick={() => review.mutate('Confirmed')}>Needs action</Button>
                <Button disabled={!note.trim()} loading={review.isPending && review.variables === 'Cleared'} onClick={() => review.mutate('Cleared')}>All right</Button>
              </DialogFooter>
            </div>
          </DialogContent>
        </Dialog>
      )}
    </>
  )
}

// ===================== invoice scanning =====================

export function ScansPage() {
  const qc = useQueryClient()
  const status = useStatus()
  const list = useQuery({ queryKey: ['intel-scans'], queryFn: () => get<Scan[]>('/api/intelligence/scans') })
  const [open, setOpen] = useState<Scan | null>(null)
  const input = useRef<HTMLInputElement>(null)
  const upload = useMutation({
    mutationFn: async (file: File) => {
      if (file.size > 8 * 1024 * 1024) throw new Error('The file can be at most 8 MB.')
      const data = await new Promise<string>((res, rej) => { const r = new FileReader(); r.onload = () => res(String(r.result).split(',')[1] ?? ''); r.onerror = () => rej(new Error('The file could not be read.')); r.readAsDataURL(file) })
      return post<Scan>('/api/intelligence/scans', { fileName: file.name, contentType: file.type, dataBase64: data })
    },
    onSuccess: (s) => { qc.invalidateQueries({ queryKey: ['intel-scans'] }); if (s.status === 'Read') setOpen(s); else toast.error(s.error ?? 'The invoice could not be read.') },
    onError: (e) => toast.error(e.message),
  })
  return (
    <>
      <PageHeader title="Scan invoices" description={status.data?.aiReady ? 'Photograph or upload a supplier invoice. It is read by the AI service into a draft bill; you check it, choose the accounts, and only then is the bill made.'
        : 'Upload a supplier invoice PDF; its text is read into a draft bill for you to check. Photos and scanned PDFs need the AI service (Settings → AI).'}
        actions={<>
          <input ref={input} type="file" accept="application/pdf,image/jpeg,image/png,image/webp" capture="environment" className="sr-only" onChange={(e) => { const f = e.target.files?.[0]; if (f) upload.mutate(f); e.target.value = '' }} />
          <Button loading={upload.isPending} onClick={() => input.current?.click()}><FileUp /> Upload or photograph</Button>
        </>} />
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <Table>
          <THead><TR><TH>Invoice</TH><TH>Supplier</TH><TH className="text-right">Total</TH><TH>Status</TH><TH /></TR></THead>
          <TBody>
            {list.data!.length === 0 && <EmptyRow colSpan={5}>No invoices scanned yet.</EmptyRow>}
            {list.data!.map((s) => (
              <TR key={s.id}>
                <TD><div className="font-medium">{s.draft?.invoiceNumber ?? s.fileName}</div><div className="text-xs text-muted-foreground">{s.createdByName}, {formatDateTime(s.createdAt)} · read by {s.method === 'AI' ? 'AI' : s.method === 'Text' ? 'PDF text' : '—'}</div></TD>
                <TD>{s.draft?.supplierName ?? '—'}</TD>
                <TD className="text-right tabular-nums">{s.draft?.total != null ? formatMoney(s.draft.total) : '—'}</TD>
                <TD>{s.status === 'Billed' ? <Badge variant="success">Bill {s.billNumber}</Badge> : s.status === 'Failed' ? <Badge variant="destructive" title={s.error ?? ''}>Not read</Badge> : <Badge variant="warning">To check</Badge>}</TD>
                <TD className="text-right">{s.status === 'Read' && <Button size="sm" variant="outline" onClick={() => setOpen(s)}>Check and bill</Button>}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {open && <BillDialog scan={open} onClose={() => setOpen(null)} onDone={() => { qc.invalidateQueries({ queryKey: ['intel-scans'] }); setOpen(null) }} />}
    </>
  )
}

interface Line { description: string; accountId: string; amount: string; taxAmount: string }

function BillDialog({ scan, onClose, onDone }: { scan: Scan; onClose: () => void; onDone: () => void }) {
  const opts = useQuery({ queryKey: ['intel-scan-options'], queryFn: () => get<ScanOptions>('/api/intelligence/scans/options') })
  const d = scan.draft!
  const today = new Date().toISOString().slice(0, 10)
  const [f, setF] = useState({ billId: uuid(), supplierId: scan.supplierId ?? '', newSupplier: scan.supplierId ? '' : d.supplierName ?? '', supplierRef: d.invoiceNumber ?? '',
    billDate: d.invoiceDate ?? today, dueDate: d.dueDate ?? '', notes: '' })
  const shareTax = (amount: number) => d.tax && d.lines.length > 0 && d.lines.every((l) => !l.taxAmount) ? Math.round(d.tax * amount / d.lines.reduce((a, l) => a + l.amount, 0) * 100) / 100 : 0
  const [lines, setLines] = useState<Line[]>(d.lines.length > 0
    ? d.lines.map((l) => ({ description: l.description, accountId: '', amount: String(l.amount), taxAmount: String(l.taxAmount || shareTax(l.amount)) }))
    : [{ description: d.supplierName ? `Invoice from ${d.supplierName}` : 'Invoice', accountId: '', amount: String((d.total ?? 0) - (d.tax ?? 0)), taxAmount: String(d.tax ?? 0) }])
  const total = lines.reduce((a, l) => a + (Number(l.amount) || 0) + (Number(l.taxAmount) || 0), 0)
  const bill = useMutation({
    mutationFn: () => post<Scan>(`/api/intelligence/scans/${scan.id}/bill`, { billId: f.billId, supplierId: f.supplierId || null, newSupplierName: f.supplierId ? null : f.newSupplier,
      supplierRef: f.supplierRef || null, billDate: f.billDate, dueDate: f.dueDate || null, notes: f.notes || null,
      lines: lines.map((l) => ({ description: l.description, accountId: l.accountId, amount: Number(l.amount), taxAmount: Number(l.taxAmount) || 0 })) }),
    onSuccess: (s) => { toast.success(`Bill ${s.billNumber} made`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  const set = (i: number, p: Partial<Line>) => setLines(lines.map((l, j) => (j === i ? { ...l, ...p } : l)))
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Check ${d.invoiceNumber ?? scan.fileName}`} description="Compare with the invoice, correct anything read wrongly, and choose the account for each line." className="max-w-5xl">
        <div className="grid gap-4 lg:grid-cols-[minmax(0,1fr)_320px]">
          <form id="bill" className="space-y-3" onSubmit={(e) => { e.preventDefault(); bill.mutate() }}>
            <div className="grid gap-3 sm:grid-cols-2">
              <Field label="Supplier">
                <Select value={f.supplierId} onChange={(e) => setF({ ...f, supplierId: e.target.value })}>
                  <option value="">New supplier…</option>
                  {opts.data?.suppliers.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
                </Select>
              </Field>
              {!f.supplierId && <Field label="New supplier's name"><Input required maxLength={128} value={f.newSupplier} onChange={(e) => setF({ ...f, newSupplier: e.target.value })} /></Field>}
              <Field label="Their invoice number"><Input maxLength={64} value={f.supplierRef} onChange={(e) => setF({ ...f, supplierRef: e.target.value })} /></Field>
              <Field label="Invoice date"><Input type="date" required value={f.billDate} onChange={(e) => setF({ ...f, billDate: e.target.value })} /></Field>
              <Field label="Due"><Input type="date" value={f.dueDate} onChange={(e) => setF({ ...f, dueDate: e.target.value })} /></Field>
            </div>
            <div className="space-y-2">
              <div className="hidden gap-2 px-2 text-xs text-muted-foreground sm:grid sm:grid-cols-[minmax(0,2fr)_minmax(0,1.5fr)_6.5rem_5.5rem_2.25rem]">
                <span>Description</span><span>Account</span><span className="text-right">Before tax</span><span className="text-right">Tax</span><span />
              </div>
              {lines.map((l, i) => (
                <div key={i} className="grid gap-2 rounded-lg border p-2 sm:grid-cols-[minmax(0,2fr)_minmax(0,1.5fr)_6.5rem_5.5rem_2.25rem]">
                  <Input aria-label="Description" value={l.description} onChange={(e) => set(i, { description: e.target.value })} />
                  <Select aria-label="Account" required value={l.accountId} onChange={(e) => set(i, { accountId: e.target.value })}>
                    <option value="">Account…</option>
                    {opts.data?.accounts.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}
                  </Select>
                  <Input aria-label="Amount before tax" inputMode="decimal" className="text-right tabular-nums" value={l.amount} onChange={(e) => set(i, { amount: e.target.value })} />
                  <Input aria-label="Tax" inputMode="decimal" className="text-right tabular-nums" value={l.taxAmount} onChange={(e) => set(i, { taxAmount: e.target.value })} />
                  <Button type="button" size="sm" variant="ghost" aria-label="Remove line" disabled={lines.length === 1} onClick={() => setLines(lines.filter((_, j) => j !== i))}><X /></Button>
                </div>
              ))}
              <Button type="button" size="sm" variant="ghost" onClick={() => setLines([...lines, { description: '', accountId: '', amount: '', taxAmount: '0' }])}>Add line</Button>
            </div>
            <p className={cn('text-sm', d.total != null && Math.abs(total - d.total) > 0.05 && 'font-medium text-destructive')}>
              Bill total {formatMoney(total)}{d.total != null && ` · invoice says ${formatMoney(d.total)}`}
            </p>
            <Field label="Notes"><Input maxLength={500} value={f.notes} onChange={(e) => setF({ ...f, notes: e.target.value })} /></Field>
          </form>
          <div className="overflow-hidden rounded-lg border bg-white">
            <ScanFile id={scan.id} pdf={scan.contentType === 'application/pdf'} />
          </div>
        </div>
        <DialogFooter>
          <Button variant="ghost" onClick={onClose}>Later</Button>
          <Button type="submit" form="bill" loading={bill.isPending} disabled={lines.some((l) => !l.accountId || !(Number(l.amount) > 0))}>Make the bill</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** The invoice, loaded with the user's token (an <img> or frame cannot send it) and shown from memory. */
function ScanFile({ id, pdf }: { id: string; pdf: boolean }) {
  const q = useQuery({ queryKey: ['intel-scan-file', id], staleTime: Infinity, queryFn: async () => {
    const token = useSession.getState().accessToken
    const res = await fetch(`${apiBase()}/api/intelligence/scans/${id}/file`, { headers: token ? { Authorization: `Bearer ${token}` } : {} })
    if (!res.ok) throw new Error('The picture could not be loaded.')
    return URL.createObjectURL(await res.blob())
  } })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  return pdf ? <iframe title="The invoice" src={q.data} className="h-[60vh] w-full" /> : <img src={q.data} alt="The invoice" className="max-h-[60vh] w-full object-contain" />
}
