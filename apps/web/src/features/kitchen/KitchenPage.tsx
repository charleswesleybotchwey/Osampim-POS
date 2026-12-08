import { useEffect, useMemo, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { toast } from 'sonner'
import { ArrowLeft, Bell, BellOff, Printer, Flame, Undo2, Check, ChefHat, Settings2, Maximize } from 'lucide-react'
import * as signalR from '@microsoft/signalr'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { ErrorBox, Loading } from '@/components/ui/page'
import { OnlineBadge } from '@/components/layout/AppShell'
import { get, post } from '@/lib/api'
import { getHub, startHub } from '@/lib/signalr'
import { isDesktopApp, parseTarget, printBytes } from '@/lib/printer'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { useOutlets } from '@/features/reports/shared'
import { ORDER_LABEL, ageMinutes, sortTickets, upsertTicket, urgency, type KitchenConfig, type Ticket, type TicketStatus } from './types'
import { ticketBytes, ticketHtml } from './print'

// Per-screen preferences (a kitchen tablet and a bar tablet are set up differently).
const pref = {
  get: (k: string, d: string) => { try { return localStorage.getItem(`osampim.kds.${k}`) ?? d } catch { return d } },
  set: (k: string, v: string) => { try { localStorage.setItem(`osampim.kds.${k}`, v) } catch { /* private mode */ } },
}

function beep() {
  try {
    const ctx = new AudioContext()
    for (const [i, f] of [880, 1175].entries()) {
      const o = ctx.createOscillator(); const g = ctx.createGain()
      o.frequency.value = f; o.connect(g); g.connect(ctx.destination)
      g.gain.setValueAtTime(0.25, ctx.currentTime + i * 0.18); g.gain.exponentialRampToValueAtTime(0.001, ctx.currentTime + i * 0.18 + 0.16)
      o.start(ctx.currentTime + i * 0.18); o.stop(ctx.currentTime + i * 0.18 + 0.17)
    }
  } catch { /* no audio device */ }
}

async function printTicket(t: Ticket, printer: string) {
  const target = parseTarget(printer)
  if (target.kind !== 'browser' && isDesktopApp()) return printBytes(target, ticketBytes(t))
  const frame = document.createElement('iframe')
  frame.style.cssText = 'position:fixed;width:0;height:0;border:0'
  document.body.appendChild(frame)
  frame.contentDocument!.write(ticketHtml(t)); frame.contentDocument!.close()
  frame.contentWindow!.focus(); frame.contentWindow!.print()
  setTimeout(() => frame.remove(), 2000)
}

const mmss = (m: number) => `${Math.floor(m)}:${String(Math.floor((m % 1) * 60)).padStart(2, '0')}`

/** Kitchen / bar display: live tickets per station with timers, bump, recall and auto-print. */
export function KitchenPage() {
  const qc = useQueryClient()
  const user = useSession((s) => s.user)
  const has = useSession((s) => s.has)
  const canBump = has('sales.kitchen.bump')
  const outlets = useOutlets()
  const [outletId, setOutletId] = useState<string>(() => user?.outletId ?? pref.get('outlet', ''))
  const [stations, setStations] = useState<string[]>(() => pref.get('stations', '').split(',').filter(Boolean))
  const [sound, setSound] = useState(() => pref.get('sound', 'true') === 'true')
  const [autoPrint, setAutoPrint] = useState(() => pref.get('autoprint', 'false') === 'true')
  const [printer, setPrinter] = useState(() => pref.get('printer', ''))
  const [setup, setSetup] = useState(false)
  const [now, setNow] = useState(Date.now())
  useEffect(() => { const t = setInterval(() => setNow(Date.now()), 5000); return () => clearInterval(t) }, [])
  useEffect(() => { if (!user?.outletId && outletId) pref.set('outlet', outletId) }, [outletId, user?.outletId])
  useEffect(() => { if (!outletId && outlets.data?.length) setOutletId((outlets.data.find((o) => o.type === 'Restaurant') ?? outlets.data[0]).id) }, [outlets.data, outletId])

  const cfg = useQuery({ queryKey: ['kitchen-config'], queryFn: () => get<KitchenConfig>('/api/kitchen/config'), staleTime: 10 * 60_000 })
  const allStations = useQuery({ queryKey: ['kitchen-stations', outletId], enabled: !!outletId, queryFn: () => get<string[]>('/api/kitchen/stations', { outletId }) })
  const key = ['kitchen-board', outletId, stations.join(',')]
  const board = useQuery({
    queryKey: key, enabled: !!outletId, refetchInterval: 30_000,
    queryFn: () => get<Ticket[]>('/api/kitchen/tickets', { outletId, stations: stations.length ? stations.join(',') : undefined }),
  })

  // Live pushes: merge into the board, beep and print when a new ticket arrives.
  const live = useRef({ stations, sound, autoPrint, printer, outletId, key })
  live.current = { stations, sound, autoPrint, printer, outletId, key }
  useEffect(() => {
    if (!outletId) return
    const hub = getHub()
    const subscribe = () => hub.invoke('SubscribeOutlet', outletId).catch(() => undefined)
    const onTicket = (t: Ticket) => {
      const s = live.current
      if (t.outletId !== s.outletId || (s.stations.length && !s.stations.includes(t.station))) return
      let isNew = false
      qc.setQueryData<Ticket[]>(s.key, (old) => { isNew = !old?.some((x) => x.id === t.id); return upsertTicket(old ?? [], t) })
      if (isNew && (t.status === 'New' || t.isVoid)) {
        if (s.sound) beep()
        if (s.autoPrint) printTicket(t, s.printer).catch((e) => toast.error(`Ticket ${t.number} did not print: ${e.message}`))
      }
    }
    hub.on('kitchen.ticket', onTicket)
    hub.onreconnected(() => { subscribe(); qc.invalidateQueries({ queryKey: ['kitchen-board'] }) })
    startHub().then((h) => { if (h.state === signalR.HubConnectionState.Connected) subscribe() })
    return () => { hub.off('kitchen.ticket', onTicket) }
  }, [outletId, qc])

  const move = useMutation({
    mutationFn: ({ t, status }: { t: Ticket; status: TicketStatus }) => post<Ticket>(`/api/kitchen/tickets/${t.id}/status`, { status }),
    onSuccess: (t) => qc.setQueryData<Ticket[]>(key, (old) => upsertTicket(old ?? [], t)),
    onError: (e) => { toast.error(e.message); board.refetch() },
  })
  const toggle = useMutation({
    mutationFn: ({ t, itemId }: { t: Ticket; itemId: string }) => post<Ticket>(`/api/kitchen/tickets/${t.id}/items/${itemId}/toggle`),
    onSuccess: (t) => qc.setQueryData<Ticket[]>(key, (old) => upsertTicket(old ?? [], t)),
    onError: (e) => toast.error(e.message),
  })

  const config = cfg.data ?? { warnMinutes: 10, lateMinutes: 20 }
  const tickets = board.data ?? []
  const active = useMemo(() => tickets.filter((t) => t.status === 'New' || t.status === 'Preparing' || (t.isVoid && t.status === 'Ready')).sort(sortTickets), [tickets])
  const done = useMemo(() => tickets.filter((t) => !t.isVoid && (t.status === 'Ready' || t.status === 'Served')).sort((a, b) => (b.readyAt ?? '').localeCompare(a.readyAt ?? '')), [tickets])
  const outletName = outlets.data?.find((o) => o.id === outletId)?.name
  const toggleStation = (s: string) => { const next = stations.includes(s) ? stations.filter((x) => x !== s) : [...stations, s]; setStations(next); pref.set('stations', next.join(',')) }

  return (
    <div className="pos-mode fixed inset-0 z-40 flex flex-col bg-background safe-top">
      <header className="flex h-14 shrink-0 items-center gap-2 border-b px-2 md:px-4">
        <Button variant="ghost" size="icon" asChild><Link to="/" aria-label="Back"><ArrowLeft /></Link></Button>
        <ChefHat className="hidden h-5 w-5 text-muted-foreground sm:block" />
        <div className="min-w-0 leading-tight">
          <div className="truncate font-semibold">{stations.length ? stations.map((s) => s[0].toUpperCase() + s.slice(1)).join(' + ') : 'All stations'}</div>
          <div className="truncate text-xs text-muted-foreground">{outletName ?? 'Kitchen display'} · {active.length} open · {done.filter((t) => t.status === 'Ready').length} ready</div>
        </div>
        <div className="ml-2 hidden gap-1 overflow-x-auto md:flex">
          {(allStations.data ?? []).map((s) => (
            <button key={s} onClick={() => toggleStation(s)} className={cn('rounded-full border px-3 py-1 text-sm capitalize', stations.includes(s) ? 'border-primary bg-primary text-primary-foreground' : 'bg-background')}>{s}</button>
          ))}
        </div>
        <div className="ml-auto flex items-center gap-1">
          <Button variant="ghost" size="icon" title={sound ? 'Sound on' : 'Sound off'} onClick={() => { setSound(!sound); pref.set('sound', String(!sound)); if (!sound) beep() }}>{sound ? <Bell /> : <BellOff />}</Button>
          <Button variant="ghost" size="icon" title="Full screen" className="hidden sm:inline-flex" onClick={() => document.documentElement.requestFullscreen?.().catch(() => undefined)}><Maximize /></Button>
          <Button variant="ghost" size="icon" title="Screen setup" onClick={() => setSetup(true)}><Settings2 /></Button>
          <OnlineBadge className="hidden sm:inline-flex" />
        </div>
      </header>

      {!outletId ? (
        <div className="m-auto max-w-sm p-6 text-center text-sm text-muted-foreground">This screen is not linked to an outlet. Sign in on a device registered to the restaurant or bar, or open screen setup to choose one.<div className="mt-3"><Button onClick={() => setSetup(true)}>Screen setup</Button></div></div>
      ) : board.isLoading ? <Loading /> : board.error ? <div className="p-4"><ErrorBox error={board.error} /></div> : (
        <div className="flex min-h-0 flex-1 flex-col lg:flex-row">
          <main className="min-h-0 flex-1 overflow-y-auto p-3">
            {active.length === 0 && <div className="flex h-full flex-col items-center justify-center gap-2 text-muted-foreground"><Check className="h-10 w-10" /><div>All caught up</div></div>}
            <div className="grid grid-cols-[repeat(auto-fill,minmax(15rem,1fr))] gap-3">
              {active.map((t) => {
                const u = urgency(t, now, config)
                return (
                  <article key={t.id} className={cn('flex flex-col overflow-hidden rounded-xl border-2 bg-card shadow-sm', t.isVoid ? 'border-destructive' : u === 'late' ? 'border-destructive' : u === 'warn' ? 'border-warning' : t.rush ? 'border-accent' : 'border-border')}>
                    <div className={cn('flex items-start justify-between gap-2 px-3 py-2', t.isVoid ? 'bg-destructive text-destructive-foreground' : u === 'late' ? 'bg-destructive/15' : u === 'warn' ? 'bg-warning/20' : t.status === 'Preparing' ? 'bg-primary/10' : 'bg-secondary')}>
                      <div className="min-w-0">
                        <div className="flex items-center gap-1.5 text-lg font-bold leading-tight">
                          {t.isVoid ? 'VOID' : t.tableName ?? ORDER_LABEL[t.orderType]}
                          {t.rush && !t.isVoid && <span className="inline-flex items-center gap-0.5 rounded bg-accent px-1.5 text-xs text-accent-foreground"><Flame className="h-3 w-3" />RUSH</span>}
                        </div>
                        <div className="truncate text-xs opacity-80">{t.isVoid ? `${t.tableName ?? ORDER_LABEL[t.orderType]} · ` : ''}{t.customerName ? `${t.customerName} · ` : ''}{t.waiterName ?? ORDER_LABEL[t.orderType]}</div>
                      </div>
                      <div className="text-right">
                        <div className={cn('font-mono text-lg font-semibold tabular-nums', u === 'late' && !t.isVoid && 'text-destructive')}>{t.isVoid ? new Date(t.createdAt).toLocaleTimeString('en-GH', { hour: '2-digit', minute: '2-digit' }) : mmss(ageMinutes(t, now))}</div>
                        <div className="whitespace-nowrap text-[10px] uppercase tracking-wide opacity-70">{t.station} · {t.number}</div>
                      </div>
                    </div>
                    <ul className="flex-1 divide-y">
                      {t.items.map((i) => (
                        <li key={i.id}>
                          <button disabled={!canBump || t.isVoid} onClick={() => toggle.mutate({ t, itemId: i.id })} className={cn('w-full px-3 py-2 text-left disabled:cursor-default', i.done && !t.isVoid && 'text-muted-foreground line-through')}>
                            <div className={cn('font-semibold', t.isVoid && 'line-through')}><span className="mr-1.5 tabular-nums">{Math.abs(i.qty)}×</span>{i.name}</div>
                            {i.modifiers && <div className="pl-6 text-sm">+ {i.modifiers}</div>}
                            {i.notes && <div className="pl-6 text-sm font-medium text-destructive">! {i.notes}</div>}
                          </button>
                        </li>
                      ))}
                    </ul>
                    <div className="flex gap-2 border-t p-2">
                      {t.isVoid ? (
                        <Button className="flex-1" variant="destructive" disabled={!canBump} onClick={() => move.mutate({ t, status: 'Served' })}>Got it</Button>
                      ) : t.status === 'New' ? (
                        <>
                          <Button className="flex-1" variant="secondary" disabled={!canBump} onClick={() => move.mutate({ t, status: 'Preparing' })}>Start</Button>
                          <Button className="flex-1" disabled={!canBump} onClick={() => move.mutate({ t, status: 'Ready' })}>Ready</Button>
                        </>
                      ) : (
                        <Button className="flex-1" disabled={!canBump} onClick={() => move.mutate({ t, status: 'Ready' })}><Check /> Ready</Button>
                      )}
                      <Button variant="ghost" size="icon" title="Print" onClick={() => printTicket(t, printer).catch((e) => toast.error(e.message))}><Printer /></Button>
                    </div>
                  </article>
                )
              })}
            </div>
          </main>
          <aside className="max-h-48 shrink-0 overflow-y-auto border-t bg-secondary/30 p-3 lg:max-h-none lg:w-72 lg:border-l lg:border-t-0">
            <div className="mb-2 text-xs font-semibold uppercase tracking-wide text-muted-foreground">Ready & recently served</div>
            {done.length === 0 && <div className="text-sm text-muted-foreground">Nothing yet.</div>}
            <div className="space-y-2">
              {done.map((t) => (
                <div key={t.id} className={cn('rounded-lg border bg-card p-2 text-sm', t.status === 'Served' && 'opacity-60')}>
                  <div className="flex items-center justify-between gap-2">
                    <div className="min-w-0 font-semibold">{t.tableName ?? ORDER_LABEL[t.orderType]} <span className="font-normal text-muted-foreground">· {t.station}</span></div>
                    <span className={cn('rounded px-1.5 text-xs', t.status === 'Ready' ? 'bg-success/15 text-success' : 'bg-secondary')}>{t.status}</span>
                  </div>
                  <div className="truncate text-xs text-muted-foreground">{t.items.map((i) => `${i.qty}× ${i.name}`).join(', ')}</div>
                  {canBump && (
                    <div className="mt-1.5 flex gap-1.5">
                      {t.status === 'Ready'
                        ? <><Button size="sm" className="flex-1" onClick={() => move.mutate({ t, status: 'Served' })}>Served</Button><Button size="sm" variant="outline" onClick={() => move.mutate({ t, status: 'Preparing' })}><Undo2 /> Recall</Button></>
                        : <Button size="sm" variant="outline" className="flex-1" onClick={() => move.mutate({ t, status: 'Ready' })}><Undo2 /> Not served yet</Button>}
                    </div>
                  )}
                </div>
              ))}
            </div>
          </aside>
        </div>
      )}

      <Dialog open={setup} onOpenChange={setSetup}>
        <DialogContent title="Screen setup">
          <div className="space-y-3">
            {!user?.outletId && (
              outlets.data
                ? <Field label="Outlet"><Select value={outletId} onChange={(e) => setOutletId(e.target.value)}><option value="">Choose…</option>{outlets.data.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}</Select></Field>
                : <p className="text-sm text-muted-foreground">Sign in on a till or device registered to an outlet to link this screen.</p>
            )}
            <Field label="Stations shown" hint="None selected shows every station">
              <div className="flex flex-wrap gap-1.5">
                {(allStations.data ?? []).map((s) => <button type="button" key={s} onClick={() => toggleStation(s)} className={cn('rounded-full border px-3 py-1 text-sm capitalize', stations.includes(s) ? 'border-primary bg-primary text-primary-foreground' : 'bg-background')}>{s}</button>)}
              </div>
            </Field>
            <SwitchField label="Sound on new tickets" checked={sound} onCheckedChange={(v) => { setSound(v); pref.set('sound', String(v)) }} />
            <SwitchField label="Print new tickets automatically" hint="Silent printing needs the desktop app and a printer below; the browser shows its print dialog" checked={autoPrint} onCheckedChange={(v) => { setAutoPrint(v); pref.set('autoprint', String(v)) }} />
            <Field label="Station printer" hint="TCP:192.168.1.60, a Windows printer name, or empty for the browser"><Input value={printer} onChange={(e) => { setPrinter(e.target.value); pref.set('printer', e.target.value) }} placeholder="TCP:192.168.1.60" /></Field>
            <p className="text-xs text-muted-foreground">Amber after {config.warnMinutes} min, red after {config.lateMinutes} min (Settings → System → Business rules).</p>
          </div>
          <DialogFooter><Button onClick={() => setSetup(false)}>Done</Button></DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  )
}
