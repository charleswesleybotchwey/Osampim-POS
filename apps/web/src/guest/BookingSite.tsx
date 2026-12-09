import { useMemo, useRef, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { useMutation, useQuery } from '@tanstack/react-query'
import { toast } from 'sonner'
import { BedDouble, Coffee, MapPin, MessageCircle, Phone, Users } from 'lucide-react'
import { ApiError } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import type { EnquiryKind, OnlineOffer, OnlineRatePlan, OnlineRoomType, OnlineSearchResult, PublicSite } from '@/features/online/types'
import { pget, ppost, safeImage } from './api'
import { GuestShell, NotFound, Stepper, isoDay, longDate, money, plusDays } from './shared'

type Pick = Record<string, number>   // `${roomTypeId}|${ratePlanId}` → rooms
const key = (o: { roomTypeId: string; ratePlanId: string }) => `${o.roomTypeId}|${o.ratePlanId}`

export function BookingSite() {
  const [params, setParams] = useSearchParams()
  const branch = params.get('branch') ?? undefined
  const site = useQuery({ queryKey: ['site', branch], queryFn: () => pget<PublicSite>('/site', { branch }) })
  if (site.isLoading) return <GuestShell><div className="p-10 text-center text-muted-foreground">Loading…</div></GuestShell>
  if (site.error || !site.data) return <NotFound title="Online booking is not available" text="Please call or message the hotel to book." />
  const s = site.data
  return (
    <GuestShell accent={s.accentColor}>
      <Hero site={s} onBranch={(code) => setParams({ branch: code })} />
      {s.bookingEnabled ? <Booking site={s} /> : (
        <section className="mx-auto max-w-5xl px-5 py-10 text-muted-foreground">Rooms are booked by phone for now. Use the form below or call us.</section>
      )}
      <About site={s} />
      {s.enquiriesEnabled && <EnquiryForm site={s} />}
      <footer className="border-t border-border py-8 text-center text-sm text-muted-foreground">{s.title}{s.address ? `, ${s.address}` : ''}</footer>
    </GuestShell>
  )
}

function Hero({ site, onBranch }: { site: PublicSite; onBranch: (code: string) => void }) {
  const photo = safeImage(site.heroImageUrl)
  return (
    <header className="relative isolate">
      <div className="relative h-[52vh] min-h-80 w-full overflow-hidden bg-[var(--brand)]">
        {photo && <img src={photo} alt="" className="absolute inset-0 h-full w-full object-cover" />}
        <div className="hero-shade absolute inset-0" />
        <div className="absolute inset-x-0 top-0 flex items-center justify-end gap-2 p-4 text-sm text-white">
          {site.branches.length > 1 && (
            <select aria-label="Choose the hotel" className="rounded-full bg-black/35 px-3 py-1.5 text-white backdrop-blur" value={site.branchCode} onChange={(e) => onBranch(e.target.value)}>
              {site.branches.map((b) => <option key={b.code} value={b.code} className="text-black">{b.name}</option>)}
            </select>
          )}
          {site.phone && <a href={`tel:${site.phone.replace(/\s/g, '')}`} className="flex items-center gap-1.5 rounded-full bg-black/35 px-3 py-1.5 backdrop-blur"><Phone className="h-4 w-4" />{site.phone}</a>}
          {site.whatsApp && <a href={`https://wa.me/${whatsapp(site.whatsApp)}`} className="flex items-center gap-1.5 rounded-full bg-black/35 px-3 py-1.5 backdrop-blur"><MessageCircle className="h-4 w-4" />WhatsApp</a>}
        </div>
        <div className="rise absolute inset-x-0 bottom-0 mx-auto max-w-5xl px-5 pb-16 text-white">
          <h1 className="display text-5xl leading-[1.05] sm:text-7xl">{site.title}</h1>
          {site.tagline && <p className="mt-3 max-w-xl text-lg text-white/90">{site.tagline}</p>}
        </div>
      </div>
    </header>
  )
}

const whatsapp = (n: string) => { const d = n.replace(/\D/g, ''); return d.length === 10 && d.startsWith('0') ? '233' + d.slice(1) : d }

function Booking({ site }: { site: PublicSite }) {
  const navigate = useNavigate()
  const today = isoDay(new Date())
  const [q, setQ] = useState({ arrival: plusDays(today, 1), departure: plusDays(today, 3), adults: 2, children: 0 })
  const [asked, setAsked] = useState<typeof q | null>(null)
  const [pick, setPick] = useState<Pick>({})
  const checkout = useRef<HTMLDivElement>(null)
  const search = useQuery({
    queryKey: ['rooms', site.branchCode, asked], enabled: !!asked,
    queryFn: () => pget<OnlineSearchResult>('/rooms', { branch: site.branchCode, ...asked! }),
  })
  const r = search.data
  const chosen = useMemo(() => (r ? r.offers.filter((o) => (pick[key(o)] ?? 0) > 0).map((o) => ({ o, n: pick[key(o)] })) : []), [r, pick])
  const rooms = chosen.reduce((a, c) => a + c.n, 0)
  const total = chosen.reduce((a, c) => a + c.o.grandTotal * c.n, 0)
  const deposit = chosen.reduce((a, c) => a + c.o.deposit * c.n, 0)

  return (
    <>
      <form className="relative z-10 mx-auto -mt-10 grid max-w-5xl grid-cols-2 gap-3 rounded-2xl border border-border bg-white p-4 shadow-[0_18px_40px_-24px_rgb(0_0_0/0.45)] sm:grid-cols-[1fr_1fr_auto_auto_auto] sm:items-end sm:mx-5 lg:mx-auto"
        onSubmit={(e) => { e.preventDefault(); setPick({}); setAsked({ ...q }) }}>
        <Field label="Arrival"><Input type="date" required min={today} value={q.arrival} onChange={(e) => setQ({ ...q, arrival: e.target.value, departure: e.target.value >= q.departure ? plusDays(e.target.value, 1) : q.departure })} /></Field>
        <Field label="Departure"><Input type="date" required min={plusDays(q.arrival, 1)} value={q.departure} onChange={(e) => setQ({ ...q, departure: e.target.value })} /></Field>
        <Field label="Adults per room"><div><Stepper label="adults" value={q.adults} min={1} max={6} onChange={(v) => setQ({ ...q, adults: v })} /></div></Field>
        <Field label="Children"><div><Stepper label="children" value={q.children} max={6} onChange={(v) => setQ({ ...q, children: v })} /></div></Field>
        <Button type="submit" size="lg" className="col-span-2 sm:col-span-1" loading={search.isFetching}>See rooms</Button>
      </form>

      <section className="mx-auto max-w-5xl px-5 py-10" aria-live="polite">
        {!asked && <p className="text-muted-foreground">Choose your dates to see the rooms free and their prices.</p>}
        {search.error && <p className="text-destructive">{(search.error as Error).message}</p>}
        {r && (
          <>
            <h2 className="display text-3xl">{r.nights} night{r.nights === 1 ? '' : 's'}, {longDate(r.arrival)} to {longDate(r.departure)}</h2>
            {r.notices.map((n) => <p key={n} className="mt-2 text-muted-foreground">{n}</p>)}
            <div className="mt-6 divide-y divide-border">
              {r.roomTypes.map((t) => (
                <RoomRow key={t.id} type={t} plans={r.plans} offers={r.offers.filter((o) => o.roomTypeId === t.id)} nights={r.nights} currency={site.currency} pick={pick}
                  onPick={(o, n) => setPick({ ...pick, [key(o)]: n })} />
              ))}
            </div>
          </>
        )}
      </section>

      {rooms > 0 && r && (
        <>
          <div className="sticky bottom-0 z-20 border-t border-border bg-white/95 backdrop-blur">
            <div className="mx-auto flex max-w-5xl items-center justify-between gap-3 px-5 py-3">
              <div className="text-sm"><b>{rooms} room{rooms === 1 ? '' : 's'}</b>, {money(total, site.currency)}{deposit > 0 && <span className="text-muted-foreground"> · deposit {money(deposit, site.currency)}</span>}</div>
              <Button onClick={() => checkout.current?.scrollIntoView({ behavior: 'smooth' })}>Enter your details</Button>
            </div>
          </div>
          <div ref={checkout}>
            <Checkout site={site} result={r} party={asked!} chosen={chosen} total={total} deposit={deposit} onBooked={(token) => navigate(`/book/b/${token}`)} />
          </div>
        </>
      )}
    </>
  )
}

function RoomRow({ type, plans, offers, nights, currency, pick, onPick }: {
  type: OnlineRoomType; plans: OnlineRatePlan[]; offers: OnlineOffer[]; nights: number; currency: string; pick: Pick; onPick: (o: OnlineOffer, n: number) => void
}) {
  const photos = type.photos.map(safeImage).filter(Boolean) as string[]
  const [shown, setShown] = useState(0)
  const free = offers[0]?.available ?? 0
  const taken = offers.reduce((a, o) => a + (pick[key(o)] ?? 0), 0)
  return (
    <article className="grid gap-5 py-7 md:grid-cols-[minmax(0,5fr)_minmax(0,7fr)]">
      <div>
        <div className="aspect-[4/3] overflow-hidden rounded-xl bg-secondary">
          {photos.length > 0 ? <img src={photos[shown]} alt={type.name} className="h-full w-full object-cover" loading="lazy" />
            : <div className="flex h-full items-center justify-center text-muted-foreground"><BedDouble className="h-10 w-10" /></div>}
        </div>
        {photos.length > 1 && (
          <div className="mt-2 flex gap-2">{photos.map((p, i) => (
            <button key={p} type="button" onClick={() => setShown(i)} className={`h-12 w-16 overflow-hidden rounded-md border-2 ${i === shown ? 'border-[var(--brand)]' : 'border-transparent'}`} aria-label={`Photo ${i + 1}`}>
              <img src={p} alt="" className="h-full w-full object-cover" loading="lazy" />
            </button>))}</div>
        )}
      </div>
      <div>
        <h3 className="display text-2xl">{type.name}</h3>
        <p className="mt-1 flex flex-wrap items-center gap-x-4 gap-y-1 text-sm text-muted-foreground">
          {type.bedType && <span className="flex items-center gap-1"><BedDouble className="h-4 w-4" />{type.bedType} bed</span>}
          <span className="flex items-center gap-1"><Users className="h-4 w-4" />Up to {type.maxOccupancy} guests</span>
          {free > 0 && free <= 3 && <span className="font-medium text-[color:var(--sun)]">{free} left</span>}
        </p>
        {type.description && <p className="mt-3 max-w-prose leading-relaxed">{type.description}</p>}
        {type.amenities.length > 0 && <p className="mt-2 text-sm text-muted-foreground">{type.amenities.join(', ')}</p>}
        <div className="mt-4 space-y-3">
          {free === 0 && <p className="rounded-lg bg-secondary px-4 py-3 text-sm">Fully booked on these dates.</p>}
          {free > 0 && offers.map((o) => {
            const plan = plans.find((p) => p.id === o.ratePlanId)!
            const n = pick[key(o)] ?? 0
            return (
              <div key={key(o)} className={`flex flex-wrap items-center justify-between gap-3 rounded-xl border px-4 py-3 ${n > 0 ? 'tint border-[var(--brand)]' : 'border-border'}`}>
                <div className="min-w-0">
                  <div className="font-medium">{plan.name}{plan.includesBreakfast && <span className="ml-2 inline-flex items-center gap-1 text-sm font-normal text-muted-foreground"><Coffee className="h-3.5 w-3.5" />breakfast included</span>}</div>
                  <div className="text-sm text-muted-foreground">
                    {plan.freeCancellationHours > 0 ? `Free cancellation until ${plan.freeCancellationHours} hours before arrival` : 'Not refundable'}
                    {plan.depositPercent > 0 ? `; ${plan.depositPercent}% deposit to confirm` : '; nothing to pay now'}
                  </div>
                </div>
                <div className="flex items-center gap-4">
                  <div className="text-right">
                    <div className="text-lg font-semibold tabular-nums">{money(o.grandTotal, currency)}</div>
                    <div className="text-xs text-muted-foreground">{nights} night{nights === 1 ? '' : 's'}{o.taxTotal > 0 ? ', taxes included' : ''}</div>
                  </div>
                  <Stepper label={`${type.name} rooms`} value={n} max={Math.min(5, n + free - taken)} onChange={(v) => onPick(o, v)} />
                </div>
              </div>
            )
          })}
        </div>
      </div>
    </article>
  )
}

function Checkout({ site, result, party, chosen, total, deposit, onBooked }: {
  site: PublicSite; result: OnlineSearchResult; party: { adults: number; children: number }; chosen: { o: OnlineOffer; n: number }[]; total: number; deposit: number; onBooked: (token: string) => void
}) {
  const [g, setG] = useState({ fullName: '', phone: '', email: '', nationality: '', eta: '', specialRequests: '', website: '', acceptTerms: false })
  const book = useMutation({
    mutationFn: () => ppost<{ token: string; number: string; status: string }>('/bookings', {
      branch: site.branchCode, arrival: result.arrival, departure: result.departure,
      rooms: chosen.map(({ o, n }) => ({ roomTypeId: o.roomTypeId, ratePlanId: o.ratePlanId, adults: party.adults, children: party.children, quantity: n })),
      guest: { fullName: g.fullName, phone: g.phone || null, email: g.email || null, nationality: g.nationality || null },
      specialRequests: g.specialRequests || null, eta: g.eta ? `${g.eta}:00` : null, acceptTerms: g.acceptTerms, website: g.website || null,
    }),
    onSuccess: (r) => onBooked(r.token),
    onError: (e) => toast.error(e instanceof ApiError && e.status === 429 ? 'Too many attempts. Wait a minute and try again.' : e.message),
  })
  return (
    <section className="tint">
      <form className="mx-auto max-w-3xl px-5 py-12" onSubmit={(e) => { e.preventDefault(); book.mutate() }}>
        <h2 className="display text-3xl">Your details</h2>
        <p className="mt-2 text-muted-foreground">We send the confirmation to your e-mail, or by SMS if you give only a phone number.</p>
        <div className="mt-6 grid gap-4 sm:grid-cols-2">
          <Field label="Full name" className="sm:col-span-2"><Input required autoComplete="name" value={g.fullName} onChange={(e) => setG({ ...g, fullName: e.target.value })} /></Field>
          <Field label="Phone"><Input type="tel" autoComplete="tel" value={g.phone} onChange={(e) => setG({ ...g, phone: e.target.value })} /></Field>
          <Field label="E-mail"><Input type="email" autoComplete="email" value={g.email} onChange={(e) => setG({ ...g, email: e.target.value })} /></Field>
          <Field label="Nationality"><Input value={g.nationality} onChange={(e) => setG({ ...g, nationality: e.target.value })} /></Field>
          <Field label="Expected arrival time"><Input type="time" value={g.eta} onChange={(e) => setG({ ...g, eta: e.target.value })} /></Field>
          <Field label="Anything we should know?" className="sm:col-span-2"><Textarea rows={3} maxLength={1000} value={g.specialRequests} onChange={(e) => setG({ ...g, specialRequests: e.target.value })} /></Field>
          <label className="hp" aria-hidden="true">Website<input tabIndex={-1} autoComplete="off" value={g.website} onChange={(e) => setG({ ...g, website: e.target.value })} /></label>
        </div>
        <div className="mt-6 rounded-xl border border-border bg-white p-4">
          <ul className="space-y-1 text-sm">
            {chosen.map(({ o, n }) => (
              <li key={key(o)} className="flex justify-between gap-4"><span>{n} × {result.roomTypes.find((t) => t.id === o.roomTypeId)?.name}, {result.plans.find((p) => p.id === o.ratePlanId)?.name}</span><span className="tabular-nums">{money(o.grandTotal * n, site.currency)}</span></li>
            ))}
          </ul>
          <div className="mt-3 flex justify-between border-t border-border pt-3 font-semibold"><span>Total for the stay</span><span className="tabular-nums">{money(total, site.currency)}</span></div>
          {deposit > 0 && <p className="mt-2 text-sm text-muted-foreground">To confirm, pay a deposit of {money(deposit, site.currency)} within {site.holdHours} hours; we hold the rooms until then. {site.paymentInstructions}</p>}
        </div>
        {site.terms && <details className="mt-4 text-sm"><summary className="cursor-pointer brand-text">Booking terms</summary><p className="mt-2 whitespace-pre-line text-muted-foreground">{site.terms}</p></details>}
        <label className="mt-4 flex items-start gap-2 text-sm"><input type="checkbox" className="mt-1" checked={g.acceptTerms} onChange={(e) => setG({ ...g, acceptTerms: e.target.checked })} required /> I accept the booking terms and the cancellation rules shown with each rate.</label>
        <Button type="submit" size="lg" className="mt-6 w-full sm:w-auto" loading={book.isPending}>Book {chosen.reduce((a, c) => a + c.n, 0) === 1 ? 'the room' : 'the rooms'}</Button>
      </form>
    </section>
  )
}

function About({ site }: { site: PublicSite }) {
  if (!site.about && !site.address) return null
  return (
    <section className="mx-auto grid max-w-5xl gap-8 px-5 py-12 md:grid-cols-[2fr_1fr]">
      <div>
        <h2 className="display text-3xl">About {site.title}</h2>
        {site.about && <p className="mt-4 max-w-prose whitespace-pre-line leading-relaxed">{site.about}</p>}
      </div>
      <div className="space-y-2 text-sm">
        {site.address && <p className="flex gap-2"><MapPin className="mt-0.5 h-4 w-4 shrink-0 brand-text" />{site.address}</p>}
        {site.phone && <p className="flex gap-2"><Phone className="mt-0.5 h-4 w-4 shrink-0 brand-text" /><a href={`tel:${site.phone.replace(/\s/g, '')}`}>{site.phone}</a></p>}
        {site.email && <p className="pl-6"><a className="brand-text underline-offset-2 hover:underline" href={`mailto:${site.email}`}>{site.email}</a></p>}
      </div>
    </section>
  )
}

function EnquiryForm({ site }: { site: PublicSite }) {
  const [f, setF] = useState({ kind: 'Event' as EnquiryKind, name: '', phone: '', email: '', eventDate: '', guests: '', message: '', website: '' })
  const [sent, setSent] = useState(false)
  const send = useMutation({
    mutationFn: () => ppost('/enquiries', { branch: site.branchCode, kind: f.kind, name: f.name, phone: f.phone || null, email: f.email || null, eventDate: f.eventDate || null,
      guests: f.guests ? Number(f.guests) : null, message: f.message, website: f.website || null }),
    onSuccess: () => setSent(true), onError: (e) => toast.error(e.message),
  })
  return (
    <section className="border-t border-border">
      <div className="mx-auto max-w-3xl px-5 py-12">
        <h2 className="display text-3xl">Weddings, meetings and groups</h2>
        {sent ? <p className="mt-4">Thank you. We have your message and will reply within a working day.</p> : (
          <form className="mt-6 grid gap-4 sm:grid-cols-2" onSubmit={(e) => { e.preventDefault(); send.mutate() }}>
            <Field label="What is it about?" className="sm:col-span-2">
              <Select value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value as EnquiryKind })}>
                <option value="Event">An event (wedding, party, conference)</option><option value="Group">A group stay</option><option value="General">Something else</option>
              </Select>
            </Field>
            <Field label="Your name"><Input required value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
            <Field label="Phone"><Input type="tel" value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} /></Field>
            <Field label="E-mail"><Input type="email" value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} /></Field>
            <div className="grid grid-cols-2 gap-3">
              <Field label="Date"><Input type="date" value={f.eventDate} onChange={(e) => setF({ ...f, eventDate: e.target.value })} /></Field>
              <Field label="Guests"><Input type="number" min={1} value={f.guests} onChange={(e) => setF({ ...f, guests: e.target.value })} /></Field>
            </div>
            <Field label="Tell us what you need" className="sm:col-span-2"><Textarea required rows={4} maxLength={2000} value={f.message} onChange={(e) => setF({ ...f, message: e.target.value })} /></Field>
            <label className="hp" aria-hidden="true">Website<input tabIndex={-1} autoComplete="off" value={f.website} onChange={(e) => setF({ ...f, website: e.target.value })} /></label>
            <div className="sm:col-span-2"><Button type="submit" loading={send.isPending}>Send enquiry</Button></div>
          </form>
        )}
      </div>
    </section>
  )
}
