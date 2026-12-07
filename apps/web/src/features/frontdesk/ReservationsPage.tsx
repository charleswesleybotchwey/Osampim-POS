import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Plus } from 'lucide-react'
import { get } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Badge } from '@/components/ui/badge'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { cn } from '@/lib/utils'
import { useBookingDialogs } from './BookingDialogs'
import { KIND_LABEL, STATUS_LABEL, STATUS_VARIANT, addDays, fmtDay, nightsBetween, todayIso, type ReservationStatus, type ReservationSummary } from './types'

const VIEWS = [
  { key: 'upcoming', label: 'Upcoming' }, { key: 'arrivals', label: 'Arrivals today' }, { key: 'departures', label: 'Departures today' }, { key: 'inhouse', label: 'In house' }, { key: 'all', label: 'All dates' },
]

export function ReservationsPage() {
  const can = useSession((s) => s.has('frontdesk.reservations.manage'))
  const [view, setView] = useState('upcoming')
  const [status, setStatus] = useState<ReservationStatus | ''>('')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const { open, create, dialogs } = useBookingDialogs()
  const today = todayIso()
  const query = view === 'upcoming' ? { from: today, to: addDays(today, 365) } : view === 'all' ? {} : { view, from: today }
  const q = useQuery({
    queryKey: ['fd-reservations', view, status, search, page],
    queryFn: () => get<{ items: ReservationSummary[]; totalCount: number; totalPages: number }>('/api/frontdesk/reservations', { ...query, status: status || undefined, search: search || undefined, page, pageSize: 50 }),
  })
  return (
    <>
      <PageHeader title="Reservations" description="Bookings by arrival date. Tentative bookings hold rooms until confirmed or cancelled."
        actions={can && <Button onClick={() => create({ arrival: today, departure: addDays(today, 1) })}><Plus /> New booking</Button>} />
      <div className="mb-3 flex flex-wrap gap-2">
        <div className="flex flex-wrap gap-1">{VIEWS.map((v) => <Button key={v.key} size="sm" variant={view === v.key ? 'default' : 'secondary'} onClick={() => { setView(v.key); setPage(1) }}>{v.label}</Button>)}</div>
        <Select className="h-9 w-40" value={status} onChange={(e) => { setStatus(e.target.value as ReservationStatus | ''); setPage(1) }}><option value="">Any status</option>{(Object.keys(STATUS_LABEL) as ReservationStatus[]).map((s) => <option key={s} value={s}>{STATUS_LABEL[s]}</option>)}</Select>
        <Input className="h-9 w-64" placeholder="Number, guest, phone, group, reference" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} />
      </div>
      {q.isLoading && <Loading />}
      {q.error && <ErrorBox error={q.error} />}
      {q.data && (
        <>
          <div className="overflow-x-auto">
            <Table>
              <THead><TR><TH>Booking</TH><TH>Guest</TH><TH>Arrival</TH><TH>Nights</TH><TH>Rooms</TH><TH>Status</TH><TH className="text-right">Rooms total</TH><TH className="text-right">Deposit</TH></TR></THead>
              <TBody>
                {q.data.items.map((r) => {
                  const due = r.depositRequired - r.depositBalance
                  return (
                    <TR key={r.id} className="cursor-pointer hover:bg-muted/50" onClick={() => open(r.id)}>
                      <TD><div className="font-mono text-xs">{r.number}</div><div className="text-xs text-muted-foreground">{KIND_LABEL[r.kind]}</div></TD>
                      <TD><div className="font-medium">{r.groupName ?? r.guestName}</div><div className="text-xs text-muted-foreground">{[r.groupName ? r.guestName : null, r.corporateName, r.guestPhone].filter(Boolean).join(' · ')}</div></TD>
                      <TD className="whitespace-nowrap">{fmtDay(r.arrival, { weekday: 'short', day: 'numeric', month: 'short' })}</TD>
                      <TD>{nightsBetween(r.arrival, r.departure)}</TD>
                      <TD>{r.rooms}{r.roomNumbers && <span className="text-muted-foreground"> · {r.roomNumbers}</span>}</TD>
                      <TD><Badge variant={STATUS_VARIANT[r.status]}>{STATUS_LABEL[r.status]}</Badge></TD>
                      <TD className="text-right tabular-nums">{formatMoney(r.totalAmount)}</TD>
                      <TD className={cn('text-right tabular-nums', due > 0.004 && (r.status === 'Tentative' || r.status === 'Confirmed') && 'text-warning')}>{formatMoney(r.depositBalance)}{r.depositRequired > 0 && <span className="text-xs text-muted-foreground"> / {formatMoney(r.depositRequired)}</span>}</TD>
                    </TR>
                  )
                })}
                {q.data.items.length === 0 && <EmptyRow colSpan={8}>No bookings here.</EmptyRow>}
              </TBody>
            </Table>
          </div>
          {q.data.totalPages > 1 && (
            <div className="mt-3 flex items-center justify-end gap-2 text-sm">
              <Button size="sm" variant="outline" disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</Button>
              <span>Page {page} of {q.data.totalPages}</span>
              <Button size="sm" variant="outline" disabled={page >= q.data.totalPages} onClick={() => setPage(page + 1)}>Next</Button>
            </div>
          )}
        </>
      )}
      {dialogs}
    </>
  )
}
