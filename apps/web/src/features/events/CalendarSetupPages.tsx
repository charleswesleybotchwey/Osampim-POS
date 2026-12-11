import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ChevronLeft, ChevronRight, Plus, Trash2 } from 'lucide-react'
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
import { fmtTime, money, toLocalInput, usePackages, useVenues } from './shared'
import { EventDialog, EventEditor } from './BookingPages'
import { CATEGORIES, KINDS, type CalendarEntry, type EventKind, type LineCategory, type Package, type Venue } from './types'

const iso = (d: Date) => d.toLocaleDateString('en-CA')
const COLOURS: Record<string, string> = { Enquiry: 'bg-secondary text-secondary-foreground border-dashed', Quoted: 'bg-warning/20 border-warning', Confirmed: 'bg-primary/15 border-primary', Invoiced: 'bg-success/15 border-success' }

export function EventCalendarPage() {
  const has = useSession((s) => s.has)
  const [start, setStart] = useState(() => { const d = new Date(); d.setDate(d.getDate() - ((d.getDay() + 6) % 7)); return d })
  const days = Array.from({ length: 14 }, (_, i) => { const d = new Date(start); d.setDate(d.getDate() + i); return d })
  const venues = useVenues()
  const q = useQuery({ queryKey: ['ev-calendar', iso(start)], queryFn: () => get<CalendarEntry[]>('/api/events/calendar', { from: iso(days[0]), to: iso(days[13]) }) })
  const [open, setOpen] = useState<string | null>(null)
  const [create, setCreate] = useState<{ venueId: string; start: string } | null>(null)
  const move = (n: number) => { const d = new Date(start); d.setDate(d.getDate() + n); setStart(d) }
  const active = (venues.data ?? []).filter((v) => v.isActive)
  return (
    <>
      <PageHeader title="Venue calendar" description="Two weeks across every venue. Dashed: enquiries (not holding the venue); amber: quoted (held); blue: confirmed; green: invoiced. Click an empty day to start an enquiry."
        actions={<div className="flex gap-1"><Button variant="outline" size="sm" onClick={() => move(-7)}><ChevronLeft /></Button><Button variant="outline" size="sm" onClick={() => { const d = new Date(); d.setDate(d.getDate() - ((d.getDay() + 6) % 7)); setStart(d) }}>This week</Button><Button variant="outline" size="sm" onClick={() => move(7)}><ChevronRight /></Button></div>} />
      {q.isLoading || venues.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <div className="overflow-x-auto rounded-lg border">
          <div className="grid min-w-[1100px]" style={{ gridTemplateColumns: `9rem repeat(14, minmax(0, 1fr))` }}>
            <div className="border-b bg-muted/40 p-2 text-xs font-medium">Venue</div>
            {days.map((d) => <div key={iso(d)} className={cn('border-b border-l bg-muted/40 p-2 text-center text-xs', iso(d) === iso(new Date()) && 'font-bold text-primary', [0, 6].includes(d.getDay()) && 'bg-muted')}>
              {d.toLocaleDateString('en-GB', { weekday: 'short' })}<br />{d.getDate()} {d.toLocaleDateString('en-GB', { month: 'short' })}</div>)}
            {active.length === 0 && <div className="col-span-15 p-4 text-sm text-muted-foreground">Add venues under Venues & packages.</div>}
            {active.map((v) => (
              <div key={v.id} className="contents">
                <div className="border-b p-2 text-sm font-medium">{v.name}<div className="text-xs font-normal text-muted-foreground">{v.capacitySeated} seated</div></div>
                {days.map((d) => {
                  const items = (q.data ?? []).filter((c) => c.venueId === v.id && iso(new Date(c.startAt)) <= iso(d) && iso(new Date(c.endAt)) >= iso(d))
                  return (
                    <div key={iso(d)} className="min-h-[4.5rem] space-y-1 border-b border-l p-1" onClick={() => { if (items.length === 0 && has('events.quote')) { const s = new Date(d); s.setHours(10, 0, 0, 0); setCreate({ venueId: v.id, start: toLocalInput(s.toISOString()) }) } }}>
                      {items.map((c) => (
                        <button key={c.eventId + c.startAt} onClick={(e) => { e.stopPropagation(); setOpen(c.eventId) }} className={cn('block w-full truncate rounded border px-1 py-0.5 text-left text-[11px] leading-tight', COLOURS[c.status])} title={`${c.number} ${c.title} · ${c.clientName}`}>
                          <b>{fmtTime(c.startAt)}</b> {c.title}<div className="truncate text-[10px] opacity-70">{c.guests} · {c.clientName}</div>
                        </button>
                      ))}
                    </div>
                  )
                })}
              </div>
            ))}
          </div>
        </div>
      )}
      {open && <EventDialog id={open} onClose={() => setOpen(null)} />}
      {create && <EventEditor id={null} defaults={create} onClose={() => setCreate(null)} onSaved={(id) => { setCreate(null); setOpen(id) }} />}
    </>
  )
}

export function EventSetupPage() {
  const has = useSession((s) => s.has)
  const venues = useVenues(); const packages = usePackages()
  const [venue, setVenue] = useState<Venue | 'new' | null>(null)
  const [pkg, setPkg] = useState<Package | 'new' | null>(null)
  return (
    <>
      <PageHeader title="Venues and packages" description="Bookable spaces with their capacity, rates and set-up buffer; ready-made packages priced per guest." />
      <div className="grid gap-5 xl:grid-cols-2">
        <Card className="min-w-0 space-y-3 p-4">
          <div className="flex items-center justify-between"><h2 className="font-semibold">Venues</h2>{has('events.manage') && <Button size="sm" onClick={() => setVenue('new')}><Plus /> Venue</Button>}</div>
          <Table>
            <THead><TR><TH>Venue</TH><TH className="text-right">Seated / standing</TH><TH className="text-right">Hour · half · full day</TH></TR></THead>
            <TBody>
              {(venues.data ?? []).length === 0 && <EmptyRow colSpan={3}>No venues.</EmptyRow>}
              {(venues.data ?? []).map((v) => <TR key={v.id} className={cn('cursor-pointer', !v.isActive && 'opacity-50')} onClick={() => has('events.manage') && setVenue(v)}>
                <TD><div className="font-medium">{v.name}</div><div className="text-xs text-muted-foreground">{v.code} · {v.bufferMinutes} min set-up buffer</div></TD>
                <TD className="text-right tabular-nums">{v.capacitySeated} / {v.capacityStanding}</TD>
                <TD className="text-right text-sm tabular-nums">{money(v.hourlyRate)} · {money(v.halfDayRate)} · {money(v.fullDayRate)}</TD></TR>)}
            </TBody>
          </Table>
        </Card>
        <Card className="min-w-0 space-y-3 p-4">
          <div className="flex items-center justify-between"><h2 className="font-semibold">Packages</h2>{has('events.manage') && <Button size="sm" onClick={() => setPkg('new')}><Plus /> Package</Button>}</div>
          <Table>
            <THead><TR><TH>Package</TH><TH className="text-right">Per guest</TH><TH className="text-right">Fixed</TH></TR></THead>
            <TBody>
              {(packages.data ?? []).length === 0 && <EmptyRow colSpan={3}>No packages.</EmptyRow>}
              {(packages.data ?? []).map((p) => <TR key={p.id} className={cn('cursor-pointer', !p.isActive && 'opacity-50')} onClick={() => has('events.manage') && setPkg(p)}>
                <TD><div className="font-medium">{p.name}</div><div className="text-xs text-muted-foreground">{p.kind}{p.minimumGuests > 0 && ` · min ${p.minimumGuests} guests`} · {p.items.length} items</div></TD>
                <TD className="text-right tabular-nums">{money(p.pricePerGuest)}</TD><TD className="text-right tabular-nums">{money(p.fixedPrice)}</TD></TR>)}
            </TBody>
          </Table>
        </Card>
      </div>
      {venue && <VenueDialog v={venue === 'new' ? null : venue} onClose={() => setVenue(null)} />}
      {pkg && <PackageDialog p={pkg === 'new' ? null : pkg} onClose={() => setPkg(null)} />}
    </>
  )
}

function VenueDialog({ v, onClose }: { v: Venue | null; onClose: () => void }) {
  const qc = useQueryClient()
  const [f, setF] = useState({ code: v?.code ?? '', name: v?.name ?? '', seated: String(v?.capacitySeated ?? 100), standing: String(v?.capacityStanding ?? 150), hourly: String(v?.hourlyRate ?? 0),
    half: String(v?.halfDayRate ?? 0), full: String(v?.fullDayRate ?? 0), buffer: String(v?.bufferMinutes ?? 60), active: v?.isActive ?? true, notes: v?.notes ?? '' })
  const set = (p: Partial<typeof f>) => setF({ ...f, ...p })
  const save = useMutation({
    mutationFn: () => {
      const body = { code: f.code, name: f.name, capacitySeated: Number(f.seated) || 0, capacityStanding: Number(f.standing) || 0, hourlyRate: Number(f.hourly) || 0, halfDayRate: Number(f.half) || 0,
        fullDayRate: Number(f.full) || 0, bufferMinutes: Number(f.buffer) || 0, isActive: f.active, notes: f.notes || null }
      return v ? put(`/api/events/venues/${v.id}`, body) : post('/api/events/venues', body)
    },
    onSuccess: () => { toast.success('Venue saved'); qc.invalidateQueries({ queryKey: ['venues'] }); onClose() }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={v ? v.name : 'New venue'}>
        <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Code"><Input placeholder="Automatic" value={f.code} onChange={(e) => set({ code: e.target.value.toUpperCase() })} /></Field>
            <Field label="Name" className="sm:col-span-2"><Input value={f.name} onChange={(e) => set({ name: e.target.value })} required /></Field>
            <Field label="Seated"><Input type="number" min={0} value={f.seated} onChange={(e) => set({ seated: e.target.value })} /></Field>
            <Field label="Standing"><Input type="number" min={0} value={f.standing} onChange={(e) => set({ standing: e.target.value })} /></Field>
            <Field label="Set-up buffer (min)"><Input type="number" min={0} value={f.buffer} onChange={(e) => set({ buffer: e.target.value })} /></Field>
            <Field label="Per hour"><Input type="number" min={0} step="0.01" value={f.hourly} onChange={(e) => set({ hourly: e.target.value })} /></Field>
            <Field label="Half day (≤ 5 h)"><Input type="number" min={0} step="0.01" value={f.half} onChange={(e) => set({ half: e.target.value })} /></Field>
            <Field label="Full day"><Input type="number" min={0} step="0.01" value={f.full} onChange={(e) => set({ full: e.target.value })} /></Field>
          </div>
          <Field label="Notes (AV, power, access)"><Textarea rows={2} value={f.notes} onChange={(e) => set({ notes: e.target.value })} /></Field>
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.active} onChange={(e) => set({ active: e.target.checked })} /> Bookable</label>
          <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

type ItemRow = { category: LineCategory; description: string; qty: string; unitPrice: string; perGuest: boolean }

function PackageDialog({ p, onClose }: { p: Package | null; onClose: () => void }) {
  const qc = useQueryClient()
  const [f, setF] = useState({ name: p?.name ?? '', kind: (p?.kind ?? 'Wedding') as EventKind, description: p?.description ?? '', min: String(p?.minimumGuests ?? 0), active: p?.isActive ?? true })
  const [items, setItems] = useState<ItemRow[]>(p?.items.map((i) => ({ category: i.category, description: i.description, qty: String(i.qty), unitPrice: String(i.unitPrice), perGuest: i.perGuest }))
    ?? [{ category: 'Catering', description: 'Buffet', qty: '1', unitPrice: '0', perGuest: true }])
  const save = useMutation({
    mutationFn: () => {
      const body = { name: f.name, kind: f.kind, description: f.description || null, minimumGuests: Number(f.min) || 0, isActive: f.active,
        items: items.map((i) => ({ category: i.category, description: i.description, qty: Number(i.qty) || 0, unitPrice: Number(i.unitPrice) || 0, perGuest: i.perGuest })) }
      return p ? put(`/api/events/packages/${p.id}`, body) : post('/api/events/packages', body)
    },
    onSuccess: () => { toast.success('Package saved'); qc.invalidateQueries({ queryKey: ['packages'] }); onClose() }, onError: (e) => toast.error(e.message),
  })
  const perGuest = items.filter((i) => i.perGuest).reduce((s, i) => s + (Number(i.qty) || 1) * (Number(i.unitPrice) || 0), 0)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={p ? p.name : 'New package'} className="max-w-2xl">
        <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Name" className="sm:col-span-2"><Input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} required /></Field>
            <Field label="Kind"><Select value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value as EventKind })}>{KINDS.map((k) => <option key={k}>{k}</option>)}</Select></Field>
            <Field label="Description" className="sm:col-span-2"><Input value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} /></Field>
            <Field label="Minimum guests"><Input type="number" min={0} value={f.min} onChange={(e) => setF({ ...f, min: e.target.value })} /></Field>
          </div>
          {items.map((i, k) => (
            <div key={k} className="grid items-center gap-2 sm:grid-cols-[8rem_1fr_5rem_7rem_auto_auto]">
              <Select className="h-8" value={i.category} onChange={(e) => setItems(items.map((x, j) => (j === k ? { ...x, category: e.target.value as LineCategory } : x)))}>{CATEGORIES.map((c) => <option key={c}>{c}</option>)}</Select>
              <Input className="h-8" value={i.description} onChange={(e) => setItems(items.map((x, j) => (j === k ? { ...x, description: e.target.value } : x)))} required />
              <Input className="h-8" type="number" min={0} step="any" value={i.qty} onChange={(e) => setItems(items.map((x, j) => (j === k ? { ...x, qty: e.target.value } : x)))} />
              <Input className="h-8" type="number" min={0} step="0.01" value={i.unitPrice} onChange={(e) => setItems(items.map((x, j) => (j === k ? { ...x, unitPrice: e.target.value } : x)))} />
              <label className="flex items-center gap-1 text-xs"><input type="checkbox" checked={i.perGuest} onChange={(e) => setItems(items.map((x, j) => (j === k ? { ...x, perGuest: e.target.checked } : x)))} /> per guest</label>
              <Button type="button" size="sm" variant="ghost" onClick={() => setItems(items.filter((_, j) => j !== k))}><Trash2 /></Button>
            </div>
          ))}
          <div className="flex items-center justify-between text-sm">
            <Button type="button" size="sm" variant="outline" onClick={() => setItems([...items, { category: 'Other', description: '', qty: '1', unitPrice: '0', perGuest: false }])}><Plus /> Item</Button>
            <span>{money(perGuest)} per guest</span>
          </div>
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.active} onChange={(e) => setF({ ...f, active: e.target.checked })} /> Offered</label>
          <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
