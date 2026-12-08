import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, RefreshCw, Fuel as FuelIcon, Gauge } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { PriorityBadge, fmtDate, money, todayIso, useAssets, useMoneyAccounts, useSettings, useTechnicians } from './shared'
import { TicketDialog, TicketTable } from './TicketsPage'
import type { Dashboard, Fuel, Schedule, TicketPriority, UtilityKind, UtilityMeter, UtilityReading } from './types'

export function OverviewPage() {
  const q = useQuery({ queryKey: ['mnt-dashboard'], queryFn: () => get<Dashboard>('/api/maintenance/dashboard'), refetchInterval: 60_000 })
  const [open, setOpen] = useState<string | null>(null)
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const d = q.data!
  const tiles: [string, number | string, boolean?][] = [['Open tickets', d.open], ['Overdue', d.overdue, d.overdue > 0], ['Urgent', d.urgent, d.urgent > 0], ['Unassigned', d.unassigned, d.unassigned > 0],
    ['Rooms out of order', d.roomsBlocked], ['Preventive due', d.schedulesDue], ['Warranties ending (30 d)', d.warrantiesEnding], ['Spent this month', money(d.costThisMonth)]]
  return (
    <>
      <PageHeader title="Maintenance" description="What needs attention now: overdue and urgent jobs, rooms out of order, preventive work coming due." />
      <div className="mb-5 grid grid-cols-2 gap-3 md:grid-cols-4">
        {tiles.map(([label, value, alert]) => <Card key={label} className="p-4"><div className="text-xs text-muted-foreground">{label}</div><div className={cn('text-2xl font-semibold tabular-nums', alert && 'text-destructive')}>{value}</div></Card>)}
      </div>
      <div className="grid gap-5 xl:grid-cols-3">
        <div className="min-w-0 xl:col-span-2"><h2 className="mb-2 font-semibold">Needs attention</h2><TicketTable rows={d.attention} onOpen={setOpen} /></div>
        <Card className="min-w-0 p-4">
          <h2 className="mb-2 font-semibold">By category</h2>
          <Table>
            <THead><TR><TH>Category</TH><TH className="text-right">Open</TH><TH className="text-right">Fixed 30 d</TH><TH className="text-right">Avg h</TH></TR></THead>
            <TBody>
              {d.byCategory.length === 0 && <EmptyRow colSpan={4}>Nothing yet.</EmptyRow>}
              {d.byCategory.map((c) => <TR key={c.category}><TD className="text-sm">{c.category}</TD><TD className="text-right">{c.open}</TD><TD className="text-right">{c.closed30}</TD><TD className="text-right tabular-nums">{c.averageHoursToResolve ?? '—'}</TD></TR>)}
            </TBody>
          </Table>
        </Card>
      </div>
      {open && <TicketDialog id={open} onClose={() => setOpen(null)} />}
    </>
  )
}

export function PreventivePage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const q = useQuery({ queryKey: ['schedules'], queryFn: () => get<Schedule[]>('/api/maintenance/schedules') })
  const [edit, setEdit] = useState<Schedule | 'new' | null>(null)
  const [ticket, setTicket] = useState<string | null>(null)
  const generate = useMutation({
    mutationFn: () => post<{ created: number; numbers: string[] }>('/api/maintenance/schedules/generate'),
    onSuccess: (r) => { toast.success(r.created ? `Raised ${r.numbers.join(', ')}` : 'Nothing is due'); qc.invalidateQueries({ queryKey: ['schedules'] }); qc.invalidateQueries({ queryKey: ['tickets'] }) },
    onError: (e) => toast.error(e.message),
  })
  return (
    <>
      <PageHeader title="Preventive maintenance" description="Services that repeat every so many days or running hours/kilometres. When one falls due a ticket is raised for the technician."
        actions={has('maintenance.manage') && <><Button variant="outline" onClick={() => generate.mutate()} loading={generate.isPending}><RefreshCw /> Raise due tickets</Button><Button onClick={() => setEdit('new')}><Plus /> Schedule</Button></>} />
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Task</TH><TH>Repeats</TH><TH>Next due</TH><TH>Last done</TH><TH>Technician</TH><TH>Ticket</TH></TR></THead>
            <TBody>
              {(q.data ?? []).length === 0 && <EmptyRow colSpan={6}>No schedules.</EmptyRow>}
              {(q.data ?? []).map((s) => (
                <TR key={s.id} className={cn('cursor-pointer', !s.isActive && 'opacity-50')} onClick={() => setEdit(s)}>
                  <TD><div className="font-medium">{s.title}</div><div className="text-xs text-muted-foreground">{s.assetName ?? 'General'} · {s.category} <PriorityBadge p={s.priority} /></div></TD>
                  <TD className="text-sm">{[s.everyDays > 0 && `every ${s.everyDays} days`, s.everyMeter > 0 && `every ${s.everyMeter.toLocaleString()} units (last at ${s.lastMeter.toLocaleString()})`].filter(Boolean).join(' or ')}</TD>
                  <TD className={cn('text-sm', s.due && 'font-medium text-destructive')}>{fmtDate(s.nextDue)}{s.due && ' · due'}</TD>
                  <TD className="text-sm">{fmtDate(s.lastDone)}</TD>
                  <TD className="text-sm">{s.assignedToName ?? '—'}</TD>
                  <TD className="text-sm">{s.openTicketId ? <button className="font-mono text-primary underline" onClick={(e) => { e.stopPropagation(); setTicket(s.openTicketId) }}>{s.openTicketNumber}</button> : '—'}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      {edit && has('maintenance.manage') && <ScheduleDialog s={edit === 'new' ? null : edit} onClose={() => setEdit(null)} />}
      {ticket && <TicketDialog id={ticket} onClose={() => setTicket(null)} />}
    </>
  )
}

function ScheduleDialog({ s, onClose }: { s: Schedule | null; onClose: () => void }) {
  const qc = useQueryClient()
  const settings = useSettings(); const assets = useAssets(); const techs = useTechnicians()
  const [f, setF] = useState({ assetId: s?.assetId ?? '', title: s?.title ?? '', instructions: s?.instructions ?? '', category: s?.category ?? '', priority: (s?.priority ?? 'Normal') as TicketPriority,
    everyDays: String(s?.everyDays ?? 90), everyMeter: String(s?.everyMeter ?? 0), nextDue: s?.nextDue ?? todayIso(), assignedTo: s?.assignedTo ?? '', isActive: s?.isActive ?? true })
  const set = (p: Partial<typeof f>) => setF({ ...f, ...p })
  const asset = assets.data?.find((a) => a.id === f.assetId)
  const save = useMutation({
    mutationFn: () => {
      const body = { assetId: f.assetId || null, title: f.title, instructions: f.instructions || null, category: f.category || settings.data?.categories[0], priority: f.priority, everyDays: Number(f.everyDays) || 0,
        everyMeter: Number(f.everyMeter) || 0, nextDue: f.nextDue, assignedTo: f.assignedTo || null, isActive: f.isActive }
      return s ? put(`/api/maintenance/schedules/${s.id}`, body) : post('/api/maintenance/schedules', body)
    },
    onSuccess: () => { toast.success('Schedule saved'); qc.invalidateQueries({ queryKey: ['schedules'] }); onClose() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={s ? s.title : 'New preventive schedule'} className="max-w-xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="Task"><Input value={f.title} onChange={(e) => set({ title: e.target.value })} required placeholder="Generator 250-hour service, AC filter clean…" /></Field>
          <Field label="Instructions"><Textarea rows={2} value={f.instructions} onChange={(e) => set({ instructions: e.target.value })} /></Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Asset"><Select value={f.assetId} onChange={(e) => set({ assetId: e.target.value })}><option value="">General (no asset)</option>{(assets.data ?? []).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</Select></Field>
            <Field label="Category"><Select value={f.category} onChange={(e) => set({ category: e.target.value })} required><option value="">…</option>{(settings.data?.categories ?? []).map((c) => <option key={c}>{c}</option>)}</Select></Field>
            <Field label="Every (days)"><Input type="number" min={0} value={f.everyDays} onChange={(e) => set({ everyDays: e.target.value })} /></Field>
            <Field label={`Every (${asset?.meterUnit ?? 'meter units'})`}><Input type="number" min={0} value={f.everyMeter} onChange={(e) => set({ everyMeter: e.target.value })} disabled={!asset?.meterUnit} /></Field>
            <Field label="Next due"><Input type="date" value={f.nextDue} onChange={(e) => set({ nextDue: e.target.value })} required /></Field>
            <Field label="Priority"><Select value={f.priority} onChange={(e) => set({ priority: e.target.value as TicketPriority })}>{['Urgent', 'High', 'Normal', 'Low'].map((p) => <option key={p}>{p}</option>)}</Select></Field>
            <Field label="Technician"><Select value={f.assignedTo} onChange={(e) => set({ assignedTo: e.target.value })}><option value="">Unassigned</option>{(techs.data ?? []).map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</Select></Field>
            <label className="flex items-center gap-2 self-end pb-2 text-sm"><input type="checkbox" checked={f.isActive} onChange={(e) => set({ isActive: e.target.checked })} /> Active</label>
          </div>
          <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

const KINDS: UtilityKind[] = ['Electricity', 'Water', 'Gas', 'GeneratorHours', 'Other']

export function MetersPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const meters = useQuery({ queryKey: ['mnt-meters'], queryFn: () => get<UtilityMeter[]>('/api/maintenance/meters') })
  const readings = useQuery({ queryKey: ['mnt-readings'], queryFn: () => get<UtilityReading[]>('/api/maintenance/readings') })
  const fuel = useQuery({ queryKey: ['mnt-fuel'], queryFn: () => get<Fuel[]>('/api/maintenance/fuel') })
  const assets = useAssets()
  const accounts = useMoneyAccounts('/api/maintenance/accounts', has('maintenance.manage'))
  const [date, setDate] = useState(todayIso())
  const [entry, setEntry] = useState<Record<string, string>>({})
  const refresh = () => ['mnt-meters', 'mnt-readings', 'mnt-fuel', 'assets', 'schedules'].forEach((k) => qc.invalidateQueries({ queryKey: [k] }))
  const read = useMutation({
    mutationFn: (m: UtilityMeter) => post<UtilityReading>('/api/maintenance/readings', { id: crypto.randomUUID(), meterId: m.id, date, reading: Number(entry[m.id]), rollover: null, note: null }),
    onSuccess: (r) => { toast.success(`${r.meter}: ${r.units} ${r.unit}${r.cost ? `, ${money(r.cost)}` : ''}`); setEntry((e) => ({ ...e, [r.meterId]: '' })); refresh() },
    onError: (e) => toast.error(e.message),
  })
  const [nm, setNm] = useState({ name: '', kind: 'Electricity' as UtilityKind, rate: '', initial: '0' })
  const addMeter = useMutation({
    mutationFn: () => post('/api/maintenance/meters', { name: nm.name, kind: nm.kind, unit: null, rate: Number(nm.rate) || 0, initialReading: Number(nm.initial) || 0, isActive: true }),
    onSuccess: () => { toast.success('Meter added'); setNm({ ...nm, name: '' }); refresh() }, onError: (e) => toast.error(e.message),
  })
  const [fl, setFl] = useState({ assetId: '', litres: '', price: '', meter: '', supplier: '', account: '' })
  const addFuel = useMutation({
    mutationFn: () => post<Fuel>('/api/maintenance/fuel', { id: crypto.randomUUID(), assetId: fl.assetId, date, litres: Number(fl.litres), unitPrice: Number(fl.price) || 0, meter: Number(fl.meter) || 0,
      supplier: fl.supplier || null, paidFromAccountId: fl.account || null, note: null }),
    onSuccess: (f) => { toast.success(`${f.litres} L for ${f.assetName}${f.consumption ? ` · ${f.consumption} L/${f.meterUnit}` : ''}`); setFl({ ...fl, litres: '', meter: '' }); refresh() },
    onError: (e) => toast.error(e.message),
  })
  const fuelled = (assets.data ?? []).filter((a) => a.meterUnit || ['Generator', 'Vehicles'].includes(a.category))
  return (
    <>
      <PageHeader title="Meters and fuel" description="Property meter readings (electricity, water, gas, generator hours) and fuel for generators and vehicles, with consumption between fills." />
      <div className="mb-3 flex items-center gap-2 text-sm">Readings dated <Input className="h-9 w-44" type="date" max={todayIso()} value={date} onChange={(e) => setDate(e.target.value)} /></div>
      <div className="grid gap-5 xl:grid-cols-2">
        <Card className="min-w-0 space-y-3 p-4">
          <h2 className="flex items-center gap-2 font-semibold"><Gauge className="h-4 w-4" /> Property meters</h2>
          {meters.isLoading ? <Loading /> : meters.error ? <ErrorBox error={meters.error} /> : (
            <Table>
              <THead><TR><TH>Meter</TH><TH className="text-right">Last</TH><TH className="text-right">This month</TH><TH className="text-right">Last month</TH>{has('maintenance.meters') && <TH>Reading</TH>}</TR></THead>
              <TBody>
                {(meters.data ?? []).length === 0 && <EmptyRow colSpan={5}>No meters yet.</EmptyRow>}
                {(meters.data ?? []).map((m) => (
                  <TR key={m.id} className={cn(!m.isActive && 'opacity-50')}>
                    <TD><div className="font-medium">{m.name}</div><div className="text-xs text-muted-foreground">{m.kind}{m.rate ? ` · ${money(m.rate)}/${m.unit}` : ''}</div></TD>
                    <TD className="text-right tabular-nums">{(m.lastReading ?? m.initialReading).toLocaleString()}<div className="text-xs text-muted-foreground">{m.lastDate ? fmtDate(m.lastDate) : 'start'}</div></TD>
                    <TD className="text-right tabular-nums">{m.unitsThisMonth.toLocaleString()} {m.unit}{m.costThisMonth > 0 && <div className="text-xs text-muted-foreground">{money(m.costThisMonth)}</div>}</TD>
                    <TD className="text-right tabular-nums">{m.unitsLastMonth.toLocaleString()}</TD>
                    {has('maintenance.meters') && <TD><form className="flex gap-1" onSubmit={(e) => { e.preventDefault(); read.mutate(m) }}>
                      <Input className="h-8 w-28" type="number" step="0.01" min={0} value={entry[m.id] ?? ''} onChange={(e) => setEntry({ ...entry, [m.id]: e.target.value })} required disabled={!m.isActive} />
                      <Button size="sm" className="h-8" type="submit" disabled={!m.isActive}>Save</Button></form></TD>}
                  </TR>
                ))}
              </TBody>
            </Table>
          )}
          {has('maintenance.manage') && (
            <form className="grid gap-2 sm:grid-cols-5" onSubmit={(e) => { e.preventDefault(); addMeter.mutate() }}>
              <Input className="h-9 sm:col-span-2" placeholder="Meter name" value={nm.name} onChange={(e) => setNm({ ...nm, name: e.target.value })} required />
              <Select className="h-9" value={nm.kind} onChange={(e) => setNm({ ...nm, kind: e.target.value as UtilityKind })}>{KINDS.map((k) => <option key={k}>{k}</option>)}</Select>
              <Input className="h-9" type="number" step="0.0001" min={0} placeholder="Rate/unit" value={nm.rate} onChange={(e) => setNm({ ...nm, rate: e.target.value })} />
              <Button className="h-9" size="sm" type="submit" loading={addMeter.isPending}><Plus /> Meter</Button>
            </form>
          )}
          <Table>
            <THead><TR><TH>Date</TH><TH>Meter</TH><TH className="text-right">Units</TH><TH className="text-right">Per day</TH><TH className="text-right">Cost</TH></TR></THead>
            <TBody>
              {(readings.data ?? []).slice(0, 30).map((r) => <TR key={r.id}><TD className="text-sm">{fmtDate(r.date)}</TD><TD className="text-sm">{r.meter}<div className="text-xs text-muted-foreground">{r.previous.toLocaleString()} → {r.reading.toLocaleString()}</div></TD>
                <TD className="text-right tabular-nums">{r.units.toLocaleString()} {r.unit}</TD><TD className="text-right tabular-nums">{r.perDay ?? '—'}</TD><TD className="text-right tabular-nums">{r.cost ? money(r.cost) : '—'}</TD></TR>)}
            </TBody>
          </Table>
        </Card>
        <Card className="min-w-0 space-y-3 p-4">
          <h2 className="flex items-center gap-2 font-semibold"><FuelIcon className="h-4 w-4" /> Fuel</h2>
          {has('maintenance.meters') && (
            <form className="grid gap-2 sm:grid-cols-3" onSubmit={(e) => { e.preventDefault(); addFuel.mutate() }}>
              <Select className="h-9 sm:col-span-3" value={fl.assetId} onChange={(e) => setFl({ ...fl, assetId: e.target.value })} required>
                <option value="">Generator or vehicle…</option>{fuelled.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}{a.meterUnit ? ` (${a.currentMeter.toLocaleString()} ${a.meterUnit})` : ''}</option>)}
              </Select>
              <Input className="h-9" type="number" step="0.01" min={0.01} placeholder="Litres" value={fl.litres} onChange={(e) => setFl({ ...fl, litres: e.target.value })} required />
              <Input className="h-9" type="number" step="0.01" min={0} placeholder="Price per litre" value={fl.price} onChange={(e) => setFl({ ...fl, price: e.target.value })} required />
              <Input className="h-9" type="number" step="0.1" min={0} placeholder="Hours / km now" value={fl.meter} onChange={(e) => setFl({ ...fl, meter: e.target.value })} />
              <Input className="h-9" placeholder="Supplier" value={fl.supplier} onChange={(e) => setFl({ ...fl, supplier: e.target.value })} />
              <Select className="h-9" value={fl.account} onChange={(e) => setFl({ ...fl, account: e.target.value })}><option value="">Not paid from cash/bank</option>{(accounts.data ?? []).map((a) => <option key={a.id} value={a.id}>Paid from {a.code} {a.name}</option>)}</Select>
              <Button className="h-9" size="sm" type="submit" loading={addFuel.isPending}><Plus /> Fuel</Button>
            </form>
          )}
          <Table>
            <THead><TR><TH>Date</TH><TH>Asset</TH><TH className="text-right">Litres</TH><TH className="text-right">Meter</TH><TH className="text-right">L per unit</TH><TH className="text-right">Amount</TH></TR></THead>
            <TBody>
              {(fuel.data ?? []).length === 0 && <EmptyRow colSpan={6}>No fuel recorded.</EmptyRow>}
              {(fuel.data ?? []).slice(0, 40).map((f) => <TR key={f.id}><TD className="text-sm">{fmtDate(f.date)}</TD><TD className="text-sm">{f.assetName}<div className="text-xs text-muted-foreground">{f.supplier ?? ''}{f.posted && ' · posted'}</div></TD>
                <TD className="text-right tabular-nums">{f.litres}</TD><TD className="text-right tabular-nums">{f.meter ? `${f.meter.toLocaleString()} ${f.meterUnit ?? ''}` : '—'}</TD>
                <TD className="text-right tabular-nums">{f.consumption ?? '—'}</TD><TD className="text-right tabular-nums">{money(f.amount)}</TD></TR>)}
            </TBody>
          </Table>
        </Card>
      </div>
    </>
  )
}
