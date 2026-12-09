import { useMemo, useState } from 'react'
import { useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import {
  AlarmClock, Bath, BedDouble, Car, Check, ClipboardCopy, Clock, ConciergeBell, LogOut, MessageCircle, Moon, Phone, ShoppingBag, ShowerHead, Sparkles, UtensilsCrossed, Wifi, Wrench,
} from 'lucide-react'
import { uuid } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Input, Textarea } from '@/components/ui/input'
import { Dialog, DialogContent } from '@/components/ui/dialog'
import type { MenuItem, PublicMenu, PublicPayOptions, PublicRequest } from '@/features/online/types'
import { pget, ppost, safeImage } from './api'
import { api } from '@/lib/api'
import { GuestShell, NotFound, Stepper, money, shortDate, when } from './shared'
import { PayDeposit } from './PayDeposit'
import { ItemDialog, unitPrice, type Line } from './QrMenu'

interface FolioLine { date: string; description: string; amount: number }
interface StayRequest { id: string; kind: Kind; details: string | null; requestedFor: string | null; status: 'New' | 'InProgress' | 'Done' | 'Declined' | 'Cancelled'; response: string | null; createdAt: string; handledAt: string | null }
interface GuideEntry { id: string; category: string; title: string; body: string; hours: string | null; phone: string | null; url: string | null }
interface PublicStay {
  guestName: string; roomNumber: string; roomType: string; arrival: string; departure: string; status: 'InHouse' | 'CheckedOut'; doNotDisturb: boolean; currency: string
  hotelName: string; accentColor: string | null; phone: string | null; whatsApp: string | null; wifiName: string | null; wifiPassword: string | null; checkoutTime: string | null
  folioNumber: string; balance: number; folio: FolioLine[]; payOptions: PublicPayOptions | null; requests: StayRequest[]; roomService: boolean; orders: PublicRequest[]; guide: GuideEntry[]
}
type Kind = 'Cleaning' | 'Towels' | 'Amenities' | 'Turndown' | 'Maintenance' | 'LateCheckout' | 'WakeUp' | 'Transport' | 'Concierge' | 'Checkout'

/** What a guest can ask for, in the order a stay usually needs them. `time`: asks when; `detail`: asks what (required when true). */
const ASKS: { kind: Kind; label: string; icon: typeof Bath; hint: string; time?: string; detail?: boolean | string }[] = [
  { kind: 'Cleaning', label: 'Clean my room', icon: Sparkles, hint: 'Housekeeping comes as soon as they can.', detail: 'Anything we should know? (optional)' },
  { kind: 'Towels', label: 'Fresh towels', icon: Bath, hint: 'Brought to your room.', detail: 'How many, or anything else? (optional)' },
  { kind: 'Amenities', label: 'Toiletries & extras', icon: ShowerHead, hint: 'Soap, toothbrush, pillows, an iron…', detail: true },
  { kind: 'Turndown', label: 'Turndown', icon: BedDouble, hint: 'Your room readied for the night.' },
  { kind: 'Maintenance', label: 'Something isn’t working', icon: Wrench, hint: 'Our maintenance team is told straight away.', detail: true },
  { kind: 'WakeUp', label: 'Wake-up call', icon: AlarmClock, hint: 'The front desk calls your room.', time: 'Wake me at' },
  { kind: 'Transport', label: 'Transport', icon: Car, hint: 'A taxi or airport transfer.', time: 'Pick me up at', detail: 'Where to? (optional)' },
  { kind: 'LateCheckout', label: 'Late check-out', icon: Clock, hint: 'Subject to availability; the desk confirms any charge.', time: 'Leave the room at' },
  { kind: 'Concierge', label: 'Ask the concierge', icon: ConciergeBell, hint: 'Restaurant bookings, tours, anything else.', detail: true },
  { kind: 'Checkout', label: 'Express check-out', icon: LogOut, hint: 'Tell us you are leaving; the desk settles the bill with you.', time: 'I will leave at' },
]
const labelOf = (k: Kind) => ASKS.find((a) => a.kind === k)?.label ?? k
const STATUS: Record<StayRequest['status'], string> = { New: 'Sent', InProgress: 'On it', Done: 'Done', Declined: 'Not possible', Cancelled: 'Cancelled' }

export function StayPage() {
  const { token = '' } = useParams()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['stay', token], queryFn: () => pget<PublicStay>(`/stay/${token}`), refetchInterval: (s) => (s.state.data?.status === 'InHouse' ? 20_000 : false) })
  const [ask, setAsk] = useState<(typeof ASKS)[number] | null>(null)
  const [menuOpen, setMenuOpen] = useState(false)
  const dnd = useMutation({
    mutationFn: (on: boolean) => api(`/api/public/stay/${token}/dnd`, { method: 'PUT', body: { on }, auth: false }),
    onSuccess: (_, on) => { void qc.invalidateQueries({ queryKey: ['stay', token] }); toast.success(on ? 'Do Not Disturb is on' : 'Do Not Disturb is off') },
    onError: (e) => toast.error(e.message),
  })
  const cancel = useMutation({
    mutationFn: (id: string) => ppost(`/stay/${token}/requests/${id}/cancel`),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['stay', token] }); toast.success('Request cancelled') },
    onError: (e) => toast.error(e.message),
  })

  if (q.isLoading) return <GuestShell><div className="p-10 text-center text-muted-foreground">Loading your stay…</div></GuestShell>
  if (q.error || !q.data) return <NotFound title="This link is not in use" text="Your stay page works while you are staying with us. Ask the front desk for a new link." />
  const d = q.data
  const inHouse = d.status === 'InHouse'
  const open = d.requests.filter((r) => r.status === 'New' || r.status === 'InProgress')

  return (
    <GuestShell accent={d.accentColor}>
      <header className="bg-[var(--brand)] px-5 pb-6 pt-7 text-white">
        <div className="mx-auto max-w-2xl">
          <p className="text-sm text-white/80">{d.hotelName}</p>
          <h1 className="display mt-1 text-5xl leading-none">Room {d.roomNumber}</h1>
          <p className="mt-3 text-white/90">
            {inHouse ? `Welcome, ${d.guestName.split(' ')[0]}.` : `Thank you for staying with us, ${d.guestName.split(' ')[0]}.`}{' '}
            {shortDate(d.arrival)} to {shortDate(d.departure)}{inHouse && d.checkoutTime ? `, check-out by ${d.checkoutTime}` : ''}.
          </p>
          {inHouse && (
            <button
              type="button" aria-pressed={d.doNotDisturb} disabled={dnd.isPending} onClick={() => dnd.mutate(!d.doNotDisturb)}
              className={`mt-5 inline-flex items-center gap-2 rounded-full border px-4 py-2 text-sm font-medium transition-colors ${d.doNotDisturb ? 'border-white bg-white text-[var(--brand)]' : 'border-white/50 text-white'}`}
            >
              <Moon className="h-4 w-4" />{d.doNotDisturb ? 'Do Not Disturb is on' : 'Do Not Disturb'}
            </button>
          )}
        </div>
      </header>

      <main className="mx-auto max-w-2xl px-5 pb-16">
        {(d.wifiName || d.phone || d.whatsApp) && <Essentials d={d} />}

        {inHouse && (
          <section className="mt-8" aria-labelledby="ask">
            <h2 id="ask" className="display text-2xl">How can we help?</h2>
            <div className="mt-4 grid grid-cols-2 gap-2 sm:grid-cols-3">
              {ASKS.map((a) => (
                <button key={a.kind} type="button" onClick={() => setAsk(a)} className="flex items-center gap-3 rounded-xl border border-border px-3 py-3 text-left text-sm font-medium hover:border-[var(--brand)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring">
                  <a.icon className="h-5 w-5 shrink-0 brand-text" />{a.label}
                </button>
              ))}
            </div>
          </section>
        )}

        {d.requests.length > 0 && (
          <section className="mt-8" aria-live="polite" aria-labelledby="mine">
            <h2 id="mine" className="text-sm font-semibold text-muted-foreground">{open.length > 0 ? `Your requests (${open.length} open)` : 'Your requests'}</h2>
            <ul className="mt-2 divide-y divide-border border-y border-border">
              {d.requests.map((r) => (
                <li key={r.id} className="flex items-start justify-between gap-3 py-3 text-sm">
                  <div className="min-w-0">
                    <div className="font-medium">{labelOf(r.kind)}{r.requestedFor ? `, ${when(r.requestedFor)}` : ''}</div>
                    {r.details && <div className="text-muted-foreground">{r.details}</div>}
                    {r.response && <div className="mt-0.5">{r.response}</div>}
                  </div>
                  <div className="flex shrink-0 flex-col items-end gap-1">
                    <span className={r.status === 'Done' || r.status === 'InProgress' ? 'brand-text font-medium' : r.status === 'Declined' ? 'text-destructive' : 'text-muted-foreground'}>{STATUS[r.status]}</span>
                    {r.status === 'New' && inHouse && <button type="button" className="text-xs text-muted-foreground underline underline-offset-2" onClick={() => cancel.mutate(r.id)}>Cancel</button>}
                  </div>
                </li>
              ))}
            </ul>
          </section>
        )}

        {(d.roomService || d.orders.length > 0) && (
          <section className="mt-10" aria-labelledby="rs">
            <div className="flex items-end justify-between gap-3">
              <h2 id="rs" className="display text-2xl">Room service</h2>
              {d.roomService && <Button variant="outline" onClick={() => setMenuOpen(true)}><UtensilsCrossed />See the menu</Button>}
            </div>
            {d.orders.length > 0 && (
              <ul className="mt-3 divide-y divide-border border-y border-border text-sm">
                {d.orders.map((o) => (
                  <li key={o.id} className="flex justify-between gap-3 py-2">
                    <span>{o.items.reduce((a, i) => a + i.qty, 0)} items, {money(o.estimatedTotal, d.currency)}</span>
                    <span className={o.status === 'Accepted' || o.status === 'Done' ? 'brand-text font-medium' : o.status === 'Pending' ? 'text-muted-foreground' : 'text-destructive'}>
                      {o.status === 'Pending' ? 'Waiting for the kitchen to confirm' : o.status === 'Accepted' ? 'Confirmed, on its way' : o.status === 'Done' ? 'Delivered' : o.rejectReason ?? 'Not taken'}
                    </span>
                  </li>
                ))}
              </ul>
            )}
          </section>
        )}

        <Bill d={d} token={token} />
        {d.guide.length > 0 && <Guide entries={d.guide} />}
      </main>

      {ask && <AskDialog token={token} ask={ask} departure={d.departure} onClose={() => setAsk(null)} />}
      {menuOpen && <RoomServiceDialog token={token} d={d} onClose={() => setMenuOpen(false)} />}
    </GuestShell>
  )
}

function Essentials({ d }: { d: PublicStay }) {
  const [copied, setCopied] = useState(false)
  const copy = async () => {
    try { await navigator.clipboard.writeText(d.wifiPassword ?? ''); setCopied(true); setTimeout(() => setCopied(false), 2000) } catch { toast.error('Copy did not work; type the password instead.') }
  }
  const wa = d.whatsApp?.replace(/\D/g, '').replace(/^0/, '233')
  return (
    <section className="tint -mx-5 mt-0 grid gap-4 px-5 py-5 sm:mx-0 sm:mt-6 sm:rounded-2xl sm:grid-cols-2">
      {d.wifiName && (
        <div className="flex items-start gap-3">
          <Wifi className="mt-0.5 h-5 w-5 shrink-0 brand-text" />
          <div className="min-w-0">
            <div className="text-sm text-muted-foreground">Wi-Fi</div>
            <div className="font-medium">{d.wifiName}</div>
            {d.wifiPassword && (
              <button type="button" onClick={copy} className="mt-0.5 inline-flex items-center gap-1.5 font-mono text-sm" aria-label="Copy the Wi-Fi password">
                {d.wifiPassword}{copied ? <Check className="h-4 w-4 brand-text" /> : <ClipboardCopy className="h-4 w-4 text-muted-foreground" />}
              </button>
            )}
          </div>
        </div>
      )}
      {(d.phone || wa) && (
        <div className="flex flex-wrap items-center gap-2">
          {d.phone && <Button asChild variant="outline" size="sm"><a href={`tel:${d.phone}`}><Phone />Call the front desk</a></Button>}
          {wa && <Button asChild variant="outline" size="sm"><a href={`https://wa.me/${wa}`} target="_blank" rel="noreferrer"><MessageCircle />WhatsApp</a></Button>}
        </div>
      )}
    </section>
  )
}

function Bill({ d, token }: { d: PublicStay; token: string }) {
  const [all, setAll] = useState(false)
  const lines = all ? d.folio : d.folio.slice(-8)
  return (
    <section className="mt-10" aria-labelledby="bill">
      <div className="flex items-end justify-between gap-3">
        <h2 id="bill" className="display text-2xl">Your bill</h2>
        <span className="text-sm text-muted-foreground">{d.folioNumber}</span>
      </div>
      {d.folio.length === 0 ? <p className="mt-3 text-muted-foreground">Nothing on your bill yet. Room nights are added each night.</p> : (
        <>
          {d.folio.length > 8 && !all && <button type="button" className="mt-2 text-sm underline underline-offset-2" onClick={() => setAll(true)}>Show all {d.folio.length} lines</button>}
          <ul className="mt-2 divide-y divide-border border-y border-border text-sm">
            {lines.map((l, i) => (
              <li key={i} className="flex justify-between gap-4 py-2">
                <span><span className="mr-2 text-muted-foreground tabular-nums">{shortDate(l.date)}</span>{l.description}</span>
                <span className={`shrink-0 tabular-nums ${l.amount < 0 ? 'brand-text' : ''}`}>{money(l.amount, d.currency)}</span>
              </li>
            ))}
          </ul>
        </>
      )}
      <div className="mt-3 flex items-baseline justify-between">
        <span className="font-semibold">{d.balance > 0.004 ? 'To pay' : d.balance < -0.004 ? 'In credit' : 'Settled'}</span>
        <span className="text-2xl font-semibold tabular-nums">{money(Math.abs(d.balance), d.currency)}</span>
      </div>
      {d.payOptions && (
        <div className="mt-4 rounded-2xl border-2 border-[var(--brand)] p-4">
          <p className="text-sm">Pay now and skip the queue at check-out. Anything you add later is settled when you leave.</p>
          <PayDeposit token={token} pay={d.payOptions} currency={d.currency} base={`/stay/${token}`} refresh={['stay', token]} />
        </div>
      )}
    </section>
  )
}

function Guide({ entries }: { entries: GuideEntry[] }) {
  const groups = useMemo(() => {
    const m = new Map<string, GuideEntry[]>()
    for (const e of entries) m.set(e.category, [...(m.get(e.category) ?? []), e])
    return [...m.entries()]
  }, [entries])
  const names: Record<string, string> = { Hotel: 'At the hotel', Dining: 'Eating and drinking', Wellness: 'Wellness', Transport: 'Getting around', Explore: 'Things to do nearby', Emergency: 'In an emergency' }
  return (
    <section className="mt-12" aria-labelledby="guide">
      <h2 id="guide" className="display text-2xl">Hotel guide</h2>
      {groups.map(([cat, list]) => (
        <div key={cat} className="mt-5">
          <h3 className="text-sm font-semibold text-muted-foreground">{names[cat] ?? cat}</h3>
          <div className="mt-1 divide-y divide-border border-y border-border">
            {list.map((e) => (
              <details key={e.id} className="group py-3">
                <summary className="flex cursor-pointer list-none items-center justify-between gap-3 font-medium">
                  <span>{e.title}</span>{e.hours && <span className="shrink-0 text-sm font-normal text-muted-foreground">{e.hours}</span>}
                </summary>
                <p className="mt-2 whitespace-pre-line text-sm">{e.body}</p>
                {(e.phone || e.url) && (
                  <div className="mt-2 flex flex-wrap gap-3 text-sm">
                    {e.phone && <a className="brand-text underline underline-offset-2" href={`tel:${e.phone}`}>{e.phone}</a>}
                    {e.url && <a className="brand-text underline underline-offset-2" href={e.url} target="_blank" rel="noreferrer">Website</a>}
                  </div>
                )}
              </details>
            ))}
          </div>
        </div>
      ))}
    </section>
  )
}

/** Local date-time for an input, rounded up to the next quarter hour. */
function soon(hours = 1) {
  const d = new Date(Date.now() + hours * 3600_000); d.setMinutes(Math.ceil(d.getMinutes() / 15) * 15, 0, 0)
  const x = new Date(d.getTime() - d.getTimezoneOffset() * 60_000)
  return x.toISOString().slice(0, 16)
}

function AskDialog({ token, ask, departure, onClose }: { token: string; ask: (typeof ASKS)[number]; departure: string; onClose: () => void }) {
  const qc = useQueryClient()
  const [id] = useState(uuid)
  const [details, setDetails] = useState('')
  const [at, setAt] = useState(() => (ask.kind === 'LateCheckout' || ask.kind === 'Checkout' ? `${departure}T${ask.kind === 'LateCheckout' ? '14:00' : '10:00'}` : ask.kind === 'WakeUp' ? soon(8) : soon()))
  const needsDetail = ask.detail === true
  const send = useMutation({
    mutationFn: () => ppost(`/stay/${token}/requests`, { id, kind: ask.kind, details: details.trim() || null, requestedFor: ask.time && at ? new Date(at).toISOString() : null }),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['stay', token] }); toast.success('Sent. We will be with you shortly.'); onClose() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={ask.label} description={ask.hint}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); send.mutate() }}>
          {ask.time && (
            <label className="block text-sm">
              <span className="mb-1 block font-medium">{ask.time}</span>
              <Input type="datetime-local" required value={at} onChange={(e) => setAt(e.target.value)} />
            </label>
          )}
          {ask.detail && (
            <Textarea rows={3} maxLength={500} required={needsDetail} autoFocus={!ask.time}
              placeholder={typeof ask.detail === 'string' ? ask.detail : ask.kind === 'Maintenance' ? 'What is not working? e.g. the air conditioning is not cooling' : 'Tell us what you need'}
              value={details} onChange={(e) => setDetails(e.target.value)} />
          )}
          <Button type="submit" size="lg" className="w-full" loading={send.isPending} disabled={needsDetail && !details.trim()}>Send request</Button>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function RoomServiceDialog({ token, d, onClose }: { token: string; d: PublicStay; onClose: () => void }) {
  const qc = useQueryClient()
  const menu = useQuery({ queryKey: ['stay-menu', token], queryFn: () => pget<PublicMenu>(`/stay/${token}/menu`) })
  const [cat, setCat] = useState<string | null>(null)
  const [item, setItem] = useState<MenuItem | null>(null)
  const [cart, setCart] = useState<Line[]>([])
  const [review, setReview] = useState(false)
  const [note, setNote] = useState('')
  const [id, setId] = useState(uuid)
  const send = useMutation({
    mutationFn: () => ppost(`/stay/${token}/orders`, { id, note: note.trim() || null, items: cart.map((l) => ({ productId: l.item.id, qty: l.qty, modifierIds: l.modifierIds, notes: l.notes || null })) }),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['stay', token] }); toast.success('Order sent. The kitchen confirms it shortly.'); setCart([]); setId(uuid()); onClose() },
    onError: (e) => toast.error(e.message),
  })
  const m = menu.data
  const current = cat ?? m?.categories[0]?.id ?? null
  const items = m?.items.filter((i) => i.categoryId === current) ?? []
  const count = cart.reduce((a, l) => a + l.qty, 0)
  const total = cart.reduce((a, l) => a + unitPrice(l) * l.qty, 0)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={review ? 'Your order' : 'Room service'} description={review ? `To room ${d.roomNumber}, charged to your bill.` : 'Choose dishes and drinks; we bring them to your room.'}>
        {menu.isLoading && <p className="text-muted-foreground">Loading the menu…</p>}
        {menu.error && <p className="text-destructive">{menu.error.message}</p>}
        {m && !review && (
          <>
            <nav className="-mx-1 flex gap-2 overflow-x-auto px-1 pb-1">
              {m.categories.map((c) => (
                <button key={c.id} type="button" onClick={() => setCat(c.id)} className={`whitespace-nowrap rounded-full px-3 py-1 text-sm ${c.id === current ? 'bg-[var(--brand)] text-white' : 'bg-secondary'}`}>{c.name}</button>
              ))}
            </nav>
            <div className="max-h-[50dvh] divide-y divide-border overflow-y-auto">
              {items.map((i) => {
                const img = safeImage(i.imageUrl)
                return (
                  <button key={i.id} type="button" disabled={i.soldOut} onClick={() => setItem(i)} className="flex w-full gap-3 py-3 text-left disabled:opacity-50">
                    <div className="min-w-0 flex-1">
                      <div className="font-medium">{i.name}</div>
                      {i.description && <p className="line-clamp-2 text-sm text-muted-foreground">{i.description}</p>}
                      <div className="text-sm font-semibold tabular-nums">{i.soldOut ? 'Sold out' : money(i.price, d.currency)}</div>
                    </div>
                    {img && <img src={img} alt="" loading="lazy" className="h-16 w-16 shrink-0 rounded-lg object-cover" />}
                  </button>
                )
              })}
              {items.length === 0 && <p className="py-6 text-center text-muted-foreground">Nothing in this section right now.</p>}
            </div>
            <Button size="lg" className="w-full justify-between" disabled={count === 0} onClick={() => setReview(true)}>
              <span className="flex items-center gap-2"><ShoppingBag />Review order ({count})</span><span className="tabular-nums">{money(total, d.currency)}</span>
            </Button>
          </>
        )}
        {review && (
          <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); send.mutate() }}>
            <ul className="divide-y divide-border">
              {cart.map((l) => (
                <li key={l.key} className="flex items-center gap-3 py-2 text-sm">
                  <span className="min-w-0 flex-1 font-medium">{l.item.name}</span>
                  <Stepper label={l.item.name} value={l.qty} max={20} onChange={(v) => setCart(v === 0 ? cart.filter((x) => x.key !== l.key) : cart.map((x) => (x.key === l.key ? { ...x, qty: v } : x)))} />
                  <span className="w-20 text-right tabular-nums">{money(unitPrice(l) * l.qty, d.currency)}</span>
                </li>
              ))}
            </ul>
            <div className="flex justify-between font-semibold"><span>Estimated total</span><span className="tabular-nums">{money(total, d.currency)}</span></div>
            <Textarea rows={2} maxLength={250} placeholder="A note for the kitchen or the waiter (optional)" value={note} onChange={(e) => setNote(e.target.value)} />
            <div className="flex gap-2">
              <Button type="button" variant="outline" onClick={() => setReview(false)}>Add more</Button>
              <Button type="submit" className="flex-1" loading={send.isPending} disabled={cart.length === 0}>Send order</Button>
            </div>
          </form>
        )}
        {item && <ItemDialog item={item} currency={d.currency} onClose={() => setItem(null)} onAdd={(l) => { setCart([...cart, l]); setItem(null) }} />}
      </DialogContent>
    </Dialog>
  )
}
