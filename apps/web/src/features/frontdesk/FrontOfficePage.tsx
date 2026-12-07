import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { UserPlus, Receipt, Star } from 'lucide-react'
import { get } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Badge } from '@/components/ui/badge'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { useBookingDialogs } from './BookingDialogs'
import { FolioDialog } from './FolioDialog'
import { useBusinessDate, useStays, type Stay } from './office'
import { STATUS_LABEL, STATUS_VARIANT, addDays, fmtDay, todayIso, type ReservationSummary } from './types'

/** The desk's day: who is arriving, who is in house (with balances), who is due out. */
export function FrontOfficePage() {
  const has = useSession((s) => s.has)
  const today = todayIso()
  const biz = useBusinessDate()
  const stays = useStays('InHouse')
  const arrivals = useQuery({ queryKey: ['fd-reservations', 'arrivals-board', today], queryFn: () => get<{ items: ReservationSummary[] }>('/api/frontdesk/reservations', { view: 'arrivals', from: today, pageSize: 200 }) })
  const { open, create, dialogs } = useBookingDialogs()
  const [folio, setFolio] = useState<Stay | null>(null)
  const [search, setSearch] = useState('')
  const pending = (arrivals.data?.items ?? []).filter((r) => r.status === 'Tentative' || r.status === 'Confirmed')
  const s = search.trim().toLowerCase()
  const inHouse = (stays.data ?? []).filter((x) => !s || x.roomNumber.toLowerCase().includes(s) || x.guestName.toLowerCase().includes(s) || x.reservationNumber.toLowerCase().includes(s))
  const dueOut = inHouse.filter((x) => x.departure <= today)
  const current = folio ? stays.data?.find((x) => x.id === folio.id) ?? folio : null
  const owed = inHouse.reduce((t, x) => t + Math.max(0, x.balance), 0)
  return (
    <>
      <PageHeader title="Front office" description={biz.data ? `Business date ${fmtDay(biz.data.date, { weekday: 'long', day: 'numeric', month: 'long' })}${biz.data.auditDue ? ' · night audit due' : ''}` : undefined}
        actions={has('frontdesk.reservations.manage') && <Button onClick={() => create({ arrival: today, departure: addDays(today, 1), walkIn: true })}><UserPlus /> Walk-in</Button>} />
      {biz.data?.auditDue && <div className="mb-3 rounded-lg border border-warning/40 bg-warning/10 p-3 text-sm">The night audit for {fmtDay(biz.data.date, { weekday: 'short', day: 'numeric', month: 'short' })} has not run. Room charges for that night are not on the folios yet.</div>}
      <div className="mb-4 grid grid-cols-2 gap-2 md:grid-cols-4">
        {[['Arrivals to come', pending.length], ['In house', stays.data?.length ?? 0], ['Due out', dueOut.length], ['Owed by in-house', formatMoney(owed)]].map(([l, v]) => (
          <div key={l as string} className="rounded-xl border bg-card p-3"><div className="text-xs text-muted-foreground">{l}</div><div className="text-xl font-semibold tabular-nums">{v}</div></div>
        ))}
      </div>
      <div className="grid gap-4 2xl:grid-cols-[3fr_2fr]">
        <Card className="min-w-0">
          <CardHeader className="flex-row items-center justify-between gap-2 space-y-0"><CardTitle>In house</CardTitle><Input className="h-9 w-48" placeholder="Room, guest, booking" value={search} onChange={(e) => setSearch(e.target.value)} /></CardHeader>
          <CardContent className="overflow-x-auto">
            {stays.isLoading ? <Loading /> : stays.error ? <ErrorBox error={stays.error} /> : (
              <Table>
                <THead><TR><TH>Room</TH><TH>Guest</TH><TH>Stay</TH><TH>Folio</TH><TH className="text-right">Balance</TH></TR></THead>
                <TBody>
                  {inHouse.length === 0 && <EmptyRow colSpan={5}>Nobody is checked in.</EmptyRow>}
                  {inHouse.map((x) => (
                    <TR key={x.id} className="cursor-pointer" onClick={() => setFolio(x)}>
                      <TD className="font-medium">{x.roomNumber}<div className="text-xs text-muted-foreground">{x.roomTypeName}</div></TD>
                      <TD>{x.guestName}{x.isVip && <Star className="ml-1 inline h-3.5 w-3.5 fill-warning text-warning" />}{x.corporateName && <div className="text-xs text-muted-foreground">{x.corporateName}</div>}</TD>
                      <TD className="whitespace-nowrap">{fmtDay(x.arrival)} – {fmtDay(x.departure)}{x.departure <= today && <Badge variant="warning" className="ml-1">due out</Badge>}{!x.allowCharges && <Badge variant="outline" className="ml-1">no charges</Badge>}</TD>
                      <TD><span className="inline-flex items-center gap-1 text-primary"><Receipt className="h-3.5 w-3.5" />{x.folioNumber}</span></TD>
                      <TD className={`text-right tabular-nums ${x.balance > 0 ? 'text-destructive' : ''}`}>{formatMoney(x.balance)}</TD>
                    </TR>
                  ))}
                </TBody>
              </Table>
            )}
          </CardContent>
        </Card>
        <Card className="min-w-0">
          <CardHeader><CardTitle>Arrivals today</CardTitle></CardHeader>
          <CardContent className="overflow-x-auto">
            {arrivals.isLoading ? <Loading /> : arrivals.error ? <ErrorBox error={arrivals.error} /> : (
              <Table>
                <THead><TR><TH>Booking</TH><TH>Guest</TH><TH>Rooms</TH><TH>Status</TH><TH className="text-right">Deposit</TH></TR></THead>
                <TBody>
                  {(arrivals.data?.items ?? []).length === 0 && <EmptyRow colSpan={5}>No arrivals today.</EmptyRow>}
                  {arrivals.data?.items.map((r) => (
                    <TR key={r.id} className="cursor-pointer" onClick={() => open(r.id)}>
                      <TD className="font-medium">{r.number}</TD><TD>{r.guestName}{r.corporateName && <div className="text-xs text-muted-foreground">{r.corporateName}</div>}</TD>
                      <TD>{r.rooms}{r.roomNumbers && <div className="text-xs text-muted-foreground">{r.roomNumbers}</div>}</TD>
                      <TD><Badge variant={STATUS_VARIANT[r.status]}>{STATUS_LABEL[r.status]}</Badge></TD>
                      <TD className="text-right tabular-nums">{formatMoney(r.depositBalance)}</TD>
                    </TR>
                  ))}
                </TBody>
              </Table>
            )}
          </CardContent>
        </Card>
      </div>
      {dialogs}
      <FolioDialog folioId={current?.folioId ?? null} stay={current} onClose={() => { setFolio(null); stays.refetch() }} />
    </>
  )
}
