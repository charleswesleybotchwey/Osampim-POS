import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ChevronLeft, ChevronRight, Plus, Wrench } from 'lucide-react'
import { get } from '@/lib/api'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { useBookingDialogs } from './BookingDialogs'
import { addDays, fmtDay, nightsBetween, todayIso, type Calendar, type CalendarBooking, type ReservationStatus } from './types'

const CELL = 44 // px per night
const STYLE: Record<ReservationStatus, string> = {
  Tentative: 'border-2 border-dashed border-warning bg-warning/20 text-foreground',
  Confirmed: 'bg-accent text-accent-foreground',
  CheckedIn: 'bg-success text-white',
  CheckedOut: 'bg-muted text-muted-foreground', Cancelled: 'bg-muted', NoShow: 'bg-muted',
}

/** Lays unassigned bookings of one room type into lanes so they never overlap. */
function lanes(bookings: CalendarBooking[]) {
  const ends: string[] = []
  return bookings.sort((a, b) => a.arrival.localeCompare(b.arrival)).map((b) => {
    let lane = ends.findIndex((e) => e <= b.arrival)
    if (lane < 0) { lane = ends.length; ends.push(b.departure) } else ends[lane] = b.departure
    return { b, lane }
  })
}

export function CalendarPage() {
  const can = useSession((s) => s.has('frontdesk.reservations.manage'))
  const [from, setFrom] = useState(addDays(todayIso(), -1))
  const [days, setDays] = useState(14)
  const { open, create, dialogs } = useBookingDialogs()
  const q = useQuery({ queryKey: ['fd-calendar', from, days], queryFn: () => get<Calendar>('/api/frontdesk/calendar', { from, days }), refetchInterval: 60_000 })
  const dates = useMemo(() => Array.from({ length: days }, (_, i) => addDays(from, i)), [from, days])
  const to = addDays(from, days)
  const today = todayIso()

  const bar = (b: CalendarBooking, top = 4, height = 28) => {
    const start = b.arrival < from ? from : b.arrival
    const end = b.departure > to ? to : b.departure
    const left = nightsBetween(from, start) * CELL + (b.arrival < from ? 0 : CELL / 2)
    const width = nightsBetween(start, end) * CELL - (b.arrival < from ? 0 : CELL / 2) + (b.departure > to ? 0 : CELL / 2) - 2
    const due = b.depositRequired - b.depositBalance > 0.004 && b.status !== 'CheckedIn'
    return (
      <button key={b.reservationRoomId} onClick={(e) => { e.stopPropagation(); open(b.reservationId) }}
        className={cn('absolute z-10 flex items-center gap-1 overflow-hidden whitespace-nowrap rounded-md px-1.5 text-left text-xs font-medium shadow-sm hover:brightness-95', STYLE[b.status])}
        style={{ left, width: Math.max(width, 18), top, height }} title={`${b.number} · ${b.guestName} · ${fmtDay(b.arrival)} – ${fmtDay(b.departure)} · ${b.adults}A${b.children ? ` ${b.children}C` : ''}${due ? ' · deposit due' : ''}`}>
        {due && <span className="h-1.5 w-1.5 shrink-0 rounded-full bg-destructive" />}{b.guestName}
      </button>
    )
  }

  return (
    <>
      <PageHeader title="Room calendar" description="Bars run from the afternoon of arrival to the morning of departure. Dashed = tentative, red dot = deposit due. Click an empty night to book."
        actions={can && <Button onClick={() => create({ arrival: today, departure: addDays(today, 1) })}><Plus /> New booking</Button>} />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <Button variant="outline" size="icon" onClick={() => setFrom(addDays(from, -7))} aria-label="Previous week"><ChevronLeft /></Button>
        <Button variant="outline" size="sm" onClick={() => setFrom(addDays(today, -1))}>Today</Button>
        <Button variant="outline" size="icon" onClick={() => setFrom(addDays(from, 7))} aria-label="Next week"><ChevronRight /></Button>
        <Input type="date" className="h-9 w-40" value={from} onChange={(e) => e.target.value && setFrom(e.target.value)} />
        <Select className="h-9 w-28" value={days} onChange={(e) => setDays(Number(e.target.value))}><option value={7}>7 days</option><option value={14}>14 days</option><option value={21}>21 days</option><option value={31}>31 days</option></Select>
      </div>
      {q.isLoading && <Loading />}
      {q.error && <ErrorBox error={q.error} />}
      {q.data && q.data.roomTypes.length === 0 && <p className="text-sm text-muted-foreground">Set up room types and rooms first.</p>}
      {q.data && q.data.roomTypes.length > 0 && (
        <div className="overflow-x-auto rounded-xl border bg-card">
          <div style={{ width: 120 + days * CELL }}>
            {/* Header */}
            <div className="sticky top-0 z-20 flex border-b bg-card">
              <div className="sticky left-0 z-30 w-[120px] shrink-0 border-r bg-card px-2 py-1 text-xs text-muted-foreground">Room</div>
              {dates.map((d) => {
                const dow = new Date(`${d}T00:00:00`).getDay()
                return (
                  <div key={d} className={cn('shrink-0 border-r py-1 text-center text-[11px] leading-tight', d === today && 'bg-accent/15 font-semibold', (dow === 5 || dow === 6) && d !== today && 'bg-muted/60')} style={{ width: CELL }}>
                    <div className="text-muted-foreground">{fmtDay(d, { weekday: 'short' })}</div><div>{fmtDay(d, { day: 'numeric', month: 'short' })}</div>
                  </div>
                )
              })}
            </div>
            {q.data.roomTypes.map((t) => {
              const unassigned = lanes(q.data.bookings.filter((b) => b.roomTypeId === t.id && !b.roomId))
              const laneCount = Math.max(1, ...unassigned.map((u) => u.lane + 1))
              return (
                <div key={t.id}>
                  {/* Type header with free rooms per night */}
                  <div className="flex border-b bg-muted/40">
                    <div className="sticky left-0 z-20 w-[120px] shrink-0 border-r bg-muted px-2 py-1 text-xs font-semibold">{t.name}</div>
                    {t.available.map((n, i) => <div key={i} className={cn('shrink-0 border-r py-1 text-center text-xs tabular-nums', n <= 0 ? 'font-semibold text-destructive' : n <= 1 ? 'text-warning' : 'text-muted-foreground')} style={{ width: CELL }} title={`${n} ${t.name} free`}>{n}</div>)}
                  </div>
                  {unassigned.length > 0 && (
                    <div className="flex border-b">
                      <div className="sticky left-0 z-20 w-[120px] shrink-0 border-r bg-card px-2 py-1 text-xs italic text-muted-foreground">Unassigned</div>
                      <div className="relative" style={{ width: days * CELL, height: laneCount * 30 + 6 }}>
                        {unassigned.map(({ b, lane }) => bar(b, 4 + lane * 30, 26))}
                      </div>
                    </div>
                  )}
                  {t.rooms.map((room) => {
                    const blocks = q.data.blocks.filter((b) => b.roomId === room.id)
                    return (
                      <div key={room.id} className="flex border-b last:border-b-0">
                        <div className="sticky left-0 z-20 flex w-[120px] shrink-0 items-center justify-between border-r bg-card px-2 text-sm">
                          <span className="font-medium">{room.number}</span>
                          <span className={cn('h-2 w-2 rounded-full', room.housekeeping === 'Dirty' ? 'bg-warning' : 'bg-success')} title={`Housekeeping: ${room.housekeeping}`} />
                        </div>
                        <div className="relative flex" style={{ width: days * CELL, height: 36 }}>
                          {dates.map((d) => (
                            <button key={d} disabled={!can} className={cn('h-full shrink-0 border-r hover:bg-accent/10', d === today && 'bg-accent/5')} style={{ width: CELL }}
                              onClick={() => create({ arrival: d, departure: addDays(d, 1), roomTypeId: t.id, roomId: room.id })} aria-label={`Book room ${room.number} from ${d}`} />
                          ))}
                          {blocks.map((b) => {
                            const s = b.from < from ? from : b.from
                            const e = b.to > to ? to : b.to
                            return <div key={b.id} className="absolute top-1 z-10 flex items-center gap-1 overflow-hidden whitespace-nowrap rounded-md bg-[repeating-linear-gradient(45deg,var(--color-muted),var(--color-muted)_6px,transparent_6px,transparent_12px)] px-1.5 text-xs text-muted-foreground ring-1 ring-border"
                              style={{ left: nightsBetween(from, s) * CELL, width: nightsBetween(s, e) * CELL - 2, height: 28 }} title={b.reason}><Wrench className="h-3 w-3" />{b.reason}</div>
                          })}
                          {q.data.bookings.filter((b) => b.roomId === room.id).map((b) => bar(b))}
                        </div>
                      </div>
                    )
                  })}
                </div>
              )
            })}
          </div>
        </div>
      )}
      {dialogs}
    </>
  )
}
