import { useState } from 'react'
import { useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { CheckCircle2, Clock, MessageCircle, Phone, XCircle } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Textarea } from '@/components/ui/input'
import type { PublicBooking } from '@/features/online/types'
import { pget, ppost } from './api'
import { GuestShell, NotFound, longDate, money, when } from './shared'
import { PayDeposit } from './PayDeposit'

export function BookingView() {
  const { token = '' } = useParams()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['booking', token], queryFn: () => pget<PublicBooking>(`/bookings/${token}`), refetchInterval: (d) => (d.state.data?.state === 'Held' ? 30_000 : false) })
  const [cancelling, setCancelling] = useState(false)
  const [reason, setReason] = useState('')
  const cancel = useMutation({
    mutationFn: () => ppost<PublicBooking>(`/bookings/${token}/cancel`, { reason: reason || null }),
    onSuccess: (d) => { qc.setQueryData(['booking', token], d); setCancelling(false); toast.success('Your booking is cancelled') },
    onError: (e) => toast.error(e.message),
  })
  if (q.isLoading) return <GuestShell><div className="p-10 text-center text-muted-foreground">Loading…</div></GuestShell>
  if (q.error || !q.data) return <NotFound title="Booking not found" text="Check the link in your confirmation message, or contact the hotel." />
  const d = q.data; const b = d.booking
  const cur = d.currency
  return (
    <GuestShell>
      <main className="mx-auto max-w-2xl px-5 py-10">
        <p className="text-sm text-muted-foreground">{d.siteTitle}</p>
        <h1 className="display mt-1 text-4xl">Booking {b.number}</h1>
        <Status d={d} />
        {(d.state === 'Held' || (d.pay && d.state === 'Confirmed')) && (
          <section className="mt-6 rounded-2xl border-2 border-[var(--brand)] p-5">
            <h2 className="font-semibold">{d.state === 'Held' ? 'Pay the deposit to confirm' : 'Deposit still due'}</h2>
            <p className="mt-2 text-3xl font-semibold tabular-nums">{money(d.pay?.amountDue ?? b.depositRequired - b.depositPaid, cur)}</p>
            {d.pay && <PayDeposit token={token} pay={d.pay} currency={cur} />}
            <p className="mt-4 text-sm">{d.pay ? 'Or pay another way, quoting ' : 'Reference: '}<b className="select-all text-lg">{b.number}</b></p>
            {d.paymentInstructions && <p className="mt-2 whitespace-pre-line">{d.paymentInstructions}</p>}
            {d.holdUntil && <p className="mt-3 text-sm text-muted-foreground">We hold your rooms until {when(d.holdUntil)}. This page updates when the payment reaches us.</p>}
          </section>
        )}
        <section className="mt-8">
          <dl className="grid grid-cols-2 gap-4 text-sm">
            <div><dt className="text-muted-foreground">Arrival</dt><dd className="text-base font-medium">{longDate(b.arrival)}{b.eta ? `, about ${b.eta.slice(0, 5)}` : ''}</dd></div>
            <div><dt className="text-muted-foreground">Departure</dt><dd className="text-base font-medium">{longDate(b.departure)}</dd></div>
            <div><dt className="text-muted-foreground">Guest</dt><dd className="text-base font-medium">{b.guestName}</dd></div>
            <div><dt className="text-muted-foreground">Nights</dt><dd className="text-base font-medium">{b.nights}</dd></div>
          </dl>
          <ul className="mt-6 divide-y divide-border border-y border-border">
            {b.rooms.map((r, i) => (
              <li key={i} className="flex justify-between gap-4 py-3">
                <div><div className="font-medium">{r.roomType}</div><div className="text-sm text-muted-foreground">{r.ratePlan}{r.includesBreakfast ? ', breakfast included' : ''}; {r.adults} adult{r.adults === 1 ? '' : 's'}{r.children ? `, ${r.children} child${r.children === 1 ? '' : 'ren'}` : ''}</div></div>
                <div className="tabular-nums">{money(r.total, cur)}</div>
              </li>
            ))}
          </ul>
          <div className="mt-3 flex justify-between font-semibold"><span>Rooms</span><span className="tabular-nums">{money(b.total, cur)}</span></div>
          {b.depositPaid > 0 && <div className="mt-1 flex justify-between text-sm text-muted-foreground"><span>Paid</span><span className="tabular-nums">{money(b.depositPaid, cur)}</span></div>}
          {b.specialRequests && <p className="mt-4 text-sm"><span className="text-muted-foreground">Your note: </span>{b.specialRequests}</p>}
        </section>
        {b.canCancel && (
          <section className="mt-8">
            {!cancelling ? (
              <p className="text-sm text-muted-foreground">Free cancellation until {when(b.freeCancellationUntil)}. <button className="brand-text underline underline-offset-2" onClick={() => setCancelling(true)}>Cancel this booking</button></p>
            ) : (
              <form className="space-y-3 rounded-xl border border-border p-4" onSubmit={(e) => { e.preventDefault(); cancel.mutate() }}>
                <label className="block text-sm font-medium" htmlFor="why">Cancel booking {b.number}?</label>
                <Textarea id="why" rows={2} placeholder="Reason (optional)" value={reason} onChange={(e) => setReason(e.target.value)} />
                <div className="flex gap-2"><Button type="submit" variant="destructive" loading={cancel.isPending}>Cancel booking</Button><Button type="button" variant="ghost" onClick={() => setCancelling(false)}>Keep it</Button></div>
              </form>
            )}
          </section>
        )}
        {!b.canCancel && (b.status === 'Tentative' || b.status === 'Confirmed') && <p className="mt-8 text-sm text-muted-foreground">To change or cancel, contact us.</p>}
        <div className="mt-8 flex flex-wrap gap-2">
          {d.phone && <Button variant="outline" asChild><a href={`tel:${d.phone.replace(/\s/g, '')}`}><Phone />Call {d.phone}</a></Button>}
          {d.whatsApp && <Button variant="outline" asChild><a href={`https://wa.me/${d.whatsApp.replace(/\D/g, '').replace(/^0/, '233')}`}><MessageCircle />WhatsApp</a></Button>}
        </div>
      </main>
    </GuestShell>
  )
}

function Status({ d }: { d: PublicBooking }) {
  const s = d.state
  if (s === 'Held') return <p className="mt-3 flex items-center gap-2 text-[color:var(--sun)]"><Clock className="h-5 w-5" /><span className="font-medium text-foreground">Waiting for your deposit</span></p>
  if (s === 'Confirmed' || s === 'Completed') return <p className="mt-3 flex items-center gap-2 brand-text"><CheckCircle2 className="h-5 w-5" /><span className="font-medium">{s === 'Completed' ? 'Thank you for staying with us' : 'Confirmed. We look forward to welcoming you.'}</span></p>
  return (
    <div className="mt-3">
      <p className="flex items-center gap-2 text-muted-foreground"><XCircle className="h-5 w-5" /><span className="font-medium text-foreground">{s === 'Expired' ? 'Released: the deposit did not reach us in time' : 'Cancelled'}</span></p>
      {d.booking.cancelReason && s !== 'Expired' && <p className="mt-1 text-sm text-muted-foreground">{d.booking.cancelReason}</p>}
    </div>
  )
}
