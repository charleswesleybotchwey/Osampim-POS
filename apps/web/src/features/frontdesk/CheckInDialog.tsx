import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { post } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { ErrorBox } from '@/components/ui/page'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { useRooms } from './hooks'
import { ID_TYPES, fmtDay, todayIso, type Reservation } from './types'
import type { Stay } from './office'
import { GuestInsight } from '@/features/crm/GuestInsight'

/** Check in some or all rooms of a booking: choose clean free rooms, record the guest's ID; the deposit moves to the first folio. */
export function CheckInDialog({ reservation: r, checkedIn, onClose, onDone }: { reservation: Reservation; checkedIn: string[]; onClose: () => void; onDone: (stays: Stay[]) => void }) {
  const qc = useQueryClient()
  const rooms = useRooms()
  const today = todayIso()
  const lines = useMemo(() => r.rooms.filter((x) => !x.isCancelled && !checkedIn.includes(x.id)), [r, checkedIn])
  const [pick, setPick] = useState<Record<string, string>>({})
  const [use, setUse] = useState<Record<string, boolean>>({})
  const [id, setId] = useState({ idType: r.guest.idType ?? 'Ghana Card', idNumber: r.guest.idNumber ?? '', nationality: r.guest.nationality ?? 'Ghanaian', phone: r.guest.phone ?? '' })
  const [allowCharges, setAllowCharges] = useState(true)
  useEffect(() => {
    setPick(Object.fromEntries(lines.map((x) => [x.id, x.roomId ?? ''])))
    setUse(Object.fromEntries(lines.map((x) => [x.id, x.arrival <= today])))
  }, [lines, today])
  const taken = Object.values(pick)
  const free = (typeId: string, current: string) => (rooms.data ?? []).filter((m) => m.isActive && !m.isOccupied && !m.currentBlock && (m.id === current || !taken.includes(m.id)))
    .sort((a, b) => Number(b.roomTypeId === typeId) - Number(a.roomTypeId === typeId) || a.housekeeping.localeCompare(b.housekeeping) || a.number.localeCompare(b.number, undefined, { numeric: true }))
  const chosen = lines.filter((x) => use[x.id])
  const go = useMutation({
    mutationFn: () => post<Stay[]>(`/api/frontdesk/reservations/${r.id}/check-in`, {
      rooms: chosen.map((x) => ({ reservationRoomId: x.id, roomId: pick[x.id] })), idType: id.idType, idNumber: id.idNumber || null, nationality: id.nationality || null, phone: id.phone || null, allowCharges,
    }),
    onSuccess: (stays) => {
      ['fd-reservation', 'fd-calendar', 'fd-reservations', 'fd-rooms', 'fd-stays'].forEach((k) => qc.invalidateQueries({ queryKey: [k] }))
      toast.success(stays.length === 1 ? `Checked in to room ${stays[0].roomNumber}` : `${stays.length} rooms checked in`)
      onDone(stays)
    },
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Check in · ${r.guest.fullName}`} className="max-w-2xl">
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); go.mutate() }}>
          <GuestInsight guestId={r.guest.id} from={r.arrival} to={r.departure} />
          <div className="space-y-2">
            {lines.map((x) => (
              <div key={x.id} className="grid items-end gap-2 rounded-lg border p-2 sm:grid-cols-[auto_1fr_10rem]">
                <input type="checkbox" className="h-5 w-5" checked={!!use[x.id]} disabled={x.arrival > today} onChange={(e) => setUse({ ...use, [x.id]: e.target.checked })} aria-label="Check in this room" />
                <div className="text-sm"><b>{x.roomTypeName}</b> · {x.ratePlanName}<div className="text-muted-foreground">{x.guestName ?? r.guest.fullName} · {fmtDay(x.arrival)} – {fmtDay(x.departure)} · {x.adults}A{x.children ? ` ${x.children}C` : ''}{x.arrival > today && ' · arrives later'}</div></div>
                <Select value={pick[x.id] ?? ''} required={!!use[x.id]} onChange={(e) => setPick({ ...pick, [x.id]: e.target.value })}>
                  <option value="">Choose room</option>
                  {free(x.roomTypeId, pick[x.id] ?? '').map((m) => <option key={m.id} value={m.id}>{m.number}{m.roomTypeId !== x.roomTypeId ? ` (${m.roomTypeName})` : ''}{m.housekeeping === 'Dirty' ? ' · dirty' : ''}</option>)}
                </Select>
              </div>
            ))}
          </div>
          <div className="grid gap-2 sm:grid-cols-4">
            <Field label="ID type"><Select value={id.idType} onChange={(e) => setId({ ...id, idType: e.target.value })}>{ID_TYPES.map((t) => <option key={t}>{t}</option>)}</Select></Field>
            <Field label="ID number"><Input value={id.idNumber} placeholder="GHA-000000000-0" onChange={(e) => setId({ ...id, idNumber: e.target.value })} /></Field>
            <Field label="Nationality"><Input value={id.nationality} onChange={(e) => setId({ ...id, nationality: e.target.value })} /></Field>
            <Field label="Phone"><Input value={id.phone} onChange={(e) => setId({ ...id, phone: e.target.value })} /></Field>
          </div>
          <SwitchField label="Allow restaurant and bar bills to be charged to the room" checked={allowCharges} onCheckedChange={setAllowCharges} />
          {r.depositBalance > 0 && <div className="text-sm text-muted-foreground">The deposit of {formatMoney(r.depositBalance)} moves to the guest folio.</div>}
          {go.error && <ErrorBox error={go.error} />}
          <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Close</Button><Button type="submit" loading={go.isPending} disabled={chosen.length === 0}>Check in {chosen.length > 1 ? `${chosen.length} rooms` : ''}</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
