import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Trash2, AlertTriangle, UserPlus, Search } from 'lucide-react'
import { post, put } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { ErrorBox } from '@/components/ui/page'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { useCorporates, useGuestSearch, useRatePlans, useRooms, useRoomTypes } from './hooks'
import { KIND_LABEL, SOURCE_LABEL, addDays, fmtDay, nightsBetween, todayIso, type BookingSource, type Guest, type Quote, type Reservation, type ReservationKind } from './types'

interface RoomLine { id: string; roomTypeId: string; ratePlanId: string; roomId: string; adults: number; children: number; guestName: string; overrides: Record<string, number> }
export interface EditorSeed { reservation?: Reservation; arrival?: string; departure?: string; roomTypeId?: string; roomId?: string; walkIn?: boolean }

/** Create or change a booking. The price and availability come from the server's quote as you type. */
export function ReservationEditor({ seed, onClose, onSaved }: { seed: EditorSeed | null; onClose: () => void; onSaved: (r: Reservation) => void }) {
  if (!seed) return null
  return <Editor key={seed.reservation?.id ?? `${seed.arrival}-${seed.roomId}`} seed={seed} onClose={onClose} onSaved={onSaved} />
}

function Editor({ seed, onClose, onSaved }: { seed: EditorSeed; onClose: () => void; onSaved: (r: Reservation) => void }) {
  const qc = useQueryClient()
  const canRates = useSession((s) => s.has('frontdesk.rates.manage'))
  const types = useRoomTypes()
  const plans = useRatePlans()
  const rooms = useRooms()
  const corporates = useCorporates()
  const r = seed.reservation
  const [id] = useState(r?.id ?? uuid())
  const [kind, setKind] = useState<ReservationKind>(r?.kind ?? (seed.walkIn ? 'WalkIn' : 'Individual'))
  const [source, setSource] = useState<BookingSource>(r?.source ?? (seed.walkIn ? 'WalkIn' : 'Phone'))
  const [arrival, setArrival] = useState(r?.arrival ?? seed.arrival ?? todayIso())
  const [departure, setDeparture] = useState(r?.departure ?? seed.departure ?? addDays(seed.arrival ?? todayIso(), 1))
  const [guest, setGuest] = useState<Guest | null>(r?.guest ?? null)
  const [newGuest, setNewGuest] = useState({ fullName: '', phone: '', email: '', nationality: 'Ghanaian' })
  const [guestSearch, setGuestSearch] = useState('')
  const [corporateId, setCorporateId] = useState(r?.corporateAccountId ?? '')
  const [groupName, setGroupName] = useState(r?.groupName ?? '')
  const [eta, setEta] = useState(r?.eta?.slice(0, 5) ?? '')
  const [externalRef, setExternalRef] = useState(r?.externalReference ?? '')
  const [requests, setRequests] = useState(r?.specialRequests ?? '')
  const [notes, setNotes] = useState(r?.notes ?? '')
  const [depositOverride, setDepositOverride] = useState<string>('')
  const defaultPlan = (corpId?: string) => {
    const corp = corporates.data?.find((c) => c.id === corpId)
    return corp?.defaultRatePlanId ?? plans.data?.find((p) => p.isActive && !p.corporateAccountId)?.id ?? ''
  }
  const [lines, setLines] = useState<RoomLine[]>(() => r
    ? r.rooms.filter((x) => !x.isCancelled).map((x) => ({ id: x.id, roomTypeId: x.roomTypeId, ratePlanId: x.ratePlanId, roomId: x.roomId ?? '', adults: x.adults, children: x.children, guestName: x.guestName ?? '',
      overrides: Object.fromEntries(x.nights.filter((n) => n.isOverride).map((n) => [n.date, n.rate])) }))
    : [{ id: uuid(), roomTypeId: seed.roomTypeId ?? '', ratePlanId: '', roomId: seed.roomId ?? '', adults: 2, children: 0, guestName: '', overrides: {} }])

  // Fill defaults once setup data arrives.
  useEffect(() => {
    setLines((ls) => ls.map((l) => ({ ...l, roomTypeId: l.roomTypeId || types.data?.find((t) => t.isActive)?.id || '', ratePlanId: l.ratePlanId || defaultPlan(corporateId) })))
  }, [types.data, plans.data]) // eslint-disable-line react-hooks/exhaustive-deps

  const nights = nightsBetween(arrival, departure)
  const ready = nights > 0 && lines.length > 0 && lines.every((l) => l.roomTypeId && l.ratePlanId)
  const quoteBody = useMemo(() => ({ rooms: lines.map((l) => ({ roomTypeId: l.roomTypeId, ratePlanId: l.ratePlanId, arrival, departure, adults: l.adults, children: l.children })), excludeReservationId: r?.id ?? null }),
    [lines, arrival, departure, r?.id])
  const quote = useQuery({
    queryKey: ['fd-quote', quoteBody, corporateId], enabled: ready, retry: false, staleTime: 15_000,
    queryFn: () => post<Quote>(`/api/frontdesk/quote${corporateId ? `?corporateAccountId=${corporateId}` : ''}`, quoteBody),
  })
  const guests = useGuestSearch(guestSearch, guestSearch.trim().length >= 2)

  const nightTotal = (i: number) => (quote.data?.rooms[i]?.nights ?? []).reduce((s, n) => s + (lines[i].overrides[n.date] ?? n.rate), 0)
  const roomsTotal = lines.reduce((s, _, i) => s + nightTotal(i), 0)

  const save = useMutation({
    mutationFn: (confirm: boolean) => put<Reservation>(`/api/frontdesk/reservations/${id}`, {
      kind, source, guestId: guest?.id ?? null, newGuest: guest ? null : newGuest, corporateAccountId: corporateId || null, groupName: groupName || null, eta: eta ? `${eta}:00` : null,
      notes: notes || null, specialRequests: requests || null, externalReference: externalRef || null, confirm, version: r?.version ?? null,
      depositRequired: depositOverride === '' ? null : Number(depositOverride),
      rooms: lines.map((l) => ({ id: l.id, roomTypeId: l.roomTypeId, ratePlanId: l.ratePlanId, roomId: l.roomId || null, arrival, departure, adults: l.adults, children: l.children, guestName: l.guestName || null,
        overrides: Object.entries(l.overrides).filter(([d]) => d >= arrival && d < departure).map(([date, rate]) => ({ date, rate })) })),
    }),
    onSuccess: (res) => {
      toast.success(r ? `Booking ${res.number} updated` : `Booking ${res.number} created`)
      qc.invalidateQueries({ queryKey: ['fd-calendar'] }); qc.invalidateQueries({ queryKey: ['fd-reservations'] }); qc.invalidateQueries({ queryKey: ['fd-reservation', res.id] })
      onSaved(res)
    },
  })
  const setLine = (i: number, patch: Partial<RoomLine>) => setLines((ls) => ls.map((l, j) => (j === i ? { ...l, ...patch } : l)))
  const activePlans = (plans.data ?? []).filter((p) => p.isActive && (!p.corporateAccountId || p.corporateAccountId === corporateId))

  return (
    <Dialog open onOpenChange={(o) => !o && !save.isPending && onClose()}>
      <DialogContent title={r ? `Edit booking ${r.number}` : 'New booking'} className="max-w-4xl">
        <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate(false) }}>
          {/* Stay */}
          <div className="grid gap-3 sm:grid-cols-4">
            <Field label="Arrival"><Input type="date" value={arrival} required onChange={(e) => { const a = e.target.value; setArrival(a); if (a >= departure) setDeparture(addDays(a, Math.max(1, nights))) }} /></Field>
            <Field label="Departure"><Input type="date" value={departure} min={addDays(arrival, 1)} required onChange={(e) => setDeparture(e.target.value)} /></Field>
            <Field label="Nights"><Input type="number" min={1} max={365} value={nights > 0 ? nights : ''} onChange={(e) => setDeparture(addDays(arrival, Math.max(1, Number(e.target.value) || 1)))} /></Field>
            <Field label="Arrival time (ETA)"><Input type="time" value={eta} onChange={(e) => setEta(e.target.value)} /></Field>
          </div>

          {/* Guest */}
          <section className="space-y-2 rounded-xl border p-3">
            <div className="text-sm font-medium">Guest</div>
            {guest ? (
              <div className="flex items-center justify-between gap-2 rounded-lg bg-muted p-2 text-sm">
                <div><b>{guest.fullName}</b>{guest.isVip && <Badge variant="accent" className="ml-2">VIP</Badge>} <span className="text-muted-foreground">{[guest.phone, guest.email].filter(Boolean).join(' · ')}{guest.stays ? ` · ${guest.stays} previous stay${guest.stays === 1 ? '' : 's'}` : ''}</span>{guest.notes && <div className="text-muted-foreground">{guest.notes}</div>}</div>
                <Button type="button" variant="ghost" size="sm" onClick={() => setGuest(null)}>Change</Button>
              </div>
            ) : (
              <>
                <div className="relative">
                  <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted-foreground" />
                  <Input className="pl-9" placeholder="Find a returning guest by name or phone" value={guestSearch} onChange={(e) => setGuestSearch(e.target.value)} />
                </div>
                {guests.data && guestSearch.trim().length >= 2 && (
                  <div className="max-h-40 overflow-y-auto rounded-lg border">
                    {guests.data.map((g) => <button type="button" key={g.id} className="block w-full px-3 py-2 text-left text-sm hover:bg-muted" onClick={() => { setGuest(g); if (g.corporateAccountId && !corporateId) setCorporateId(g.corporateAccountId) }}><b>{g.fullName}</b> <span className="text-muted-foreground">{[g.phone, g.email].filter(Boolean).join(' · ')}</span></button>)}
                    {guests.data.length === 0 && <div className="px-3 py-2 text-sm text-muted-foreground">No match — enter a new guest below.</div>}
                  </div>
                )}
                <div className="flex items-center gap-2 pt-1 text-xs font-medium text-muted-foreground"><UserPlus className="h-3.5 w-3.5" /> New guest</div>
                <div className="grid gap-2 sm:grid-cols-4">
                  <Input placeholder="Full name" value={newGuest.fullName} onChange={(e) => setNewGuest({ ...newGuest, fullName: e.target.value })} required={!guest} />
                  <Input placeholder="Phone" value={newGuest.phone} onChange={(e) => setNewGuest({ ...newGuest, phone: e.target.value })} />
                  <Input placeholder="Email" type="email" value={newGuest.email} onChange={(e) => setNewGuest({ ...newGuest, email: e.target.value })} />
                  <Input placeholder="Nationality" value={newGuest.nationality} onChange={(e) => setNewGuest({ ...newGuest, nationality: e.target.value })} />
                </div>
              </>
            )}
            <div className="grid gap-2 sm:grid-cols-4">
              <Field label="Booking type"><Select value={kind} onChange={(e) => setKind(e.target.value as ReservationKind)}>{(['Individual', 'Group', 'Corporate', ...(kind === 'WalkIn' ? ['WalkIn'] : [])] as ReservationKind[]).map((k) => <option key={k} value={k}>{KIND_LABEL[k]}</option>)}</Select></Field>
              <Field label="Source"><Select value={source} onChange={(e) => setSource(e.target.value as BookingSource)}>{(Object.keys(SOURCE_LABEL) as BookingSource[]).filter((s) => s !== 'WalkIn').map((s) => <option key={s} value={s}>{SOURCE_LABEL[s]}</option>)}</Select></Field>
              <Field label="Company"><Select value={corporateId} required={kind === 'Corporate'} onChange={(e) => { setCorporateId(e.target.value); const p = defaultPlan(e.target.value); if (p) setLines((ls) => ls.map((l) => ({ ...l, ratePlanId: p }))) }}><option value="">None</option>{corporates.data?.filter((c) => c.isActive).map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</Select></Field>
              {kind === 'Group' ? <Field label="Group name"><Input value={groupName} required onChange={(e) => setGroupName(e.target.value)} /></Field>
                : <Field label="External reference"><Input value={externalRef} placeholder="OTA / agent ref." onChange={(e) => setExternalRef(e.target.value)} /></Field>}
            </div>
          </section>

          {/* Rooms */}
          <section className="space-y-2">
            <div className="flex items-center justify-between text-sm font-medium">Rooms <Button type="button" size="sm" variant="outline" onClick={() => setLines([...lines, { ...lines[lines.length - 1], id: uuid(), roomId: '', guestName: '', overrides: {} }])}><Plus /> Add room</Button></div>
            {lines.map((l, i) => {
              const type = types.data?.find((t) => t.id === l.roomTypeId)
              const q = quote.data?.rooms[i]
              const typeRooms = (rooms.data ?? []).filter((x) => x.roomTypeId === l.roomTypeId && x.isActive)
              return (
                <div key={l.id} className="space-y-2 rounded-xl border p-3">
                  <div className="grid gap-2 sm:grid-cols-[1.2fr_1.2fr_70px_70px_1fr_110px_auto]">
                    <Field label="Room type"><Select value={l.roomTypeId} onChange={(e) => setLine(i, { roomTypeId: e.target.value, roomId: '' })}>{types.data?.filter((t) => t.isActive).map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</Select></Field>
                    <Field label="Rate plan"><Select value={l.ratePlanId} onChange={(e) => setLine(i, { ratePlanId: e.target.value, overrides: {} })}>{activePlans.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</Select></Field>
                    <Field label="Adults"><Input type="number" min={1} max={type?.maxAdults ?? 9} value={l.adults} onChange={(e) => setLine(i, { adults: Math.max(1, Number(e.target.value) || 1) })} /></Field>
                    <Field label="Children"><Input type="number" min={0} max={type?.maxChildren ?? 9} value={l.children} onChange={(e) => setLine(i, { children: Math.max(0, Number(e.target.value) || 0) })} /></Field>
                    <Field label="Guest in this room"><Input value={l.guestName} placeholder={guest?.fullName ?? newGuest.fullName} onChange={(e) => setLine(i, { guestName: e.target.value })} /></Field>
                    <Field label="Room no."><Select value={l.roomId} onChange={(e) => setLine(i, { roomId: e.target.value })}><option value="">Assign later</option>{typeRooms.map((x) => <option key={x.id} value={x.id}>{x.number}</option>)}</Select></Field>
                    <div className="flex items-end"><Button type="button" variant="ghost" size="sm" disabled={lines.length === 1} onClick={() => setLines(lines.filter((_, j) => j !== i))} title="Remove room"><Trash2 /></Button></div>
                  </div>
                  {q && (
                    <div className="flex flex-wrap gap-1">
                      {q.nights.map((n) => {
                        const value = l.overrides[n.date] ?? n.rate
                        return (
                          <label key={n.date} className={`flex flex-col rounded-md border px-2 py-1 text-xs ${l.overrides[n.date] != null && l.overrides[n.date] !== n.rate ? 'border-warning bg-warning/10' : ''}`} title={`Plan rate ${formatMoney(n.rate)}`}>
                            <span className="text-muted-foreground">{fmtDay(n.date, { weekday: 'short', day: 'numeric', month: 'short' })}</span>
                            {canRates
                              ? <input type="number" min={0} step="0.01" className="w-20 bg-transparent font-medium tabular-nums outline-none" value={value} onChange={(e) => setLine(i, { overrides: { ...l.overrides, [n.date]: Number(e.target.value) } })} />
                              : <span className="font-medium tabular-nums">{formatMoney(value)}</span>}
                          </label>
                        )
                      })}
                      <div className="ml-auto self-end text-sm">Room total <b className="tabular-nums">{formatMoney(nightTotal(i))}</b></div>
                    </div>
                  )}
                </div>
              )
            })}
          </section>

          {quote.error && <ErrorBox error={quote.error} />}
          {quote.data && (quote.data.shortages.length > 0 || quote.data.warnings.length > 0) && (
            <div className="rounded-lg border border-warning bg-warning/10 p-3 text-sm">
              <div className="flex items-center gap-2 font-medium"><AlertTriangle className="h-4 w-4" /> {quote.data.warnings.join(' ')}</div>
              {quote.data.shortages.slice(0, 6).map((s) => <div key={`${s.roomTypeId}-${s.date}`}>{s.roomTypeName}, {fmtDay(s.date, { weekday: 'short', day: 'numeric', month: 'short' })}: {s.available} free, {s.requested} requested</div>)}
            </div>
          )}

          <div className="grid gap-3 sm:grid-cols-2">
            <div className="space-y-2">
              <Field label="Special requests"><Textarea rows={2} value={requests} placeholder="e.g. airport pickup, cot, late check-in" onChange={(e) => setRequests(e.target.value)} /></Field>
              <Field label="Internal notes"><Textarea rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
            </div>
            <div className="space-y-1 rounded-xl bg-muted p-3 text-sm">
              <div className="flex justify-between"><span>Rooms ({lines.length} × {nights > 0 ? nights : 0} night{nights === 1 ? '' : 's'})</span><span className="tabular-nums">{formatMoney(roomsTotal)}</span></div>
              {quote.data?.taxes.map((t) => <div key={t.code} className="flex justify-between text-muted-foreground"><span>{t.name}{quote.data && quote.data.grandTotal === quote.data.total ? ' (included)' : ''}</span><span className="tabular-nums">{formatMoney(t.amount)}</span></div>)}
              <div className="flex justify-between border-t pt-1 text-base font-semibold"><span>Total (from quote)</span><span className="tabular-nums">{formatMoney(quote.data?.grandTotal ?? 0)}</span></div>
              <div className="flex items-center justify-between gap-2 pt-2"><span>Deposit required</span><Input type="number" min={0} step="0.01" className="h-8 w-32 text-right" placeholder={quote.data ? String(quote.data.depositRequired) : ''} value={depositOverride} onChange={(e) => setDepositOverride(e.target.value)} /></div>
              <p className="text-xs text-muted-foreground">{r ? `Currently ${formatMoney(r.depositRequired)}. ` : ''}Leave the deposit empty to use the rate plan's %. Price changes you type are saved with the booking; the server re-checks them.</p>
            </div>
          </div>

          {save.error && <ErrorBox error={save.error} />}
          <DialogFooter>
            <Button type="button" variant="outline" onClick={onClose} disabled={save.isPending}>Close</Button>
            {(!r || r.status === 'Tentative') && <Button type="submit" variant="outline" loading={save.isPending && !save.variables} disabled={!ready}>Save as tentative</Button>}
            <Button type="button" loading={save.isPending && !!save.variables} disabled={!ready} onClick={() => save.mutate(true)}>{r?.status === 'Confirmed' ? 'Save changes' : 'Save & confirm'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
