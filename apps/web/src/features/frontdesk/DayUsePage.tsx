import { SetupLink } from '@/components/SetupLink'
import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Clock, DoorOpen, Pencil, Plus, TimerReset, Trash2 } from 'lucide-react'
import { del, get, post, put } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { cn, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Card, CardContent } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'

type Method = 'Cash' | 'MobileMoney' | 'Card' | 'BankTransfer'
interface Package { id: string; name: string; hours: number; price: number; roomTypeId?: string | null; roomTypeName?: string | null; isActive: boolean; sortOrder: number }
interface RoomOption { id: string; number: string; roomTypeId: string; roomTypeName: string; housekeeping: string; problem?: string | null }
interface Charge { id: string; description: string; hours: number; amount: number; method: Method; reference?: string | null; at: string }
interface DayUse { id: string; number: string; roomId: string; roomNumber: string; packageName: string; guestName: string; phone?: string | null; idNumber?: string | null; startedAt: string; dueAt: string
  endedAt?: string | null; endedByName?: string | null; total: number; soldByName: string; state: 'InUse' | 'Overdue' | 'Ended' | 'Voided'; minutesLeft: number; voidReason?: string | null; note?: string | null; charges: Charge[] }
interface Board { open: DayUse[]; today: DayUse[]; packages: Package[]; rooms: RoomOption[]; takenToday: number; soldToday: number; requireId: boolean }

const METHODS: [Method, string][] = [['Cash', 'Cash'], ['MobileMoney', 'Mobile money'], ['Card', 'Card'], ['BankTransfer', 'Bank transfer']]
const KEY = ['fd-day-use']
const time = (iso: string) => new Date(iso).toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' })
function span(minutes: number) {
  const m = Math.abs(minutes); const h = Math.floor(m / 60); const r = m % 60
  return h === 0 ? `${r} min` : r === 0 ? `${h} h` : `${h} h ${r} min`
}
const minutesLeft = (dueAt: string, now: number) => { const m = (new Date(dueAt).getTime() - now) / 60000; return m >= 0 ? Math.ceil(m) : Math.floor(m) }

/** Sprint 5.6: rooms sold by the hour. Paid when the guest goes in; the room is occupied until the stay is ended, then goes to housekeeping. */
export function DayUsePage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const canSell = has('frontdesk.checkin'); const canEnd = has('frontdesk.checkout'); const canVoid = has('frontdesk.folio.adjust'); const canSetUp = has('frontdesk.rates.manage')
  const q = useQuery({ queryKey: KEY, queryFn: () => get<Board>('/api/frontdesk/day-use'), refetchInterval: 60_000 })
  const all = useQuery({ queryKey: ['fd-day-use-packages'], enabled: canSetUp, queryFn: () => get<Package[]>('/api/frontdesk/day-use/packages') })
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => { const t = setInterval(() => setNow(Date.now()), 20_000); return () => clearInterval(t) }, [])
  const [selling, setSelling] = useState(false)
  const [extend, setExtend] = useState<DayUse | null>(null)
  const [voiding, setVoiding] = useState<DayUse | null>(null)
  const [pack, setPack] = useState<Partial<Package> | null>(null)
  const refresh = () => { qc.invalidateQueries({ queryKey: KEY }); qc.invalidateQueries({ queryKey: ['fd-day-use-packages'] }) }
  const end = useMutation({
    mutationFn: (s: DayUse) => post<DayUse>(`/api/frontdesk/day-use/${s.id}/end`),
    onSuccess: (s) => { toast.success(`Room ${s.roomNumber} is free and on the cleaning list`); refresh() },
    onError: (e) => toast.error(e.message),
  })
  const remove = useMutation({
    mutationFn: (p: Package) => del(`/api/frontdesk/day-use/packages/${p.id}`),
    onSuccess: () => { toast.success('Package removed'); refresh() },
    onError: (e) => toast.error(e.message),
  })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const b = q.data!
  const overdue = b.open.filter((s) => minutesLeft(s.dueAt, now) < 0).length
  const freeRooms = b.rooms.filter((r) => !r.problem)
  return (
    <>
      <PageHeader title="Day use" description="Rooms let for a few hours. The guest pays on the way in; end the stay when they leave so housekeeping can turn the room round."
        actions={canSell && b.packages.length > 0 && <Button onClick={() => setSelling(true)} disabled={freeRooms.length === 0}><Plus /> Start day use</Button>} />
      <div className="mb-6 grid grid-cols-2 gap-3 lg:grid-cols-4">
        <Tile label="In rooms now" value={String(b.open.length)} hint={overdue ? `${overdue} past their time` : 'All within their time'} alert={overdue > 0} />
        <Tile label="Rooms free" value={String(freeRooms.length)} hint="Clean and not reserved today" />
        <Tile label="Sold today" value={String(b.soldToday)} hint="Business day" />
        <Tile label="Taken today" value={formatMoney(b.takenToday)} hint="Taxes included" />
      </div>

      {b.packages.length === 0 && (
        <Card className="mb-6"><CardContent className="p-6 text-sm text-muted-foreground">
          {canSetUp ? 'Add what you sell first, for example "Short rest (3 hours)" at its price, taxes included.' : 'No day-use packages are set up yet. Ask a manager to add them.'}
        </CardContent></Card>
      )}

      {b.open.length > 0 && (
        <div className="mb-8 grid gap-3 md:grid-cols-2 xl:grid-cols-3">
          {b.open.map((s) => {
            const left = minutesLeft(s.dueAt, now); const late = left < 0; const soon = !late && left <= 15
            return (
              <Card key={s.id} className={cn(late && 'border-destructive', soon && 'border-warning')}>
                <CardContent className="p-4">
                  <div className="flex items-start justify-between gap-3">
                    <div className="min-w-0">
                      <div className="text-3xl font-bold leading-none tabular-nums">{s.roomNumber}</div>
                      <div className="mt-2 truncate font-medium">{s.guestName}</div>
                      <div className="truncate text-sm text-muted-foreground">{s.packageName}{s.charges.length > 1 && ` + ${s.charges.length - 1} extension${s.charges.length > 2 ? 's' : ''}`}</div>
                    </div>
                    <div className="shrink-0 whitespace-nowrap text-right">
                      <div className={cn('flex items-center justify-end gap-1.5 text-lg font-semibold tabular-nums', late ? 'text-destructive' : soon ? 'text-[#c96a12]' : '')}><Clock className="h-4 w-4" />{late ? `${span(left)} over` : `${span(left)} left`}</div>
                      <div className="text-sm text-muted-foreground">{time(s.startedAt)} to {time(s.dueAt)}</div>
                      <div className="mt-1 text-sm font-medium tabular-nums">{formatMoney(s.total)}</div>
                    </div>
                  </div>
                  {s.note && <div className="mt-2 text-sm text-muted-foreground">{s.note}</div>}
                  <div className="mt-3 flex flex-wrap gap-2">
                    {canEnd && <Button size="sm" loading={end.isPending && end.variables?.id === s.id} onClick={() => end.mutate(s)}><DoorOpen /> Guest has left</Button>}
                    {canSell && <Button size="sm" variant="outline" onClick={() => setExtend(s)}><TimerReset /> Extend</Button>}
                    {canVoid && <Button size="sm" variant="ghost" onClick={() => setVoiding(s)}>Cancel sale</Button>}
                  </div>
                </CardContent>
              </Card>
            )
          })}
        </div>
      )}
      {b.open.length === 0 && b.packages.length > 0 && <p className="mb-8 text-sm text-muted-foreground">No room is on day use right now.</p>}

      <div className="grid gap-6 lg:grid-cols-3">
        <div className="lg:col-span-2">
          <h2 className="mb-2 text-lg font-semibold">Finished today</h2>
          <div className="overflow-x-auto">
            <Table>
              <THead><TR><TH>No.</TH><TH>Room</TH><TH>Guest</TH><TH>Time</TH><TH className="text-right">Paid</TH><TH>Sold by</TH><TH /></TR></THead>
              <TBody>
                {b.today.length === 0 && <EmptyRow colSpan={7}>None yet.</EmptyRow>}
                {b.today.map((s) => (
                  <TR key={s.id} className={s.state === 'Voided' ? 'opacity-60' : ''}>
                    <TD className="font-mono text-xs">{s.number}</TD><TD className="font-medium">{s.roomNumber}</TD>
                    <TD className="whitespace-nowrap">{s.guestName}<div className="text-xs text-muted-foreground">{s.packageName}</div></TD>
                    <TD className="whitespace-nowrap">{time(s.startedAt)} to {s.endedAt ? time(s.endedAt) : '—'}</TD>
                    <TD className="text-right tabular-nums">{formatMoney(s.total)}<div className="text-xs text-muted-foreground">{[...new Set(s.charges.map((c) => METHODS.find(([m]) => m === c.method)?.[1] ?? c.method))].join(', ')}</div></TD>
                    <TD>{s.soldByName}</TD>
                    <TD>{s.state === 'Voided' ? <Badge variant="destructive" title={s.voidReason ?? ''}>Cancelled</Badge> : canVoid && <Button size="sm" variant="ghost" onClick={() => setVoiding(s)}>Cancel sale</Button>}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          </div>
        </div>
        {canSetUp && (
          <div>
            <div className="mb-2 flex items-center justify-between"><h2 className="text-lg font-semibold">Packages</h2><Button size="sm" variant="outline" onClick={() => setPack({ name: '', hours: 3, price: 0, roomTypeId: null, isActive: true, sortOrder: (all.data?.length ?? 0) * 10 })}><Plus /> Package</Button></div>
            <div className="divide-y rounded-lg border">
              {(all.data ?? []).length === 0 && <div className="px-3 py-4 text-sm text-muted-foreground">Nothing on sale yet.</div>}
              {(all.data ?? []).map((p) => (
                <div key={p.id} className="flex items-center justify-between gap-2 px-3 py-2">
                  <div className="min-w-0"><div className="truncate font-medium">{p.name} {!p.isActive && <Badge variant="secondary">Off</Badge>}</div>
                    <div className="text-xs text-muted-foreground">{p.hours} h · {formatMoney(p.price)} · {p.roomTypeName ?? 'any room'}</div></div>
                  <div className="flex shrink-0"><Button size="sm" variant="ghost" aria-label={`Edit ${p.name}`} onClick={() => setPack(p)}><Pencil /></Button>
                    <Button size="sm" variant="ghost" aria-label={`Remove ${p.name}`} loading={remove.isPending && remove.variables?.id === p.id} onClick={() => remove.mutate(p)}><Trash2 /></Button></div>
                </div>
              ))}
            </div>
          </div>
        )}
      </div>

      {selling && <StartDialog board={b} onClose={() => setSelling(false)} onDone={() => { setSelling(false); refresh() }} />}
      {extend && <ExtendDialog stay={extend} packages={b.packages} onClose={() => setExtend(null)} onDone={() => { setExtend(null); refresh() }} />}
      {voiding && <VoidDialog stay={voiding} onClose={() => setVoiding(null)} onDone={() => { setVoiding(null); refresh() }} />}
      {pack && <PackageDialog value={pack} onClose={() => setPack(null)} onDone={() => { setPack(null); refresh() }} />}
    </>
  )
}

function Tile({ label, value, hint, alert }: { label: string; value: string; hint: string; alert?: boolean }) {
  return <Card className={cn(alert && 'border-destructive')}><CardContent className="p-4"><div className="text-sm text-muted-foreground">{label}</div><div className="mt-1 text-2xl font-bold tabular-nums">{value}</div><div className={cn('mt-1 text-xs', alert ? 'text-destructive' : 'text-muted-foreground')}>{hint}</div></CardContent></Card>
}

function PayFields({ method, reference, onChange }: { method: Method; reference: string; onChange: (v: { method?: Method; reference?: string }) => void }) {
  return (
    <div className="grid gap-3 sm:grid-cols-2">
      <Field label="Paid by"><Select value={method} onChange={(e) => onChange({ method: e.target.value as Method })}>{METHODS.map(([v, l]) => <option key={v} value={v}>{l}</option>)}</Select></Field>
      <Field label="Reference" hint={method === 'Cash' ? 'Optional' : 'e.g. MoMo ID or slip number'}><Input maxLength={64} value={reference} onChange={(e) => onChange({ reference: e.target.value })} /></Field>
    </div>
  )
}

function StartDialog({ board, onClose, onDone }: { board: Board; onClose: () => void; onDone: () => void }) {
  const rooms = board.rooms
  const first = rooms.find((r) => !r.problem)
  const [f, setF] = useState({ id: uuid(), roomId: first?.id ?? '', packageId: '', guestName: '', phone: '', idNumber: '', method: 'Cash' as Method, reference: '', note: '' })
  const room = rooms.find((r) => r.id === f.roomId)
  const fits = board.packages.filter((p) => !p.roomTypeId || p.roomTypeId === room?.roomTypeId)
  const p = fits.find((x) => x.id === f.packageId) ?? fits[0]
  const [opened] = useState(() => Date.now())
  const until = p ? new Date(opened + p.hours * 3600_000).toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' }) : ''
  const save = useMutation({
    mutationFn: () => post<DayUse>('/api/frontdesk/day-use', { id: f.id, roomId: f.roomId, packageId: p?.id, guestName: f.guestName, phone: f.phone || null, idNumber: f.idNumber || null, method: f.method, reference: f.reference || null, note: f.note || null }),
    onSuccess: (s) => { toast.success(`${s.number}: room ${s.roomNumber} until ${time(s.dueAt)}`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Start day use" description="Take the money first; the time starts when you save.">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Room" action={<SetupLink to="/frontdesk/rooms" permission="frontdesk.rooms.manage" missing={rooms.length === 0}>{rooms.length === 0 ? 'Add rooms first' : 'Add a room'}</SetupLink>}>
              <Select required value={f.roomId} onChange={(e) => setF({ ...f, roomId: e.target.value, packageId: '' })}>
                {rooms.map((r) => <option key={r.id} value={r.id} disabled={!!r.problem}>{r.number} · {r.roomTypeName}{r.problem ? ` (${r.problem})` : ''}</option>)}
              </Select>
            </Field>
            <Field label="Package" hint={p ? `Until about ${until}` : undefined}>
              <Select required value={p?.id ?? ''} onChange={(e) => setF({ ...f, packageId: e.target.value })}>
                {fits.length === 0 && <option value="">Nothing sold for this room type</option>}
                {fits.map((x) => <option key={x.id} value={x.id}>{x.name} · {formatMoney(x.price)}</option>)}
              </Select>
            </Field>
          </div>
          <Field label="Guest's name"><Input required autoFocus maxLength={128} value={f.guestName} onChange={(e) => setF({ ...f, guestName: e.target.value })} /></Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="ID number" hint={board.requireId ? 'Ghana Card or passport' : 'Optional'}><Input required={board.requireId} maxLength={64} value={f.idNumber} onChange={(e) => setF({ ...f, idNumber: e.target.value })} /></Field>
            <Field label="Phone" hint="Optional"><Input inputMode="tel" maxLength={32} value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} /></Field>
          </div>
          <PayFields method={f.method} reference={f.reference} onChange={(v) => setF({ ...f, ...v })} />
          <Field label="Note" hint="Optional"><Input maxLength={256} value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} /></Field>
          <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Cancel</Button><Button type="submit" loading={save.isPending} disabled={!p || !f.roomId}>Take {p ? formatMoney(p.price) : ''} and start</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function ExtendDialog({ stay, packages, onClose, onDone }: { stay: DayUse; packages: Package[]; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ id: uuid(), packageId: [...packages].sort((a, b) => a.hours - b.hours)[0]?.id ?? '', method: 'Cash' as Method, reference: '' })
  const p = packages.find((x) => x.id === f.packageId)
  const save = useMutation({
    mutationFn: () => post<DayUse>(`/api/frontdesk/day-use/${stay.id}/extend`, { id: f.id, packageId: f.packageId, method: f.method, reference: f.reference || null }),
    onSuccess: (s) => { toast.success(`Room ${s.roomNumber} now until ${time(s.dueAt)}`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Extend room ${stay.roomNumber}`} description={`${stay.guestName}, paid until ${time(stay.dueAt)}. More time runs from then, or from now if that has passed.`}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="Add"><Select required value={f.packageId} onChange={(e) => setF({ ...f, packageId: e.target.value })}>{packages.map((x) => <option key={x.id} value={x.id}>{x.name} · {formatMoney(x.price)}</option>)}</Select></Field>
          <PayFields method={f.method} reference={f.reference} onChange={(v) => setF({ ...f, ...v })} />
          <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Cancel</Button><Button type="submit" loading={save.isPending} disabled={!p}>Take {p ? formatMoney(p.price) : ''} and extend</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function VoidDialog({ stay, onClose, onDone }: { stay: DayUse; onClose: () => void; onDone: () => void }) {
  const [reason, setReason] = useState('')
  const save = useMutation({
    mutationFn: () => post<DayUse>(`/api/frontdesk/day-use/${stay.id}/void`, { reason }),
    onSuccess: () => { toast.success(`${stay.number} cancelled; give back ${formatMoney(stay.total)}`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Cancel ${stay.number}`} description={`Room ${stay.roomNumber}, ${stay.guestName}. The sale leaves today's takings, so give the guest back ${formatMoney(stay.total)}.`}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="Why"><Input required autoFocus maxLength={256} value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
          <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Keep the sale</Button><Button type="submit" variant="destructive" loading={save.isPending}>Cancel sale</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function PackageDialog({ value, onClose, onDone }: { value: Partial<Package>; onClose: () => void; onDone: () => void }) {
  const types = useQuery({ queryKey: ['fd-room-types-min'], queryFn: () => get<{ id: string; name: string }[]>('/api/frontdesk/room-types') })
  const [f, setF] = useState({ name: value.name ?? '', hours: String(value.hours ?? 3), price: value.price ? String(value.price) : '', roomTypeId: value.roomTypeId ?? '', isActive: value.isActive ?? true, sortOrder: value.sortOrder ?? 0 })
  const save = useMutation({
    mutationFn: () => { const body = { name: f.name, hours: Number(f.hours) || 0, price: Number(f.price) || 0, roomTypeId: f.roomTypeId || null, isActive: f.isActive, sortOrder: f.sortOrder }
      return value.id ? put(`/api/frontdesk/day-use/packages/${value.id}`, body) : post('/api/frontdesk/day-use/packages', body) },
    onSuccess: () => { toast.success('Package saved'); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={value.id ? `Edit ${value.name}` : 'New day-use package'} description="A number of hours at one price, taxes included.">
        <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="Name"><Input required autoFocus maxLength={64} placeholder="Short rest (3 hours)" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Hours" hint="1 to 23"><Input required inputMode="numeric" value={f.hours} onChange={(e) => setF({ ...f, hours: e.target.value.replace(/\D/g, '') })} /></Field>
            <Field label="Price" hint="Taxes included"><Input required inputMode="decimal" value={f.price} onChange={(e) => setF({ ...f, price: e.target.value })} /></Field>
          </div>
          <Field label="Sold for" action={<SetupLink to="/frontdesk/room-types">Add a room type</SetupLink>}><Select value={f.roomTypeId} onChange={(e) => setF({ ...f, roomTypeId: e.target.value })}><option value="">Any room</option>{(types.data ?? []).map((t) => <option key={t.id} value={t.id}>{t.name} only</option>)}</Select></Field>
          <SwitchField label="On sale" checked={f.isActive} onCheckedChange={(v) => setF({ ...f, isActive: v })} />
          <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Cancel</Button><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
