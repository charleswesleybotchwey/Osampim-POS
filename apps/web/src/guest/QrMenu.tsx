import { useEffect, useMemo, useState } from 'react'
import { useParams } from 'react-router-dom'
import { useMutation, useQueries, useQuery } from '@tanstack/react-query'
import { toast } from 'sonner'
import { BellRing, Receipt, ShoppingBag, UtensilsCrossed } from 'lucide-react'
import { ApiError } from '@/lib/api'
import { uuid } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Input, Textarea } from '@/components/ui/input'
import { Dialog, DialogContent } from '@/components/ui/dialog'
import type { MenuItem, PublicQr, PublicRequest, RequestKind } from '@/features/online/types'
import { pget, ppost, remember, safeImage } from './api'
import { GuestShell, NotFound, Stepper, money } from './shared'

export type Line = { key: string; item: MenuItem; qty: number; modifierIds: string[]; notes: string }
type Sent = { id: string; key: string; kind: RequestKind; at: string }

export const unitPrice = (l: { item: MenuItem; modifierIds: string[] }) =>
  l.item.price + l.item.groups.flatMap((g) => g.options).filter((o) => l.modifierIds.includes(o.id)).reduce((a, o) => a + o.priceDelta, 0)

export function QrMenu() {
  const { token = '' } = useParams()
  const qr = useQuery({ queryKey: ['qr', token], queryFn: () => pget<PublicQr>(`/qr/${token}`) })
  const [cat, setCat] = useState<string | null>(null)
  const [open, setOpen] = useState<MenuItem | null>(null)
  const [cart, setCart] = useState<Line[]>([])
  const [showCart, setShowCart] = useState(false)
  const [sent, setSent] = useState<Sent[]>(() => (remember<Sent[]>(`qr:${token}`) ?? []).filter((s) => Date.now() - new Date(s.at).getTime() < 6 * 3600_000))
  useEffect(() => { remember(`qr:${token}`, sent) }, [sent, token])

  const statuses = useQueries({
    queries: sent.map((s) => ({
      queryKey: ['qr-req', s.id], queryFn: () => pget<PublicRequest>(`/qr/${token}/requests/${s.id}`, { k: s.key }),
      refetchInterval: (q: { state: { data?: PublicRequest } }) => (q.state.data && q.state.data.status !== 'Pending' ? false : 10_000),
    })),
  })
  const call = useMutation({
    mutationFn: (kind: RequestKind) => ppost<{ id: string; key: string }>(`/qr/${token}/requests`, { kind }),
    onSuccess: (r, kind) => { if (!sent.some((s) => s.id === r.id)) setSent([{ id: r.id, key: r.key, kind, at: new Date().toISOString() }, ...sent]); toast.success(kind === 'Bill' ? 'We are bringing your bill' : 'A waiter is on the way') },
    onError: (e) => toast.error(e.message),
  })

  const menu = qr.data?.menu
  const categories = useMemo(() => menu?.categories ?? [], [menu])
  if (qr.isLoading) return <GuestShell><div className="p-10 text-center text-muted-foreground">Loading the menu…</div></GuestShell>
  if (qr.error || !qr.data || !menu) return <NotFound title="This code is not in use" text="Please ask a member of staff for the menu." />
  const d = qr.data
  const current = cat ?? categories[0]?.id ?? null
  const items = menu.items.filter((i) => i.categoryId === current)
  const count = cart.reduce((a, l) => a + l.qty, 0)
  const total = cart.reduce((a, l) => a + unitPrice(l) * l.qty, 0)

  return (
    <GuestShell accent={d.accentColor}>
      <header className="bg-[var(--brand)] px-5 pb-5 pt-6 text-white">
        <p className="text-sm text-white/80">{d.siteTitle}, {d.outletName}</p>
        <h1 className="display mt-1 text-3xl">{d.kind === 'Table' ? d.label : 'Order to collect'}</h1>
        {!d.ordering && <p className="mt-2 text-sm text-white/90">Browse the menu, then order through your waiter.</p>}
        <div className="mt-4 flex gap-2">
          {d.kind === 'Table' && <Button size="sm" variant="secondary" loading={call.isPending && call.variables === 'CallWaiter'} onClick={() => call.mutate('CallWaiter')}><BellRing />Call a waiter</Button>}
          {d.kind === 'Table' && <Button size="sm" variant="secondary" loading={call.isPending && call.variables === 'Bill'} onClick={() => call.mutate('Bill')}><Receipt />Ask for the bill</Button>}
        </div>
      </header>

      {sent.length > 0 && (
        <section className="border-b border-border px-5 py-3" aria-live="polite">
          {sent.map((s, i) => <RequestLine key={s.id} s={s} r={statuses[i]?.data} currency={d.currency} />)}
        </section>
      )}

      <nav className="sticky top-0 z-10 flex gap-2 overflow-x-auto border-b border-border bg-white px-5 py-3">
        {categories.map((c) => (
          <button key={c.id} onClick={() => setCat(c.id)} className={`whitespace-nowrap rounded-full px-4 py-1.5 text-sm ${c.id === current ? 'bg-[var(--brand)] text-white' : 'bg-secondary'}`}>{c.name}</button>
        ))}
      </nav>

      <main className="pb-28">
        {items.map((i) => {
          const img = safeImage(i.imageUrl)
          return (
            <button key={i.id} disabled={i.soldOut} onClick={() => (d.ordering ? setOpen(i) : undefined)} className="flex w-full gap-4 border-b border-border px-5 py-4 text-left disabled:opacity-50">
              <div className="min-w-0 flex-1">
                <div className="font-medium">{i.name}</div>
                {i.description && <p className="mt-0.5 line-clamp-2 text-sm text-muted-foreground">{i.description}</p>}
                <div className="mt-1 text-sm font-semibold tabular-nums">{i.soldOut ? 'Sold out' : money(i.price, d.currency)}</div>
              </div>
              {img ? <img src={img} alt="" loading="lazy" className="h-20 w-20 shrink-0 rounded-lg object-cover" /> : null}
            </button>
          )
        })}
        {items.length === 0 && <p className="px-5 py-10 text-center text-muted-foreground"><UtensilsCrossed className="mx-auto mb-2 h-6 w-6" />Nothing in this section right now.</p>}
      </main>

      {count > 0 && (
        <div className="fixed inset-x-0 bottom-0 z-20 p-4">
          <Button size="xl" className="w-full justify-between shadow-lg" onClick={() => setShowCart(true)}><span className="flex items-center gap-2"><ShoppingBag />Your order ({count})</span><span className="tabular-nums">{money(total, d.currency)}</span></Button>
        </div>
      )}
      {open && <ItemDialog item={open} currency={d.currency} onClose={() => setOpen(null)} onAdd={(l) => { setCart([...cart, l]); setOpen(null) }} />}
      {showCart && (
        <CartDialog qr={d} token={token} cart={cart} setCart={setCart} total={total} onClose={() => setShowCart(false)}
          onSent={(r) => { setSent([{ id: r.id, key: r.key, kind: 'Order', at: new Date().toISOString() }, ...sent]); setCart([]); setShowCart(false) }} />
      )}
    </GuestShell>
  )
}

function RequestLine({ s, r, currency }: { s: Sent; r?: PublicRequest; currency: string }) {
  const what = s.kind === 'Order' ? `Order${r ? ` of ${r.items.reduce((a, i) => a + i.qty, 0)} items, ${money(r.estimatedTotal, currency)}` : ''}` : s.kind === 'Bill' ? 'Bill requested' : 'Waiter called'
  const status = !r ? 'Sending…' : r.status === 'Pending' ? (s.kind === 'Order' ? 'Waiting for staff to confirm' : 'On the way')
    : r.status === 'Accepted' ? `Confirmed${r.orderNumber ? ` on bill ${r.orderNumber}` : ''}` : r.status === 'Done' ? 'Done' : r.rejectReason ?? 'Not taken'
  return (
    <div className="flex justify-between gap-3 py-1 text-sm">
      <span>{what}</span>
      <span className={r?.status === 'Accepted' || r?.status === 'Done' ? 'brand-text font-medium' : r?.status === 'Rejected' || r?.status === 'Expired' ? 'text-destructive' : 'text-muted-foreground'}>{status}</span>
    </div>
  )
}

export function ItemDialog({ item, currency, onClose, onAdd }: { item: MenuItem; currency: string; onClose: () => void; onAdd: (l: Line) => void }) {
  const [chosen, setChosen] = useState<string[]>(() => item.groups.filter((g) => g.minSelect > 0 && g.maxSelect === 1).map((g) => g.options[0].id))
  const [qty, setQty] = useState(1)
  const [notes, setNotes] = useState('')
  const missing = item.groups.find((g) => g.options.filter((o) => chosen.includes(o.id)).length < g.minSelect)
  const toggle = (gid: string, oid: string) => {
    const g = item.groups.find((x) => x.id === gid)!
    const inGroup = chosen.filter((c) => g.options.some((o) => o.id === c))
    if (g.maxSelect === 1) setChosen([...chosen.filter((c) => !inGroup.includes(c)), oid])
    else if (chosen.includes(oid)) setChosen(chosen.filter((c) => c !== oid))
    else if (inGroup.length < g.maxSelect) setChosen([...chosen, oid])
  }
  const img = safeImage(item.imageUrl)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={item.name} description={item.description ?? undefined}>
        {img && <img src={img} alt="" className="-mt-1 max-h-52 w-full rounded-lg object-cover" />}
        {item.groups.map((g) => (
          <fieldset key={g.id} className="space-y-1">
            <legend className="mb-1 text-sm font-medium">{g.name} <span className="font-normal text-muted-foreground">{g.minSelect > 0 ? (g.maxSelect === 1 ? 'choose one' : `choose ${g.minSelect} to ${g.maxSelect}`) : `optional${g.maxSelect > 1 ? `, up to ${g.maxSelect}` : ''}`}</span></legend>
            {g.options.map((o) => (
              <label key={o.id} className="flex items-center justify-between gap-3 rounded-lg border border-border px-3 py-2 text-sm">
                <span className="flex items-center gap-2"><input type={g.maxSelect === 1 ? 'radio' : 'checkbox'} name={g.id} checked={chosen.includes(o.id)} onChange={() => toggle(g.id, o.id)} />{o.name}</span>
                {o.priceDelta !== 0 && <span className="tabular-nums text-muted-foreground">+{money(o.priceDelta, currency)}</span>}
              </label>
            ))}
          </fieldset>
        ))}
        <Textarea rows={2} maxLength={200} placeholder="A note for the kitchen (optional)" value={notes} onChange={(e) => setNotes(e.target.value)} />
        <div className="flex items-center justify-between gap-3">
          <Stepper label="portions" value={qty} min={1} max={20} onChange={setQty} />
          <Button disabled={!!missing} onClick={() => onAdd({ key: uuid(), item, qty, modifierIds: chosen, notes })}>
            Add {money(unitPrice({ item, modifierIds: chosen }) * qty, currency)}
          </Button>
        </div>
        {missing && <p className="text-sm text-muted-foreground">Choose {missing.name.toLowerCase()} first.</p>}
      </DialogContent>
    </Dialog>
  )
}

function CartDialog({ qr, token, cart, setCart, total, onClose, onSent }: {
  qr: PublicQr; token: string; cart: Line[]; setCart: (c: Line[]) => void; total: number; onClose: () => void; onSent: (r: { id: string; key: string }) => void
}) {
  const pickup = qr.kind === 'Pickup'
  const [f, setF] = useState({ name: '', phone: '', note: '', website: '' })
  const send = useMutation({
    mutationFn: () => ppost<{ id: string; key: string }>(`/qr/${token}/requests`, {
      kind: 'Order', name: f.name || null, phone: f.phone || null, note: f.note || null, website: f.website || null,
      items: cart.map((l) => ({ productId: l.item.id, qty: l.qty, modifierIds: l.modifierIds, notes: l.notes || null })),
    }),
    onSuccess: (r) => { toast.success('Order sent. Staff will confirm it shortly.'); onSent(r) },
    onError: (e) => toast.error(e instanceof ApiError && e.status === 429 ? 'Too many orders from this phone. Please ask a waiter.' : e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Your order" description={pickup ? 'We call you when it is ready to collect.' : `For ${qr.label}. A waiter confirms it before the kitchen starts.`}>
        <ul className="divide-y divide-border">
          {cart.map((l) => {
            const names = l.item.groups.flatMap((g) => g.options).filter((o) => l.modifierIds.includes(o.id)).map((o) => o.name)
            return (
              <li key={l.key} className="flex items-center gap-3 py-2">
                <div className="min-w-0 flex-1 text-sm"><div className="font-medium">{l.item.name}</div>{(names.length > 0 || l.notes) && <div className="text-muted-foreground">{[...names, l.notes].filter(Boolean).join(', ')}</div>}</div>
                <Stepper label={l.item.name} value={l.qty} max={20} onChange={(v) => setCart(v === 0 ? cart.filter((x) => x.key !== l.key) : cart.map((x) => (x.key === l.key ? { ...x, qty: v } : x)))} />
                <div className="w-20 text-right text-sm tabular-nums">{money(unitPrice(l) * l.qty, qr.currency)}</div>
              </li>
            )
          })}
        </ul>
        <div className="flex justify-between font-semibold"><span>Estimated total</span><span className="tabular-nums">{money(total, qr.currency)}</span></div>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); send.mutate() }}>
          {pickup && (
            <div className="grid grid-cols-2 gap-2">
              <Input required placeholder="Your name" autoComplete="given-name" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} />
              <Input required type="tel" placeholder="Phone" autoComplete="tel" value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} />
            </div>
          )}
          <Textarea rows={2} maxLength={250} placeholder="A note for staff (optional)" value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} />
          <label className="hp" aria-hidden="true">Website<input tabIndex={-1} autoComplete="off" value={f.website} onChange={(e) => setF({ ...f, website: e.target.value })} /></label>
          <Button type="submit" size="lg" className="w-full" disabled={cart.length === 0} loading={send.isPending}>Send order</Button>
          <p className="text-center text-xs text-muted-foreground">Prices are confirmed on your bill. You pay {pickup ? 'when you collect' : 'at the end, as usual'}.</p>
        </form>
      </DialogContent>
    </Dialog>
  )
}
