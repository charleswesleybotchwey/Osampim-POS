import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Printer, Trash2, CalendarCheck, FileText, Ban, Receipt, BadgeCheck } from 'lucide-react'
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
import { StatusBadge, fmtDate, fmtShort, fmtSpan, fromLocalInput, money, printEvent, toLocalInput, usePackages, useSettings, useVenues } from './shared'
import { CATEGORIES, KINDS, type Availability, type Dashboard, type EventDetail, type EventKind, type EventSummary, type LineCategory, type MoneyAccount } from './types'
import { GuestLine, GuestPicker } from '@/features/crm/shared'
import { GuestInsight } from '@/features/crm/GuestInsight'
import type { GuestCard } from '@/features/crm/types'
import { GatewayPrompt, useGateway } from '@/features/payments/gateway'

export function EventsOverviewPage() {
  const q = useQuery({ queryKey: ['ev-dashboard'], queryFn: () => get<Dashboard>('/api/events/dashboard') })
  const [open, setOpen] = useState<string | null>(null)
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const d = q.data!
  const tiles: [string, string | number, boolean?][] = [['Enquiries', d.enquiries], ['Quoted', d.quoted], ['Confirmed ahead', d.confirmed], ['Events this month', d.thisMonth],
    ['Pipeline (quoted + confirmed)', money(d.pipelineValue)], ['Deposits held', money(d.depositsHeld)], ['Invoices unpaid', money(d.receivable), d.receivable > 0], ['Instalments overdue', money(d.overdueInstalments), d.overdueInstalments > 0]]
  return (
    <>
      <PageHeader title="Events and banquets" description="Weddings, conferences and parties from enquiry to final invoice: venues, quotations, deposits and what each event earned." />
      <div className="mb-5 grid grid-cols-2 gap-3 md:grid-cols-4">
        {tiles.map(([l, v, alert]) => <Card key={l} className="p-4"><div className="text-xs text-muted-foreground">{l}</div><div className={cn('text-xl font-semibold tabular-nums', alert && 'text-destructive')}>{v}</div></Card>)}
      </div>
      <div className="grid gap-5 xl:grid-cols-2">
        <div className="min-w-0"><h2 className="mb-2 font-semibold">Coming up</h2><EventTable rows={d.upcoming} onOpen={setOpen} /></div>
        <div className="min-w-0"><h2 className="mb-2 font-semibold">Needs action</h2><EventTable rows={d.needAction} onOpen={setOpen} /></div>
      </div>
      {open && <EventDialog id={open} onClose={() => setOpen(null)} />}
    </>
  )
}

export function EventTable({ rows, onOpen }: { rows: EventSummary[]; onOpen: (id: string) => void }) {
  return (
    <div className="overflow-x-auto">
      <Table>
        <THead><TR><TH>Event</TH><TH>When</TH><TH>Status</TH><TH className="text-right">Total</TH><TH className="text-right">Balance</TH></TR></THead>
        <TBody>
          {rows.length === 0 && <EmptyRow colSpan={5}>None.</EmptyRow>}
          {rows.map((e) => (
            <TR key={e.id} className="cursor-pointer" onClick={() => onOpen(e.id)}>
              <TD><div className="font-medium">{e.title}</div><div className="text-xs text-muted-foreground"><span className="font-mono">{e.number}</span> · {e.clientCompany ?? e.clientName} · {e.guests} guests{e.venues.length > 0 && ` · ${e.venues.join(', ')}`}</div></TD>
              <TD className="whitespace-nowrap text-sm">{fmtSpan(e.startAt, e.endAt)}</TD>
              <TD><StatusBadge s={e.status} />{e.status === 'Quoted' && !e.depositMet && <div className="text-xs text-muted-foreground">deposit {money(e.depositRequired)}</div>}</TD>
              <TD className="text-right tabular-nums">{money(e.total)}</TD>
              <TD className={cn('text-right tabular-nums', e.overdue > 0 && 'text-destructive')}>{e.status === 'Cancelled' ? '—' : money(e.balance)}{e.overdue > 0 && <div className="text-xs">{money(e.overdue)} overdue</div>}</TD>
            </TR>
          ))}
        </TBody>
      </Table>
    </div>
  )
}

export function BookingsPage() {
  const has = useSession((s) => s.has)
  const [status, setStatus] = useState(''); const [search, setSearch] = useState('')
  const q = useQuery({ queryKey: ['events', status, search], queryFn: () => get<EventSummary[]>('/api/events', { status: status || undefined, search: search || undefined }) })
  const [edit, setEdit] = useState<string | 'new' | null>(null)
  const [open, setOpen] = useState<string | null>(null)
  return (
    <>
      <PageHeader title="Event bookings" description="Enquiries become quotations (venues held), confirmed bookings once the deposit is in, and a consolidated invoice after the event."
        actions={has('events.quote') && <Button onClick={() => setEdit('new')}><Plus /> New enquiry</Button>} />
      <div className="mb-3 flex flex-wrap gap-2">
        <Input className="h-9 w-64" placeholder="Search title, client, number" value={search} onChange={(e) => setSearch(e.target.value)} />
        <Select className="h-9 w-40" value={status} onChange={(e) => setStatus(e.target.value)}><option value="">Any status</option>{['Enquiry', 'Quoted', 'Confirmed', 'Invoiced', 'Cancelled'].map((s) => <option key={s}>{s}</option>)}</Select>
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : <EventTable rows={q.data ?? []} onOpen={setOpen} />}
      {edit && <EventEditor id={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onSaved={(id) => { setEdit(null); setOpen(id) }} />}
      {open && <EventDialog id={open} onClose={() => setOpen(null)} onEdit={(id) => { setOpen(null); setEdit(id) }} />}
    </>
  )
}

type LineRow = { category: LineCategory; description: string; qty: string; unitPrice: string; perGuest: boolean }
type VenueRow = { venueId: string; startAt: string; endAt: string; layout: string }
type StaffRow = { name: string; role: string; hours: string; cost: string }

export function EventEditor({ id, onClose, onSaved, defaults }: { id: string | null; onClose: () => void; onSaved: (id: string) => void; defaults?: { venueId: string; start: string } }) {
  const qc = useQueryClient()
  const existing = useQuery({ queryKey: ['event', id], enabled: !!id, queryFn: () => get<EventDetail>(`/api/events/${id}`) })
  const venues = useVenues(); const packages = usePackages(); const settings = useSettings()
  const [eventId] = useState(() => id ?? crypto.randomUUID())
  const has = useSession((s) => s.has)
  const start0 = defaults?.start ?? (() => { const d = new Date(); d.setDate(d.getDate() + 30); d.setHours(10, 0, 0, 0); return toLocalInput(d.toISOString()) })()
  const end0 = toLocalInput(new Date(new Date(fromLocalInput(start0)).getTime() + 8 * 3600_000).toISOString())
  const [f, setF] = useState({ title: '', kind: 'Wedding' as EventKind, clientName: '', clientPhone: '', clientEmail: '', clientCompany: '', clientTin: '', guests: '100', startAt: start0, endAt: end0,
    notes: '', packageId: '', discount: '0' })
  const [venueRows, setVenueRows] = useState<VenueRow[]>(defaults ? [{ venueId: defaults.venueId, startAt: start0, endAt: end0, layout: '' }] : [])
  const [lines, setLines] = useState<LineRow[]>([])
  const [staff, setStaff] = useState<StaffRow[]>([])
  const [guest, setGuest] = useState<GuestCard | null>(null); const [guestId, setGuestId] = useState<string | null>(null); const [pickGuest, setPickGuest] = useState(false)
  const [loaded, setLoaded] = useState(!id)
  useEffect(() => {
    const e = existing.data; if (!e || loaded) return
    const s = e.summary
    setF({ title: s.title, kind: s.kind, clientName: s.clientName, clientPhone: e.clientPhone ?? '', clientEmail: e.clientEmail ?? '', clientCompany: s.clientCompany ?? '', clientTin: e.clientTin ?? '',
      guests: String(s.guests), startAt: toLocalInput(s.startAt), endAt: toLocalInput(s.endAt), notes: e.notes ?? '', packageId: e.packageId ?? '', discount: String(e.discount) })
    setVenueRows(e.venueBookings.map((v) => ({ venueId: v.venueId, startAt: toLocalInput(v.startAt), endAt: toLocalInput(v.endAt), layout: v.layout ?? '' })))
    setLines(e.lines.map((l) => ({ category: l.category, description: l.description, qty: String(l.qty), unitPrice: String(l.unitPrice), perGuest: l.perGuest })))
    setStaff(e.staff.map((s) => ({ name: s.name, role: s.role, hours: String(s.hours), cost: String(s.cost) })))
    setGuestId(e.guestId ?? null)
    setLoaded(true)
  }, [existing.data, loaded])
  const set = (p: Partial<typeof f>) => setF({ ...f, ...p })
  const guests = Number(f.guests) || 0
  const avail = useQuery({
    queryKey: ['ev-avail', f.startAt, f.endAt, eventId], enabled: !!f.startAt && !!f.endAt && f.endAt > f.startAt,
    queryFn: () => get<Availability[]>('/api/events/availability', { start: fromLocalInput(f.startAt), end: fromLocalInput(f.endAt), eventId }),
  })
  const applyPackage = (pid: string) => {
    set({ packageId: pid })
    const p = packages.data?.find((x) => x.id === pid)
    if (p) { setLines(p.items.map((i) => ({ category: i.category, description: i.description, qty: String(i.qty), unitPrice: String(i.unitPrice), perGuest: i.perGuest }))); set({ packageId: pid, kind: p.kind }) }
  }
  const addVenue = (a: Availability) => {
    setVenueRows([...venueRows, { venueId: a.venueId, startAt: f.startAt, endAt: f.endAt, layout: '' }])
    if (a.suggestedCharge > 0 && !lines.some((l) => l.category === 'Venue' && l.description.includes(a.venue)))
      setLines([...lines, { category: 'Venue', description: `${a.venue} hire`, qty: '1', unitPrice: String(a.suggestedCharge), perGuest: false }])
  }
  const amount = (l: LineRow) => Math.round((l.perGuest ? guests * (Number(l.qty) || 1) : Number(l.qty) || 0) * (Number(l.unitPrice) || 0) * 100) / 100
  const subtotal = lines.reduce((s, l) => s + amount(l), 0)
  const taxRate = (settings.data?.taxes ?? []).reduce((s, t) => s + t.rate, 0)
  const save = useMutation({
    mutationFn: () => put<EventDetail>(`/api/events/${eventId}`, {
      id: eventId, title: f.title, kind: f.kind, clientName: f.clientName, clientPhone: f.clientPhone || null, clientEmail: f.clientEmail || null, clientCompany: f.clientCompany || null, clientTin: f.clientTin || null,
      guests, startAt: fromLocalInput(f.startAt), endAt: fromLocalInput(f.endAt), notes: f.notes || null, packageId: f.packageId || null, discount: Number(f.discount) || 0,
      venues: venueRows.map((v) => ({ venueId: v.venueId, startAt: fromLocalInput(v.startAt), endAt: fromLocalInput(v.endAt), layout: v.layout || null })),
      lines: lines.map((l) => ({ category: l.category, description: l.description, qty: Number(l.qty) || 0, unitPrice: Number(l.unitPrice) || 0, perGuest: l.perGuest })),
      staff: staff.map((s) => ({ name: s.name, role: s.role, userId: null, hours: Number(s.hours) || 0, cost: Number(s.cost) || 0 })), instalments: null, guestId }),
    onSuccess: (e) => { toast.success(`${e.summary.number} saved`); qc.invalidateQueries({ queryKey: ['events'] }); qc.invalidateQueries({ queryKey: ['event', e.summary.id] }); qc.invalidateQueries({ queryKey: ['ev-calendar'] }); onSaved(e.summary.id) },
    onError: (e) => toast.error(e.message),
  })
  const venueName = (vid: string) => venues.data?.find((v) => v.id === vid)?.name ?? '?'
  if (id && !loaded) return null
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={id ? `Edit ${existing.data?.summary.number ?? ''}` : 'New event enquiry'} className="max-w-4xl">
        <GuestPicker open={pickGuest} onClose={() => setPickGuest(false)} title="Client's guest profile" onPick={(g) => {
          setGuest(g); setGuestId(g.id); set({ clientName: f.clientName || g.fullName, clientPhone: f.clientPhone || (g.phone && !g.phone.includes('*') ? g.phone : ''), clientEmail: f.clientEmail || (g.email && !g.email.includes('*') ? g.email : '') }) }} />
        <form className="min-w-0 space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-4">
            <Field label="Event" className="sm:col-span-2"><Input value={f.title} onChange={(e) => set({ title: e.target.value })} required placeholder="Mensah–Owusu wedding reception" /></Field>
            <Field label="Kind"><Select value={f.kind} onChange={(e) => set({ kind: e.target.value as EventKind })}>{KINDS.map((k) => <option key={k}>{k}</option>)}</Select></Field>
            <Field label="Guests"><Input type="number" min={1} value={f.guests} onChange={(e) => set({ guests: e.target.value })} required /></Field>
            <Field label="Client"><div className="flex gap-1"><Input value={f.clientName} onChange={(e) => set({ clientName: e.target.value })} required />
              {has('crm.view') && <Button type="button" variant={guestId ? 'secondary' : 'outline'} size="icon" className="shrink-0" title={guestId ? 'Linked to the guest profile' : 'Link to a guest profile (visits, spend, points)'} onClick={() => setPickGuest(true)}><BadgeCheck /></Button>}</div></Field>
            <Field label="Company"><Input value={f.clientCompany} onChange={(e) => set({ clientCompany: e.target.value })} /></Field>
            <Field label="Phone"><Input value={f.clientPhone} onChange={(e) => set({ clientPhone: e.target.value })} /></Field>
            <Field label="Email"><Input type="email" value={f.clientEmail} onChange={(e) => set({ clientEmail: e.target.value })} /></Field>
            <Field label="Starts"><Input type="datetime-local" value={f.startAt} onChange={(e) => set({ startAt: e.target.value })} required /></Field>
            <Field label="Ends"><Input type="datetime-local" value={f.endAt} onChange={(e) => set({ endAt: e.target.value })} required /></Field>
            <Field label="TIN (invoices)"><Input value={f.clientTin} onChange={(e) => set({ clientTin: e.target.value })} /></Field>
            {guestId && <div className="sm:col-span-4">{guest ? <GuestLine g={guest} onClear={() => { setGuestId(null); setGuest(null) }} /> : <GuestInsight guestId={guestId} />}</div>}
            <Field label="Package"><Select value={f.packageId} onChange={(e) => applyPackage(e.target.value)}><option value="">None</option>{(packages.data ?? []).filter((p) => p.isActive).map((p) => <option key={p.id} value={p.id}>{p.name} · {money(p.pricePerGuest)}/guest</option>)}</Select></Field>
          </div>

          <div className="rounded-lg border p-3">
            <div className="mb-2 text-sm font-medium">Venues</div>
            <div className="mb-2 flex flex-wrap gap-2">
              {(avail.data ?? []).map((a) => {
                const cap = Math.max(a.capacitySeated, a.capacityStanding); const used = venueRows.some((v) => v.venueId === a.venueId)
                return (
                  <button type="button" key={a.venueId} disabled={used} onClick={() => addVenue(a)} title={a.clashWith ?? ''}
                    className={cn('rounded-md border px-2 py-1 text-left text-xs', !a.free && 'border-destructive/50 bg-destructive/5', used && 'opacity-40', cap > 0 && guests > cap && 'line-through')}>
                    <div className="font-medium">{a.venue} {a.free ? '' : '· booked'}</div>
                    <div className="text-muted-foreground">{a.capacitySeated} seated / {a.capacityStanding} standing · {money(a.suggestedCharge)}</div>
                  </button>
                )
              })}
            </div>
            {venueRows.map((v, i) => (
              <div key={i} className="mb-1 grid items-center gap-2 sm:grid-cols-[1fr_auto_auto_1fr_auto]">
                <span className="text-sm font-medium">{venueName(v.venueId)}</span>
                <Input className="h-8" type="datetime-local" value={v.startAt} onChange={(e) => setVenueRows(venueRows.map((x, j) => (j === i ? { ...x, startAt: e.target.value } : x)))} />
                <Input className="h-8" type="datetime-local" value={v.endAt} onChange={(e) => setVenueRows(venueRows.map((x, j) => (j === i ? { ...x, endAt: e.target.value } : x)))} />
                <Input className="h-8" placeholder="Layout (theatre, banquet…)" value={v.layout} onChange={(e) => setVenueRows(venueRows.map((x, j) => (j === i ? { ...x, layout: e.target.value } : x)))} />
                <Button type="button" size="sm" variant="ghost" onClick={() => setVenueRows(venueRows.filter((_, j) => j !== i))}><Trash2 /></Button>
              </div>
            ))}
            {venueRows.length === 0 && <div className="text-xs text-muted-foreground">Pick a venue above (red ones are already held for the time chosen). Off-site events need none.</div>}
          </div>

          <div className="rounded-lg border p-3">
            <div className="mb-2 flex items-center justify-between text-sm font-medium">Items <Button type="button" size="sm" variant="outline" onClick={() => setLines([...lines, { category: 'Catering', description: '', qty: '1', unitPrice: '0', perGuest: false }])}><Plus /> Item</Button></div>
            {lines.map((l, i) => (
              <div key={i} className="mb-1 grid items-center gap-2 sm:grid-cols-[8rem_1fr_5rem_7rem_auto_7rem_auto]">
                <Select className="h-8" value={l.category} onChange={(e) => setLines(lines.map((x, j) => (j === i ? { ...x, category: e.target.value as LineCategory } : x)))}>{CATEGORIES.map((c) => <option key={c}>{c}</option>)}</Select>
                <Input className="h-8" value={l.description} onChange={(e) => setLines(lines.map((x, j) => (j === i ? { ...x, description: e.target.value } : x)))} required />
                <Input className="h-8" type="number" min={0} step="any" value={l.qty} onChange={(e) => setLines(lines.map((x, j) => (j === i ? { ...x, qty: e.target.value } : x)))} />
                <Input className="h-8" type="number" min={0} step="0.01" value={l.unitPrice} onChange={(e) => setLines(lines.map((x, j) => (j === i ? { ...x, unitPrice: e.target.value } : x)))} />
                <label className="flex items-center gap-1 text-xs"><input type="checkbox" checked={l.perGuest} onChange={(e) => setLines(lines.map((x, j) => (j === i ? { ...x, perGuest: e.target.checked } : x)))} /> per guest</label>
                <span className="text-right text-sm tabular-nums">{money(amount(l))}</span>
                <Button type="button" size="sm" variant="ghost" onClick={() => setLines(lines.filter((_, j) => j !== i))}><Trash2 /></Button>
              </div>
            ))}
            <div className="mt-2 flex flex-wrap items-center justify-end gap-3 text-sm">
              Discount <Input className="h-8 w-28" type="number" min={0} step="0.01" value={f.discount} onChange={(e) => set({ discount: e.target.value })} />
              <span>Subtotal <b className="tabular-nums">{money(subtotal)}</b></span>
              {!settings.data?.pricesIncludeTax && taxRate > 0 && <span className="text-muted-foreground">+ taxes ≈ {money((subtotal - (Number(f.discount) || 0)) * taxRate)}</span>}
            </div>
          </div>

          <div className="rounded-lg border p-3">
            <div className="mb-2 flex items-center justify-between text-sm font-medium">Staff on the event <Button type="button" size="sm" variant="outline" onClick={() => setStaff([...staff, { name: '', role: 'Waiter', hours: '8', cost: '0' }])}><Plus /> Staff</Button></div>
            {staff.map((s, i) => (
              <div key={i} className="mb-1 grid items-center gap-2 sm:grid-cols-[1fr_10rem_6rem_7rem_auto]">
                <Input className="h-8" placeholder="Name or team" value={s.name} onChange={(e) => setStaff(staff.map((x, j) => (j === i ? { ...x, name: e.target.value } : x)))} required />
                <Input className="h-8" placeholder="Role" value={s.role} onChange={(e) => setStaff(staff.map((x, j) => (j === i ? { ...x, role: e.target.value } : x)))} />
                <Input className="h-8" type="number" min={0} step="0.5" placeholder="Hours" value={s.hours} onChange={(e) => setStaff(staff.map((x, j) => (j === i ? { ...x, hours: e.target.value } : x)))} />
                <Input className="h-8" type="number" min={0} step="0.01" placeholder="Cost" value={s.cost} onChange={(e) => setStaff(staff.map((x, j) => (j === i ? { ...x, cost: e.target.value } : x)))} />
                <Button type="button" size="sm" variant="ghost" onClick={() => setStaff(staff.filter((_, j) => j !== i))}><Trash2 /></Button>
              </div>
            ))}
          </div>
          <Field label="Notes (menu choices, set-up, special requests)"><Textarea rows={2} value={f.notes} onChange={(e) => set({ notes: e.target.value })} /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export function EventDialog({ id, onClose, onEdit }: { id: string; onClose: () => void; onEdit?: (id: string) => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const q = useQuery({ queryKey: ['event', id], queryFn: () => get<EventDetail>(`/api/events/${id}`) })
  const settings = useSettings()
  const accounts = useQuery({ queryKey: ['ev-accounts'], queryFn: () => get<MoneyAccount[]>('/api/events/accounts'), staleTime: 5 * 60_000 })
  const [panel, setPanel] = useState<'' | 'pay' | 'refund' | 'expense' | 'invoice' | 'cancel' | 'waive'>('')
  const done = (e: EventDetail) => { qc.setQueryData(['event', id], e); ['events', 'ev-dashboard', 'ev-calendar'].forEach((k) => qc.invalidateQueries({ queryKey: [k] })); setPanel('') }
  const act = useMutation({ mutationFn: ({ path, body }: { path: string; body?: unknown }) => post<EventDetail>(`/api/events/${id}/${path}`, body ?? {}), onSuccess: done, onError: (e) => toast.error(e.message) })
  const e = q.data; const s = e?.summary
  const editable = s && ['Enquiry', 'Quoted', 'Confirmed'].includes(s.status)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={s ? `${s.number} · ${s.title}` : 'Event'} className="max-w-4xl">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : e && s && (
          <div className="min-w-0 space-y-4">
            <div className="flex flex-wrap items-center gap-2 text-sm">
              <StatusBadge s={s.status} />
              <span>{fmtSpan(s.startAt, s.endAt)} · {e.finalGuests ?? s.guests} guests · {s.clientCompany ? `${s.clientCompany} (${s.clientName})` : s.clientName}{e.clientPhone && ` · ${e.clientPhone}`}</span>
              {s.status === 'Quoted' && e.quoteValidUntil && <span className="text-muted-foreground">quote valid to {fmtDate(e.quoteValidUntil)}</span>}
              {s.invoiceNumber && <span className="font-mono">{s.invoiceNumber}</span>}
            </div>
            {e.cancelledReason && <div className="rounded-md border border-destructive/40 bg-destructive/5 p-2 text-sm">Cancelled: {e.cancelledReason}{e.cancellationFee > 0 && ` · fee kept ${money(e.cancellationFee)}`}</div>}
            <div className="grid gap-3 sm:grid-cols-4">
              <Card className="p-3"><div className="text-xs text-muted-foreground">Total</div><div className="font-semibold tabular-nums">{money(s.total)}</div><div className="text-xs text-muted-foreground">tax {money(e.taxTotal)}</div></Card>
              <Card className="p-3"><div className="text-xs text-muted-foreground">Paid</div><div className="font-semibold tabular-nums">{money(s.paid)}</div><div className={cn('text-xs', s.depositMet ? 'text-success' : 'text-muted-foreground')}>deposit {money(s.depositRequired)}</div></Card>
              <Card className="p-3"><div className="text-xs text-muted-foreground">Balance</div><div className={cn('font-semibold tabular-nums', s.overdue > 0 && 'text-destructive')}>{s.status === 'Cancelled' ? '—' : money(s.balance)}</div>{s.overdue > 0 && <div className="text-xs text-destructive">{money(s.overdue)} overdue</div>}</Card>
              <Card className="p-3"><div className="text-xs text-muted-foreground">Profit</div><div className={cn('font-semibold tabular-nums', e.profit.profit < 0 && 'text-destructive')}>{money(e.profit.profit)}</div><div className="text-xs text-muted-foreground">{e.profit.marginPercent ?? '—'}% · costs {money(e.profit.expenses + e.profit.staffCost)}</div></Card>
            </div>

            <div className="flex flex-wrap gap-2">
              {editable && onEdit && has('events.quote') && <Button size="sm" variant="outline" onClick={() => onEdit(id)}>Edit</Button>}
              {['Enquiry', 'Quoted'].includes(s.status) && has('events.quote') && <Button size="sm" onClick={() => act.mutate({ path: 'quote' })}><FileText /> {s.status === 'Quoted' ? 'Re-quote' : 'Issue quotation'}</Button>}
              {s.status === 'Quoted' && has('events.manage') && <Button size="sm" onClick={() => (s.depositMet ? act.mutate({ path: 'confirm', body: { waiveDeposit: false, note: null } }) : setPanel('waive'))}><CalendarCheck /> Confirm booking</Button>}
              {s.status !== 'Cancelled' && has('events.settle') && (s.status !== 'Invoiced' || s.balance > 0) && <Button size="sm" variant="outline" onClick={() => setPanel('pay')}>Receive payment</Button>}
              {has('events.settle') && s.paid > 0 && <Button size="sm" variant="ghost" onClick={() => setPanel('refund')}>Refund</Button>}
              {s.status !== 'Enquiry' && has('events.manage') && <Button size="sm" variant="outline" onClick={() => setPanel('expense')}><Receipt /> Expense</Button>}
              {s.status === 'Confirmed' && has('events.settle') && <Button size="sm" onClick={() => setPanel('invoice')}>Final invoice</Button>}
              {editable && has('events.manage') && <Button size="sm" variant="ghost" onClick={() => setPanel('cancel')}><Ban /> Cancel</Button>}
              <Button size="sm" variant="outline" className="ml-auto" onClick={() => printEvent(e, settings.data)}><Printer /> {s.status === 'Invoiced' ? 'Invoice' : s.status === 'Confirmed' ? 'Confirmation' : 'Quotation'}</Button>
            </div>
            {panel && <EventPanel panel={panel} e={e} accounts={accounts.data ?? []} busy={act.isPending} onCancel={() => setPanel('')} onSubmit={(path, body) => act.mutate({ path, body })} />}

            <div className="grid gap-4 lg:grid-cols-2">
              <div className="min-w-0 space-y-2">
                <Table>
                  <THead><TR><TH>Item</TH><TH className="text-right">Qty</TH><TH className="text-right">Amount</TH></TR></THead>
                  <TBody>
                    {e.lines.length === 0 && <EmptyRow colSpan={3}>No items.</EmptyRow>}
                    {e.lines.map((l) => <TR key={l.id}><TD className="text-sm">{l.description}<div className="text-xs text-muted-foreground">{l.category}{l.perGuest && ` · ${money(l.unitPrice)} per guest`}</div></TD>
                      <TD className="text-right tabular-nums">{l.perGuest ? (e.finalGuests ?? s.guests) * l.qty : l.qty}</TD><TD className="text-right tabular-nums">{money(l.amount)}</TD></TR>)}
                    {e.discount > 0 && <TR><TD colSpan={2} className="text-right text-sm">Discount</TD><TD className="text-right tabular-nums">-{money(e.discount)}</TD></TR>}
                    {e.taxes.map((t) => <TR key={t.code}><TD colSpan={2} className="text-right text-sm text-muted-foreground">{t.name}{e.pricesIncludeTax && ' (incl.)'}</TD><TD className="text-right tabular-nums text-muted-foreground">{money(t.amount)}</TD></TR>)}
                    <TR className="font-semibold"><TD colSpan={2}>Total</TD><TD className="text-right tabular-nums">{money(s.total)}</TD></TR>
                  </TBody>
                </Table>
                {e.venueBookings.length > 0 && <div className="text-sm"><b>Venues:</b> {e.venueBookings.map((v) => `${v.venue} ${fmtSpan(v.startAt, v.endAt)}${v.layout ? ` (${v.layout})` : ''}`).join('; ')}</div>}
                {e.staff.length > 0 && <div className="text-sm"><b>Staff:</b> {e.staff.map((x) => `${x.name} (${x.role}, ${x.hours} h, ${money(x.cost)})`).join('; ')}</div>}
                {e.notes && <p className="text-sm text-muted-foreground">{e.notes}</p>}
              </div>
              <div className="min-w-0 space-y-3">
                {s.status !== 'Invoiced' && s.status !== 'Cancelled' && (
                  <Table>
                    <THead><TR><TH>Payment plan</TH><TH>Due</TH><TH className="text-right">Amount</TH></TR></THead>
                    <TBody>{e.instalments.map((i, k) => <TR key={k}><TD className="text-sm">{i.label}</TD><TD className={cn('whitespace-nowrap text-sm', i.overdue && 'text-destructive')}>{fmtShort(i.dueDate)}{i.overdue && ' · overdue'}</TD>
                      <TD className="text-right tabular-nums">{money(i.amount)}<div className={cn('text-xs', i.paidTowards >= i.amount ? 'text-success' : 'text-muted-foreground')}>{i.paidTowards >= i.amount ? 'paid' : `${money(i.paidTowards)} paid`}</div></TD></TR>)}</TBody>
                  </Table>
                )}
                <Table>
                  <THead><TR><TH>Payments</TH><TH>Ref</TH><TH className="text-right">Amount</TH></TR></THead>
                  <TBody>
                    {e.payments.length === 0 && <EmptyRow colSpan={3}>None yet.</EmptyRow>}
                    {e.payments.map((p) => <TR key={p.id}><TD className="whitespace-nowrap text-sm">{fmtShort(p.date)} · {p.kind}<div className="font-mono text-xs text-muted-foreground">{p.number}</div></TD><TD className="text-sm">{p.reference ?? '—'}{p.gatewayChargeId && <div className="text-xs text-muted-foreground">Verified through the gateway</div>}</TD><TD className={cn('text-right tabular-nums', p.amount < 0 && 'text-destructive')}>{money(p.amount)}</TD></TR>)}
                  </TBody>
                </Table>
                {e.expenses.length > 0 && (
                  <Table>
                    <THead><TR><TH>Expenses</TH><TH className="text-right">Amount</TH></TR></THead>
                    <TBody>{e.expenses.map((x) => <TR key={x.id}><TD className="text-sm">{x.description}<div className="text-xs text-muted-foreground">{x.category} · {fmtShort(x.date)}{x.posted && ' · paid'}</div></TD><TD className="text-right tabular-nums">{money(x.amount)}</TD></TR>)}</TBody>
                  </Table>
                )}
                {e.profit.byCategory.length > 0 && (
                  <Table>
                    <THead><TR><TH>Profitability</TH><TH className="text-right">Revenue</TH><TH className="text-right">Cost</TH></TR></THead>
                    <TBody>{e.profit.byCategory.map((c) => <TR key={c.category}><TD className="text-sm">{c.category}</TD><TD className="text-right tabular-nums">{money(c.revenue)}</TD><TD className="text-right tabular-nums">{money(c.cost)}</TD></TR>)}
                      <TR className="font-semibold"><TD>Profit (before tax, after discount)</TD><TD colSpan={2} className="text-right tabular-nums">{money(e.profit.profit)} · {money(e.profit.perGuestRevenue)}/guest</TD></TR></TBody>
                  </Table>
                )}
              </div>
            </div>
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}

function EventPanel({ panel, e, accounts, busy, onCancel, onSubmit }: { panel: string; e: EventDetail; accounts: MoneyAccount[]; busy: boolean; onCancel: () => void; onSubmit: (path: string, body: unknown) => void }) {
  const s = e.summary
  const suggested = panel === 'pay' ? (s.status === 'Quoted' && !s.depositMet ? s.depositRequired - s.paid : s.balance) : panel === 'refund' ? s.paid - e.cancellationFee : 0
  const [amount, setAmount] = useState(suggested > 0 ? suggested.toFixed(2) : '')
  const [account, setAccount] = useState(accounts[0]?.id ?? ''); const [ref, setRef] = useState(''); const [text, setText] = useState('')
  const [cat, setCat] = useState<LineCategory>('Catering'); const [paid, setPaid] = useState(true); const [guests, setGuests] = useState(String(e.finalGuests ?? s.guests))
  const today = useMemo(() => new Date().toLocaleDateString('en-CA'), [])
  // Through the payment gateway: a prompt to the client's phone or a payment QR (pay), or back to the wallet/card that paid (refund).
  const gw = useGateway()
  const ZERO = '00000000-0000-0000-0000-000000000000'
  const viaGateway = panel === 'pay' && (account === 'gw:momo' || account === 'gw:link')
  const refundVia = panel === 'refund' && account.startsWith('gw:charge:') ? account.slice(10) : null
  const gatewayPaid = e.payments.filter((p) => p.gatewayChargeId && p.amount > 0)
  const submit = (ev: React.FormEvent) => {
    ev.preventDefault()
    switch (panel) {
      case 'pay': return viaGateway ? undefined : onSubmit('payments', { id: crypto.randomUUID(), amount: Number(amount), accountId: account, date: null, reference: ref || null })
      case 'refund': return onSubmit('payments', { id: crypto.randomUUID(), amount: -Math.abs(Number(amount)), accountId: refundVia ? ZERO : account, date: null, reference: refundVia ? null : ref || null, gatewayChargeId: refundVia })
      case 'expense': return onSubmit('expenses', { id: crypto.randomUUID(), date: today, category: cat, description: text, amount: Number(amount), paidFromAccountId: paid ? account : null })
      case 'invoice': return onSubmit('invoice', { finalGuests: Number(guests) })
      case 'cancel': return onSubmit('cancel', { reason: text, fee: Number(amount) || 0 })
      case 'waive': return onSubmit('confirm', { waiveDeposit: true, note: text })
    }
  }
  const titles: Record<string, string> = { pay: 'Receive payment', refund: 'Refund to the client', expense: 'Record an event cost', invoice: 'Final invoice', cancel: 'Cancel the event', waive: `Deposit of ${money(s.depositRequired)} not yet paid — confirm anyway?` }
  return (
    <form onSubmit={submit} className="space-y-2 rounded-lg border bg-muted/30 p-3">
      <div className="text-sm font-medium">{titles[panel]}</div>
      {(panel === 'pay' || panel === 'refund') && <div className="grid gap-2 sm:grid-cols-3">
        <Input type="number" min={0.01} step="0.01" value={amount} onChange={(x) => setAmount(x.target.value)} required />
        <Select value={account} onChange={(x) => setAccount(x.target.value)} required><option value="">Account…</option>{accounts.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}
          {panel === 'pay' && gw.data?.enabled && gw.data.mobileMoney && <option value="gw:momo">Mobile money prompt ({gw.data.provider})</option>}
          {panel === 'pay' && gw.data?.enabled && gw.data.paymentLinks && <option value="gw:link">Card or MoMo by QR ({gw.data.provider})</option>}
          {panel === 'refund' && gw.data?.refunds && gatewayPaid.map((p) => <option key={p.id} value={`gw:charge:${p.gatewayChargeId}`}>Back through {gw.data!.provider} to {p.reference}</option>)}
        </Select>
        {!viaGateway && !refundVia && <Input placeholder="Reference (MoMo, transfer…)" value={ref} onChange={(x) => setRef(x.target.value)} />}
      </div>}
      {viaGateway && <GatewayPrompt purpose="Event" purposeId={s.id} purposeRef={s.number} channel={account === 'gw:momo' ? 'MobileMoney' : 'Link'} amount={Number(amount) || 0}
        defaultPhone={e.clientPhone} busy={busy} onPaid={(c) => onSubmit('payments', { id: crypto.randomUUID(), amount: c.amount, accountId: ZERO, date: null, reference: null, gatewayChargeId: c.id })} />}
      {panel === 'expense' && <div className="grid gap-2 sm:grid-cols-4">
        <Select value={cat} onChange={(x) => setCat(x.target.value as LineCategory)}>{CATEGORIES.map((c) => <option key={c}>{c}</option>)}</Select>
        <Input placeholder="Chair hire, extra drinks…" value={text} onChange={(x) => setText(x.target.value)} required />
        <Input type="number" min={0.01} step="0.01" placeholder="Amount" value={amount} onChange={(x) => setAmount(x.target.value)} required />
        <div className="flex items-center gap-2"><input type="checkbox" checked={paid} onChange={(x) => setPaid(x.target.checked)} />
          <Select className="h-9" value={account} onChange={(x) => setAccount(x.target.value)} disabled={!paid}>{accounts.map((a) => <option key={a.id} value={a.id}>Paid from {a.code}</option>)}</Select></div>
      </div>}
      {panel === 'invoice' && <div className="flex flex-wrap items-center gap-2 text-sm">Final number of guests <Input className="h-9 w-28" type="number" min={1} value={guests} onChange={(x) => setGuests(x.target.value)} required />
        <span className="text-muted-foreground">Per-guest items are charged at this count; deposits are applied and the rest becomes a receivable.</span></div>}
      {panel === 'cancel' && <div className="grid gap-2 sm:grid-cols-3">
        <Input className="sm:col-span-2" placeholder="Reason" value={text} onChange={(x) => setText(x.target.value)} required />
        <Input type="number" min={0} max={s.paid} step="0.01" placeholder={`Fee kept (of ${money(s.paid)} paid)`} value={amount} onChange={(x) => setAmount(x.target.value)} />
      </div>}
      {panel === 'waive' && <Input placeholder="Why the deposit is waived (corporate account, regular client…)" value={text} onChange={(x) => setText(x.target.value)} required />}
      <div className="flex justify-end gap-2"><Button type="button" size="sm" variant="ghost" onClick={onCancel}>Back</Button>{!viaGateway && <Button type="submit" size="sm" loading={busy}>Save</Button>}</div>
    </form>
  )
}
