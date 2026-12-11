import { SetupLink } from '@/components/SetupLink'
import { PhotosField } from '@/features/online/shared'
import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Pencil, Ban, Trash2, Sparkles } from 'lucide-react'
import { del, get, post, put } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { SwitchField } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { useCorporates, useRatePlans, useRooms, useRoomTypes, useGuestSearch } from './hooks'
import { ID_TYPES, fmtDay, todayIso, addDays, type BlockKind, type Corporate, type Guest, type HousekeepingStatus, type RatePlan, type RatePlanKind, type RateSeason, type Room, type RoomBlock, type RoomType } from './types'
import { CustomFieldsPanel } from '@/features/automation/FieldsPage'
import { RemoveButton } from '@/components/RemoveButton'

const amt = (v: number) => v.toLocaleString('en-GH', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
const num = (v: string) => (v === '' ? 0 : Number(v))
const optNum = (v: string) => (v === '' ? null : Number(v))

// ===================== Room types =====================
type RoomTypeForm = Omit<RoomType, 'id' | 'roomCount' | 'amenities' | 'photos'> & { amenities: string; photos: string[] }
export function RoomTypesPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('frontdesk.rooms.manage'))
  const types = useRoomTypes()
  const [edit, setEdit] = useState<{ id?: string; form: RoomTypeForm } | null>(null)
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: RoomTypeForm }) => {
      const body = { ...form, amenities: form.amenities.split(',').map((a) => a.trim()).filter(Boolean) }
      return id ? put<RoomType>(`/api/frontdesk/room-types/${id}`, body) : post<RoomType>('/api/frontdesk/room-types', body)
    },
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['fd-room-types'] }); setEdit(null); toast.success('Room type saved') },
  })
  const blank: RoomTypeForm = { code: '', name: '', description: '', bedType: 'Double', baseOccupancy: 2, maxAdults: 2, maxChildren: 1, maxOccupancy: 3, amenities: 'Air conditioning, Wi-Fi, TV', photos: [], sortOrder: 0, isActive: true }
  if (types.isLoading) return <Loading />
  if (types.error) return <ErrorBox error={types.error} />
  return (
    <>
      <PageHeader title="Room types" description="What you sell: availability and rates are per room type." actions={can && <Button onClick={() => setEdit({ form: blank })}><Plus /> Room type</Button>} />
      <Table>
        <THead><TR><TH>Code</TH><TH>Name</TH><TH>Bed</TH><TH className="text-right">Included</TH><TH className="text-right">Max (A / C / total)</TH><TH className="text-right">Rooms</TH><TH>Amenities</TH><TH /></TR></THead>
        <TBody>
          {types.data?.map((t) => (
            <TR key={t.id} className={t.isActive ? '' : 'opacity-60'}>
              <TD className="font-mono text-xs">{t.code}</TD><TD className="font-medium">{t.name}{!t.isActive && <Badge variant="secondary" className="ml-2">inactive</Badge>}</TD><TD>{t.bedType ?? '—'}</TD>
              <TD className="text-right">{t.baseOccupancy}</TD><TD className="text-right">{t.maxAdults} / {t.maxChildren} / {t.maxOccupancy}</TD><TD className="text-right">{t.roomCount}</TD>
              <TD className="max-w-xs truncate text-muted-foreground">{t.amenities.join(', ')}</TD>
              <TD className="text-right">{can && <Button variant="ghost" size="sm" onClick={() => setEdit({ id: t.id, form: { ...t, amenities: t.amenities.join(', '), photos: t.photos ?? [] } })}><Pencil /></Button>}</TD>
            </TR>
          ))}
          {types.data?.length === 0 && <EmptyRow colSpan={8}>No room types yet. Add Standard, Deluxe, Suite…</EmptyRow>}
        </TBody>
      </Table>
      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? `Edit ${edit.form.name}` : 'New room type'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <div className="grid grid-cols-[120px_1fr] gap-3">
                <Field label="Code"><Input placeholder="Automatic" value={edit.form.code} maxLength={16} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, code: e.target.value.toUpperCase() } })} /></Field>
                <Field label="Name"><Input value={edit.form.name} required onChange={(e) => setEdit({ ...edit, form: { ...edit.form, name: e.target.value } })} /></Field>
              </div>
              <div className="grid grid-cols-2 gap-3">
                <Field label="Bed type"><Input value={edit.form.bedType ?? ''} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, bedType: e.target.value } })} /></Field>
                <Field label="Guests included in the rate"><Input type="number" min={1} value={edit.form.baseOccupancy} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, baseOccupancy: num(e.target.value) } })} /></Field>
              </div>
              <div className="grid grid-cols-3 gap-3">
                <Field label="Max adults"><Input type="number" min={1} value={edit.form.maxAdults} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, maxAdults: num(e.target.value) } })} /></Field>
                <Field label="Max children"><Input type="number" min={0} value={edit.form.maxChildren} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, maxChildren: num(e.target.value) } })} /></Field>
                <Field label="Max guests"><Input type="number" min={1} value={edit.form.maxOccupancy} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, maxOccupancy: num(e.target.value) } })} /></Field>
              </div>
              <Field label="Amenities" hint="Comma-separated"><Input value={edit.form.amenities} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, amenities: e.target.value } })} /></Field>
              <Field label="Description" hint="Shown to guests on the booking site."><Textarea rows={2} value={edit.form.description ?? ''} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, description: e.target.value } })} /></Field>
              <Field label="Photos for the booking site" hint="Up to 8; the first is the cover."><PhotosField value={edit.form.photos} onChange={(photos) => setEdit({ ...edit, form: { ...edit.form, photos } })} /></Field>
              <div className="grid grid-cols-2 items-end gap-3">
                <Field label="Sort order"><Input type="number" value={edit.form.sortOrder} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, sortOrder: num(e.target.value) } })} /></Field>
                <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, isActive: v } })} />
              </div>
              {save.error && <ErrorBox error={save.error} />}
              <DialogFooter>{edit.id && can && <RemoveButton kind="room-type" id={edit.id} name={edit.form.name} invalidate={[['fd-room-types'], ['fd-rooms']]} onDone={() => setEdit(null)} />}<Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}

// ===================== Rooms =====================
type RoomForm = { number: string; roomTypeId: string; floor: number; building: string; features: string; isActive: boolean; sortOrder: number; notes: string }
const HK_VARIANT: Record<HousekeepingStatus, 'success' | 'warning' | 'accent'> = { Clean: 'success', Dirty: 'warning', Inspected: 'accent' }

export function RoomsPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('frontdesk.rooms.manage'))
  const types = useRoomTypes()
  const rooms = useRooms()
  const [typeFilter, setTypeFilter] = useState('')
  const [edit, setEdit] = useState<{ id?: string; form: RoomForm } | null>(null)
  const [bulk, setBulk] = useState<{ roomTypeId: string; floor: number; from: number; to: number; prefix: string } | null>(null)
  const [blocksFor, setBlocksFor] = useState<Room | null>(null)
  const refresh = () => { qc.invalidateQueries({ queryKey: ['fd-rooms'] }); qc.invalidateQueries({ queryKey: ['fd-room-types'] }); qc.invalidateQueries({ queryKey: ['fd-calendar'] }) }
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: RoomForm }) => (id ? put(`/api/frontdesk/rooms/${id}`, form) : post('/api/frontdesk/rooms', form)),
    onSuccess: () => { refresh(); setEdit(null); toast.success('Room saved') },
  })
  const addBulk = useMutation({
    mutationFn: () => post<{ added: number }>('/api/frontdesk/rooms/bulk', bulk),
    onSuccess: (r) => { refresh(); setBulk(null); toast.success(`${r.added} room${r.added === 1 ? '' : 's'} added`) },
  })
  const hk = useMutation({
    mutationFn: ({ id, status }: { id: string; status: HousekeepingStatus }) => put(`/api/frontdesk/rooms/${id}/housekeeping`, { status }),
    onSuccess: refresh, onError: (e) => toast.error(e.message),
  })
  const list = (rooms.data ?? []).filter((r) => !typeFilter || r.roomTypeId === typeFilter)
  if (rooms.isLoading || types.isLoading) return <Loading />
  if (rooms.error) return <ErrorBox error={rooms.error} />
  const firstType = types.data?.[0]?.id ?? ''
  return (
    <>
      <PageHeader title="Rooms" description="Physical rooms, their housekeeping state and out-of-order periods."
        actions={can && <>
          <Button variant="outline" onClick={() => setBulk({ roomTypeId: firstType, floor: 1, from: 101, to: 110, prefix: '' })} disabled={!firstType}><Plus /> Add a range</Button>
          <Button onClick={() => setEdit({ form: { number: '', roomTypeId: firstType, floor: 1, building: '', features: '', isActive: true, sortOrder: 0, notes: '' } })} disabled={!firstType}><Plus /> Room</Button>
        </>} />
      {!firstType && <p className="mb-3 text-sm text-muted-foreground">Create a room type first.</p>}
      <div className="mb-3 flex gap-2">
        <Select className="h-9 w-56" value={typeFilter} onChange={(e) => setTypeFilter(e.target.value)}><option value="">All room types</option>{types.data?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</Select>
        <span className="self-center text-sm text-muted-foreground">{list.filter((r) => r.isActive).length} active rooms</span>
      </div>
      <Table>
        <THead><TR><TH>Room</TH><TH>Type</TH><TH>Floor</TH><TH>Housekeeping</TH><TH>Today</TH><TH>Features</TH><TH /></TR></THead>
        <TBody>
          {list.map((r) => (
            <TR key={r.id} className={r.isActive ? '' : 'opacity-60'}>
              <TD className="font-semibold">{r.number}</TD><TD>{r.roomTypeName}</TD><TD>{r.floor}{r.building ? ` · ${r.building}` : ''}</TD>
              <TD>
                {can ? (
                  <Select className="h-8 w-32" value={r.housekeeping} onChange={(e) => hk.mutate({ id: r.id, status: e.target.value as HousekeepingStatus })}>
                    {(['Clean', 'Dirty', 'Inspected'] as HousekeepingStatus[]).map((s) => <option key={s}>{s}</option>)}
                  </Select>
                ) : <Badge variant={HK_VARIANT[r.housekeeping]}>{r.housekeeping}</Badge>}
              </TD>
              <TD>{r.currentBlock ? <Badge variant="destructive" title={r.currentBlock.reason}>{r.currentBlock.kind === 'OutOfOrder' ? 'Out of order' : 'Out of service'} to {fmtDay(r.currentBlock.to)}</Badge> : r.isOccupied ? <Badge variant="accent">Occupied</Badge> : !r.isActive ? <Badge variant="secondary">Inactive</Badge> : <Badge variant="success">Available</Badge>}</TD>
              <TD className="max-w-xs truncate text-muted-foreground">{r.features}</TD>
              <TD className="whitespace-nowrap text-right">
                <Button variant="ghost" size="sm" title="Out of order / blocks" onClick={() => setBlocksFor(r)}><Ban /></Button>
                {can && <Button variant="ghost" size="sm" onClick={() => setEdit({ id: r.id, form: { number: r.number, roomTypeId: r.roomTypeId, floor: r.floor, building: r.building ?? '', features: r.features ?? '', isActive: r.isActive, sortOrder: r.sortOrder, notes: r.notes ?? '' } })}><Pencil /></Button>}
              </TD>
            </TR>
          ))}
          {list.length === 0 && <EmptyRow colSpan={7}>No rooms yet.</EmptyRow>}
        </TBody>
      </Table>

      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? `Room ${edit.form.number}` : 'New room'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <div className="grid grid-cols-3 gap-3">
                <Field label="Number"><Input placeholder="Automatic (next on the floor)" value={edit.form.number} maxLength={16} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, number: e.target.value.toUpperCase() } })} /></Field>
                <Field label="Floor"><Input type="number" value={edit.form.floor} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, floor: num(e.target.value) } })} /></Field>
                <Field label="Building / wing"><Input value={edit.form.building} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, building: e.target.value } })} /></Field>
              </div>
              <Field label="Room type" action={<SetupLink to="/frontdesk/room-types" missing={types.data?.length === 0}>{types.data?.length === 0 ? 'Add a room type first' : 'Add a room type'}</SetupLink>}><Select value={edit.form.roomTypeId} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, roomTypeId: e.target.value } })}>{types.data?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</Select></Field>
              <Field label="Features" hint="e.g. pool view, connecting, wheelchair accessible"><Input value={edit.form.features} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, features: e.target.value } })} /></Field>
              <Field label="Notes"><Textarea rows={2} value={edit.form.notes} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, notes: e.target.value } })} /></Field>
              <SwitchField label="Active (can be sold)" checked={edit.form.isActive} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, isActive: v } })} />
              {edit.id && <CustomFieldsPanel entity="room" recordId={edit.id} />}
              {save.error && <ErrorBox error={save.error} />}
              <DialogFooter>{edit.id && can && <RemoveButton kind="room" id={edit.id} name={`Room ${edit.form.number}`} invalidate={[['fd-rooms'], ['fd-room-types'], ['fd-calendar']]} onDone={() => setEdit(null)} />}<Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>

      <Dialog open={!!bulk} onOpenChange={(o) => !o && setBulk(null)}>
        {bulk && (
          <DialogContent title="Add a range of rooms" description="Creates every number in the range; numbers that exist are skipped.">
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); addBulk.mutate() }}>
              <Field label="Room type" action={<SetupLink to="/frontdesk/room-types" missing={types.data?.length === 0}>{types.data?.length === 0 ? 'Add a room type first' : 'Add a room type'}</SetupLink>}><Select value={bulk.roomTypeId} onChange={(e) => setBulk({ ...bulk, roomTypeId: e.target.value })}>{types.data?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</Select></Field>
              <div className="grid grid-cols-4 gap-3">
                <Field label="Prefix"><Input value={bulk.prefix} placeholder="e.g. A" onChange={(e) => setBulk({ ...bulk, prefix: e.target.value })} /></Field>
                <Field label="From"><Input type="number" value={bulk.from} onChange={(e) => setBulk({ ...bulk, from: num(e.target.value) })} /></Field>
                <Field label="To"><Input type="number" value={bulk.to} onChange={(e) => setBulk({ ...bulk, to: num(e.target.value) })} /></Field>
                <Field label="Floor"><Input type="number" value={bulk.floor} onChange={(e) => setBulk({ ...bulk, floor: num(e.target.value) })} /></Field>
              </div>
              <p className="text-sm text-muted-foreground">Creates rooms {bulk.prefix}{bulk.from} to {bulk.prefix}{bulk.to} ({Math.max(0, bulk.to - bulk.from + 1)} rooms).</p>
              {addBulk.error && <ErrorBox error={addBulk.error} />}
              <DialogFooter><Button type="submit" loading={addBulk.isPending}>Add rooms</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
      <BlocksDialog room={blocksFor} canManage={can} onClose={() => setBlocksFor(null)} onChanged={refresh} />
    </>
  )
}

function BlocksDialog({ room, canManage, onClose, onChanged }: { room: Room | null; canManage: boolean; onClose: () => void; onChanged: () => void }) {
  const blocks = useQuery({ queryKey: ['fd-blocks', room?.id], enabled: !!room, queryFn: () => get<RoomBlock[]>(`/api/frontdesk/rooms/${room!.id}/blocks`) })
  const [form, setForm] = useState({ kind: 'OutOfOrder' as BlockKind, from: todayIso(), to: addDays(todayIso(), 1), reason: '' })
  const add = useMutation({
    mutationFn: () => post(`/api/frontdesk/rooms/${room!.id}/blocks`, form),
    onSuccess: () => { void blocks.refetch(); onChanged(); setForm({ ...form, reason: '' }); toast.success('Room blocked') },
  })
  const remove = useMutation({ mutationFn: (id: string) => del(`/api/frontdesk/blocks/${id}`), onSuccess: () => { void blocks.refetch(); onChanged() } })
  if (!room) return null
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Room ${room.number}: out of order / out of service`} description="A blocked room cannot be sold or assigned on those nights.">
        <div className="space-y-2">
          {blocks.data?.map((b) => (
            <div key={b.id} className="flex items-center justify-between gap-2 rounded-lg border p-2 text-sm">
              <div><b>{b.kind === 'OutOfOrder' ? 'Out of order' : 'Out of service'}</b> · {fmtDay(b.from)} – {fmtDay(b.to)} <span className="text-muted-foreground">(back {fmtDay(b.to, { weekday: 'short', day: 'numeric', month: 'short' })})</span><div className="text-muted-foreground">{b.reason}</div></div>
              {canManage && <Button variant="ghost" size="sm" onClick={() => remove.mutate(b.id)} title="Remove"><Trash2 /></Button>}
            </div>
          ))}
          {blocks.data?.length === 0 && <p className="text-sm text-muted-foreground">No current or future blocks.</p>}
        </div>
        {canManage && (
          <form className="space-y-3 border-t pt-3" onSubmit={(e) => { e.preventDefault(); add.mutate() }}>
            <div className="grid grid-cols-3 gap-2">
              <Field label="Kind"><Select value={form.kind} onChange={(e) => setForm({ ...form, kind: e.target.value as BlockKind })}><option value="OutOfOrder">Out of order</option><option value="OutOfService">Out of service</option></Select></Field>
              <Field label="From"><Input type="date" value={form.from} onChange={(e) => setForm({ ...form, from: e.target.value })} /></Field>
              <Field label="Back in use"><Input type="date" value={form.to} min={addDays(form.from, 1)} onChange={(e) => setForm({ ...form, to: e.target.value })} /></Field>
            </div>
            <Field label="Reason"><Input value={form.reason} required placeholder="e.g. AC repair, deep cleaning, staff use" onChange={(e) => setForm({ ...form, reason: e.target.value })} /></Field>
            {add.error && <ErrorBox error={add.error} />}
            <DialogFooter><Button type="submit" variant="destructive" loading={add.isPending}><Ban /> Block room</Button></DialogFooter>
          </form>
        )}
      </DialogContent>
    </Dialog>
  )
}

// ===================== Rate plans =====================
type PlanForm = Omit<RatePlan, 'id'>
const KINDS: RatePlanKind[] = ['Rack', 'Package', 'Corporate', 'Promotional', 'Group']

export function RatePlansPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('frontdesk.rates.manage'))
  const plans = useRatePlans()
  const types = useRoomTypes()
  const corporates = useCorporates()
  const [edit, setEdit] = useState<{ id?: string; form: PlanForm } | null>(null)
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: PlanForm }) => (id ? put(`/api/frontdesk/rate-plans/${id}`, form) : post('/api/frontdesk/rate-plans', form)),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['fd-rate-plans'] }); setEdit(null); toast.success('Rate plan saved') },
  })
  const typeName = (id?: string | null) => types.data?.find((t) => t.id === id)?.name ?? 'All room types'
  const blank = (): PlanForm => ({ code: '', name: '', kind: 'Rack', description: '', pricesIncludeTax: true, includesBreakfast: false, corporateAccountId: null, minNights: 1, validFrom: null, validTo: null,
    depositPercent: 50, freeCancellationHours: 48, cancellationFeePercent: 100, noShowNights: 1, isActive: true, sortOrder: 0,
    prices: (types.data ?? []).filter((t) => t.isActive).map((t) => ({ roomTypeId: t.id, rate: 0, weekendRate: null, extraAdult: 0, extraChild: 0 })), seasons: [] })
  if (plans.isLoading || types.isLoading) return <Loading />
  if (plans.error) return <ErrorBox error={plans.error} />

  const setPrice = (i: number, patch: Partial<PlanForm['prices'][number]>) => edit && setEdit({ ...edit, form: { ...edit.form, prices: edit.form.prices.map((p, j) => (j === i ? { ...p, ...patch } : p)) } })
  const setSeason = (i: number, patch: Partial<RateSeason>) => edit && setEdit({ ...edit, form: { ...edit.form, seasons: edit.form.seasons.map((s, j) => (j === i ? { ...s, ...patch } : s)) } })
  return (
    <>
      <PageHeader title="Rate plans" description="Prices per room type with weekend rates, seasons, extra-guest supplements, deposit and cancellation rules. Weekend nights are set in Settings (frontdesk.weekend_days)."
        actions={can && (types.data?.length === 0
          ? <SetupLink to="/frontdesk/room-types" missing>Add a room type first</SetupLink>
          : <Button onClick={() => setEdit({ form: blank() })} disabled={!types.data?.length}><Plus /> Rate plan</Button>)} />
      <div className="grid gap-4 lg:grid-cols-2">
        {plans.data?.map((p) => (
          <div key={p.id} className={`rounded-xl border bg-card p-4 ${p.isActive ? '' : 'opacity-60'}`}>
            <div className="flex items-start justify-between gap-2">
              <div>
                <div className="font-semibold">{p.name} <span className="font-mono text-xs text-muted-foreground">{p.code}</span></div>
                <div className="mt-1 flex flex-wrap gap-1"><Badge variant="secondary">{p.kind}</Badge>{p.includesBreakfast && <Badge variant="accent">Breakfast</Badge>}{p.isOnline && <Badge variant="success">Sold online</Badge>}<Badge variant="outline">{p.pricesIncludeTax ? 'Tax included' : 'Plus tax'}</Badge>{!p.isActive && <Badge variant="secondary">inactive</Badge>}</div>
              </div>
              {can && <Button variant="ghost" size="sm" onClick={() => setEdit({ id: p.id, form: { ...p, prices: [...p.prices, ...(types.data ?? []).filter((t) => t.isActive && !p.prices.some((x) => x.roomTypeId === t.id)).map((t) => ({ roomTypeId: t.id, rate: 0, weekendRate: null, extraAdult: 0, extraChild: 0 }))] } })}><Pencil /></Button>}
            </div>
            <div className="mt-3 overflow-x-auto">
              <Table>
                <THead><TR><TH>Room type (GH₵)</TH><TH className="text-right">Night</TH><TH className="text-right">Weekend</TH><TH className="text-right">+Adult</TH><TH className="text-right">+Child</TH></TR></THead>
                <TBody>{p.prices.map((x) => <TR key={x.roomTypeId}><TD>{typeName(x.roomTypeId)}</TD><TD className="text-right tabular-nums">{amt(x.rate)}</TD><TD className="text-right tabular-nums">{x.weekendRate != null ? amt(x.weekendRate) : '—'}</TD><TD className="text-right tabular-nums">{amt(x.extraAdult)}</TD><TD className="text-right tabular-nums">{amt(x.extraChild)}</TD></TR>)}</TBody>
              </Table>
            </div>
            <div className="mt-3 space-y-1 text-sm text-muted-foreground">
              <div>Deposit {p.depositPercent}% · free cancellation until {p.freeCancellationHours} h before check-in, then {p.cancellationFeePercent}% of the first night · no-show {p.noShowNights} night{p.noShowNights === 1 ? '' : 's'} · min {p.minNights} night{p.minNights === 1 ? '' : 's'}</div>
              {p.seasons.map((s) => <div key={s.id}>{s.name}: {fmtDay(s.from)} – {fmtDay(s.to)} · {s.fixedRate != null ? `${formatMoney(s.fixedRate)} (${typeName(s.roomTypeId)})` : `${s.adjustPercent > 0 ? '+' : ''}${s.adjustPercent}% ${s.roomTypeId ? `(${typeName(s.roomTypeId)})` : ''}`}</div>)}
            </div>
          </div>
        ))}
        {plans.data?.length === 0 && <p className="text-sm text-muted-foreground">No rate plans yet. Start with a rack rate.</p>}
      </div>

      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? `Edit ${edit.form.name}` : 'New rate plan'} className="max-w-3xl">
            <form data-draft className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate({ ...edit, form: { ...edit.form, prices: edit.form.prices.filter((p) => p.rate > 0) } }) }}>
              <div className="grid grid-cols-[110px_1fr_160px] gap-3">
                <Field label="Code"><Input placeholder="Automatic" value={edit.form.code} maxLength={16} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, code: e.target.value.toUpperCase() } })} /></Field>
                <Field label="Name"><Input value={edit.form.name} required onChange={(e) => setEdit({ ...edit, form: { ...edit.form, name: e.target.value } })} /></Field>
                <Field label="Kind"><Select value={edit.form.kind} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, kind: e.target.value as RatePlanKind } })}>{KINDS.map((k) => <option key={k}>{k}</option>)}</Select></Field>
              </div>
              {edit.form.kind === 'Corporate' && (
                <Field label="Corporate account" action={<SetupLink to="/frontdesk/corporates">Add an account</SetupLink>}><Select value={edit.form.corporateAccountId ?? ''} required onChange={(e) => setEdit({ ...edit, form: { ...edit.form, corporateAccountId: e.target.value || null } })}><option value="">Choose…</option>{corporates.data?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</Select></Field>
              )}
              <div>
                <div className="mb-1 text-sm font-medium">Prices per night (GH₵) <span className="font-normal text-muted-foreground">— leave a room type at 0 to not sell it on this plan</span></div>
                <Table>
                  <THead><TR><TH>Room type</TH><TH>Night</TH><TH>Weekend</TH><TH>Extra adult</TH><TH>Extra child</TH></TR></THead>
                  <TBody>
                    {edit.form.prices.map((p, i) => (
                      <TR key={p.roomTypeId}>
                        <TD className="whitespace-nowrap">{typeName(p.roomTypeId)}</TD>
                        <TD><Input type="number" min={0} step="0.01" className="h-8 w-24" value={p.rate || ''} onChange={(e) => setPrice(i, { rate: num(e.target.value) })} /></TD>
                        <TD><Input type="number" min={0} step="0.01" className="h-8 w-24" placeholder="same" value={p.weekendRate ?? ''} onChange={(e) => setPrice(i, { weekendRate: optNum(e.target.value) })} /></TD>
                        <TD><Input type="number" min={0} step="0.01" className="h-8 w-24" value={p.extraAdult || ''} onChange={(e) => setPrice(i, { extraAdult: num(e.target.value) })} /></TD>
                        <TD><Input type="number" min={0} step="0.01" className="h-8 w-24" value={p.extraChild || ''} onChange={(e) => setPrice(i, { extraChild: num(e.target.value) })} /></TD>
                      </TR>
                    ))}
                  </TBody>
                </Table>
              </div>
              <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
                <Field label="Deposit %"><Input type="number" min={0} max={100} value={edit.form.depositPercent} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, depositPercent: num(e.target.value) } })} /></Field>
                <Field label="Free cancel (hours before)"><Input type="number" min={0} value={edit.form.freeCancellationHours} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, freeCancellationHours: num(e.target.value) } })} /></Field>
                <Field label="Late cancel fee % of 1st night"><Input type="number" min={0} max={100} value={edit.form.cancellationFeePercent} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, cancellationFeePercent: num(e.target.value) } })} /></Field>
                <Field label="No-show nights charged"><Input type="number" min={0} value={edit.form.noShowNights} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, noShowNights: num(e.target.value) } })} /></Field>
                <Field label="Minimum nights"><Input type="number" min={1} value={edit.form.minNights} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, minNights: num(e.target.value) } })} /></Field>
                <Field label="Bookable from"><Input type="date" value={edit.form.validFrom ?? ''} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, validFrom: e.target.value || null } })} /></Field>
                <Field label="Bookable until"><Input type="date" value={edit.form.validTo ?? ''} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, validTo: e.target.value || null } })} /></Field>
                <Field label="Sort order"><Input type="number" value={edit.form.sortOrder} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, sortOrder: num(e.target.value) } })} /></Field>
              </div>
              <div className="grid gap-2 sm:grid-cols-3">
                <SwitchField label="Prices include tax" checked={edit.form.pricesIncludeTax} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, pricesIncludeTax: v } })} />
                <SwitchField label="Breakfast included" checked={edit.form.includesBreakfast} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, includesBreakfast: v } })} />
                <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, isActive: v } })} />
                {edit.form.kind !== 'Corporate' && <SwitchField label="Sell online" hint="On the booking site and to channel managers" checked={!!edit.form.isOnline} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, isOnline: v } })} />}
              </div>
              <div>
                <div className="mb-1 flex items-center justify-between text-sm font-medium">Seasons <Button type="button" size="sm" variant="outline" onClick={() => setEdit({ ...edit, form: { ...edit.form, seasons: [...edit.form.seasons, { name: '', from: todayIso(), to: addDays(todayIso(), 30), roomTypeId: null, adjustPercent: 10, fixedRate: null }] } })}><Plus /> Season</Button></div>
                {edit.form.seasons.map((s, i) => (
                  <div key={s.id ?? i} className="mb-2 grid grid-cols-2 items-end gap-2 rounded-lg border p-2 sm:grid-cols-[1fr_130px_130px_150px_90px_100px_auto]">
                    <Field label="Name"><Input className="h-8" value={s.name} required onChange={(e) => setSeason(i, { name: e.target.value })} /></Field>
                    <Field label="From"><Input className="h-8" type="date" value={s.from} onChange={(e) => setSeason(i, { from: e.target.value })} /></Field>
                    <Field label="To (incl.)"><Input className="h-8" type="date" value={s.to} onChange={(e) => setSeason(i, { to: e.target.value })} /></Field>
                    <Field label="Room type"><Select className="h-8" value={s.roomTypeId ?? ''} onChange={(e) => setSeason(i, { roomTypeId: e.target.value || null, fixedRate: e.target.value ? s.fixedRate : null })}><option value="">All</option>{types.data?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</Select></Field>
                    <Field label="Change %"><Input className="h-8" type="number" value={s.adjustPercent} onChange={(e) => setSeason(i, { adjustPercent: num(e.target.value) })} /></Field>
                    <Field label="or fixed rate"><Input className="h-8" type="number" disabled={!s.roomTypeId} value={s.fixedRate ?? ''} onChange={(e) => setSeason(i, { fixedRate: optNum(e.target.value) })} /></Field>
                    <Button type="button" variant="ghost" size="sm" onClick={() => setEdit({ ...edit, form: { ...edit.form, seasons: edit.form.seasons.filter((_, j) => j !== i) } })}><Trash2 /></Button>
                  </div>
                ))}
              </div>
              {save.error && <ErrorBox error={save.error} />}
              <DialogFooter><Button type="submit" loading={save.isPending}>Save rate plan</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}

// ===================== Corporate accounts =====================
type CorpForm = Omit<Corporate, 'id'>
export function CorporatesPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('frontdesk.reservations.manage'))
  const corps = useCorporates()
  const plans = useRatePlans()
  const [edit, setEdit] = useState<{ id?: string; form: CorpForm } | null>(null)
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: CorpForm }) => (id ? put(`/api/frontdesk/corporates/${id}`, form) : post('/api/frontdesk/corporates', form)),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['fd-corporates'] }); setEdit(null); toast.success('Account saved') },
  })
  if (corps.isLoading) return <Loading />
  if (corps.error) return <ErrorBox error={corps.error} />
  const f = edit?.form
  const set = (patch: Partial<CorpForm>) => edit && setEdit({ ...edit, form: { ...edit.form, ...patch } })
  return (
    <>
      <PageHeader title="Corporate accounts" description="Companies that book for staff or guests; their own rates and credit terms. Invoicing comes with folios (Sprint 2.2)."
        actions={can && <Button onClick={() => setEdit({ form: { code: '', name: '', contactName: '', phone: '', email: '', tin: '', address: '', creditLimit: 0, paymentTermsDays: 30, defaultRatePlanId: null, isActive: true, notes: '' } })}><Plus /> Account</Button>} />
      <Table>
        <THead><TR><TH>Code</TH><TH>Company</TH><TH>Contact</TH><TH>TIN</TH><TH className="text-right">Credit limit</TH><TH>Terms</TH><TH /></TR></THead>
        <TBody>
          {corps.data?.map((c) => (
            <TR key={c.id} className={c.isActive ? '' : 'opacity-60'}>
              <TD className="font-mono text-xs">{c.code}</TD><TD className="font-medium">{c.name}</TD><TD>{c.contactName}{c.phone ? ` · ${c.phone}` : ''}</TD><TD>{c.tin ?? '—'}</TD>
              <TD className="text-right tabular-nums">{formatMoney(c.creditLimit)}</TD><TD>{c.paymentTermsDays} days</TD>
              <TD className="text-right">{can && <Button variant="ghost" size="sm" onClick={() => setEdit({ id: c.id, form: { ...c } })}><Pencil /></Button>}</TD>
            </TR>
          ))}
          {corps.data?.length === 0 && <EmptyRow colSpan={7}>No corporate accounts yet.</EmptyRow>}
        </TBody>
      </Table>
      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && f && (
          <DialogContent title={edit.id ? f.name : 'New corporate account'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <div className="grid grid-cols-[110px_1fr] gap-3">
                <Field label="Code"><Input placeholder="Automatic" value={f.code} maxLength={16} onChange={(e) => set({ code: e.target.value.toUpperCase() })} /></Field>
                <Field label="Company name"><Input value={f.name} required onChange={(e) => set({ name: e.target.value })} /></Field>
              </div>
              <div className="grid grid-cols-2 gap-3">
                <Field label="Contact person"><Input value={f.contactName ?? ''} onChange={(e) => set({ contactName: e.target.value })} /></Field>
                <Field label="Phone"><Input value={f.phone ?? ''} onChange={(e) => set({ phone: e.target.value })} /></Field>
                <Field label="Email"><Input type="email" value={f.email ?? ''} onChange={(e) => set({ email: e.target.value })} /></Field>
                <Field label="TIN (GRA)"><Input value={f.tin ?? ''} onChange={(e) => set({ tin: e.target.value })} /></Field>
                <Field label="Credit limit (GH₵)"><Input type="number" min={0} value={f.creditLimit} onChange={(e) => set({ creditLimit: num(e.target.value) })} /></Field>
                <Field label="Payment terms (days)"><Input type="number" min={0} value={f.paymentTermsDays} onChange={(e) => set({ paymentTermsDays: num(e.target.value) })} /></Field>
              </div>
              <Field label="Default rate plan"><Select value={f.defaultRatePlanId ?? ''} onChange={(e) => set({ defaultRatePlanId: e.target.value || null })}><option value="">None</option>{plans.data?.filter((p) => p.isActive).map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</Select></Field>
              <Field label="Address"><Textarea rows={2} value={f.address ?? ''} onChange={(e) => set({ address: e.target.value })} /></Field>
              <SwitchField label="Active" checked={f.isActive} onCheckedChange={(v) => set({ isActive: v })} />
              {save.error && <ErrorBox error={save.error} />}
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}

// ===================== Guests =====================
type GuestForm = Omit<Guest, 'id' | 'stays'>
export function GuestsPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('frontdesk.reservations.manage'))
  const canId = useSession((s) => s.has('frontdesk.checkin'))
  const [search, setSearch] = useState('')
  const guests = useGuestSearch(search)
  const corps = useCorporates()
  const [edit, setEdit] = useState<{ id?: string; form: GuestForm } | null>(null)
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: GuestForm }) => (id ? put(`/api/frontdesk/guests/${id}`, form) : post('/api/frontdesk/guests', form)),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['fd-guests'] }); setEdit(null); toast.success('Guest saved') },
  })
  const corpName = useMemo(() => new Map((corps.data ?? []).map((c) => [c.id, c.name])), [corps.data])
  const f = edit?.form
  const set = (patch: Partial<GuestForm>) => edit && setEdit({ ...edit, form: { ...edit.form, ...patch } })
  return (
    <>
      <PageHeader title="Guests" description={canId ? 'Guest profiles and ID documents.' : 'Guest profiles. ID numbers are masked; staff who check guests in can see them.'}
        actions={can && <Button onClick={() => setEdit({ form: { fullName: '', phone: '', email: '', nationality: 'Ghanaian', idType: '', idNumber: '', address: '', corporateAccountId: null, isVip: false, notes: '' } })}><Plus /> Guest</Button>} />
      <Input className="mb-3 h-9 max-w-sm" placeholder="Search name, phone or email" value={search} onChange={(e) => setSearch(e.target.value)} />
      {guests.isLoading ? <Loading /> : (
        <Table>
          <THead><TR><TH>Name</TH><TH>Phone</TH><TH>Email</TH><TH>Nationality</TH><TH>ID</TH><TH>Company</TH><TH className="text-right">Stays</TH><TH /></TR></THead>
          <TBody>
            {guests.data?.map((g) => (
              <TR key={g.id}>
                <TD className="font-medium">{g.fullName}{g.isVip && <Badge variant="accent" className="ml-2"><Sparkles className="h-3 w-3" /> VIP</Badge>}</TD><TD>{g.phone}</TD><TD>{g.email}</TD><TD>{g.nationality}</TD>
                <TD className="whitespace-nowrap">{g.idType ? `${g.idType} ${g.idNumber ?? ''}` : '—'}</TD><TD>{g.corporateAccountId ? corpName.get(g.corporateAccountId) : '—'}</TD><TD className="text-right">{g.stays}</TD>
                <TD className="text-right">{can && <Button variant="ghost" size="sm" onClick={() => setEdit({ id: g.id, form: { ...g } })}><Pencil /></Button>}</TD>
              </TR>
            ))}
            {guests.data?.length === 0 && <EmptyRow colSpan={8}>{search ? 'No guest matches.' : 'No guests yet; they are created with bookings.'}</EmptyRow>}
          </TBody>
        </Table>
      )}
      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && f && (
          <DialogContent title={edit.id ? f.fullName : 'New guest'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <Field label="Full name"><Input value={f.fullName} required onChange={(e) => set({ fullName: e.target.value })} /></Field>
              <div className="grid grid-cols-2 gap-3">
                <Field label="Phone"><Input value={f.phone ?? ''} onChange={(e) => set({ phone: e.target.value })} /></Field>
                <Field label="Email"><Input type="email" value={f.email ?? ''} onChange={(e) => set({ email: e.target.value })} /></Field>
                <Field label="Nationality"><Input value={f.nationality ?? ''} onChange={(e) => set({ nationality: e.target.value })} /></Field>
                <Field label="Company"><Select value={f.corporateAccountId ?? ''} onChange={(e) => set({ corporateAccountId: e.target.value || null })}><option value="">None</option>{corps.data?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</Select></Field>
                {canId && <>
                  <Field label="ID type"><Select value={f.idType ?? ''} onChange={(e) => set({ idType: e.target.value || null })}><option value="">—</option>{ID_TYPES.map((t) => <option key={t}>{t}</option>)}</Select></Field>
                  <Field label="ID number"><Input value={f.idNumber ?? ''} onChange={(e) => set({ idNumber: e.target.value })} /></Field>
                </>}
              </div>
              <Field label="Address"><Textarea rows={2} value={f.address ?? ''} onChange={(e) => set({ address: e.target.value })} /></Field>
              <Field label="Preferences / notes"><Textarea rows={2} value={f.notes ?? ''} onChange={(e) => set({ notes: e.target.value })} /></Field>
              <SwitchField label="VIP" checked={f.isVip} onCheckedChange={(v) => set({ isVip: v })} />
              {save.error && <ErrorBox error={save.error} />}
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}
