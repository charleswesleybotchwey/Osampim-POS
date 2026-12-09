import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Delete, Printer, Banknote, Smartphone, CreditCard, Landmark, Gift, Trash2, CloudOff, BedDouble, Ban, ChefHat, Star, Ticket } from 'lucide-react'
import type { GuestCard, Voucher } from '@/features/crm/types'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { ErrorBox, Loading } from '@/components/ui/page'
import { formatMoney, round2 } from '@/lib/money'
import { get } from '@/lib/api'
import { uuid, formatDateTime, cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { showPaid } from './hardware'
import type { ModifierGroup, Product } from '@/features/catalogue/types'
import type { CartLine } from './store'
import { MOMO_PROVIDERS, type DiscountType, type OrderDto, type OrderSummary, type PaymentMethod, type PaymentRequest, type ReceiptDto, type RefundRequest, type ChargeableRoom } from './types'
import { printHtml, receiptHtml } from './receipt'
import { isDesktopApp, parseTarget, printBytes, receiptBytes } from '@/lib/printer'
import { toast } from 'sonner'
import { post } from '@/lib/api'
import { SwitchField } from '@/components/ui/switch'
import type { PosConfig } from './usePos'
import { GatewayPrompt, MoMoModeSwitch, NETWORK_LABEL, useGateway } from '@/features/payments/gateway'
import type { Charge } from '@/features/payments/types'

// ---------- Modifiers ----------
export function ModifierDialog({ product, groups, onConfirm, onClose }: { product: Product | null; groups: ModifierGroup[]; onConfirm: (mods: CartLine['modifiers']) => void; onClose: () => void }) {
  const [selected, setSelected] = useState<Record<string, string[]>>({})
  useEffect(() => { setSelected({}) }, [product])
  if (!product) return null
  const relevant = product.modifierGroupIds.map((id) => groups.find((g) => g.id === id)).filter((g): g is ModifierGroup => !!g && g.isActive)
  const toggle = (g: ModifierGroup, modId: string) => {
    const cur = selected[g.id] ?? []
    let next: string[]
    if (cur.includes(modId)) next = cur.filter((x) => x !== modId)
    else if (g.maxSelect === 1) next = [modId]
    else if (cur.length < g.maxSelect) next = [...cur, modId]
    else return
    setSelected({ ...selected, [g.id]: next })
  }
  const valid = relevant.every((g) => (selected[g.id]?.length ?? 0) >= g.minSelect)
  const confirm = () => onConfirm(relevant.flatMap((g) => (selected[g.id] ?? []).map((id) => { const m = g.modifiers.find((x) => x.id === id)!; return { modifierId: id, name: m.name, priceDelta: m.priceDelta } })))
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={product.name} description="Choose options">
        <div className="pos-mode space-y-4">
          {relevant.map((g) => (
            <div key={g.id}>
              <div className="mb-2 flex items-center justify-between text-sm font-medium">{g.name}<span className="text-xs font-normal text-muted-foreground">{g.minSelect > 0 ? `required · ` : ''}up to {g.maxSelect}</span></div>
              <div className="grid grid-cols-2 gap-2 sm:grid-cols-3">
                {g.modifiers.filter((m) => m.isActive).map((m) => (
                  <Button key={m.id} type="button" variant={selected[g.id]?.includes(m.id!) ? 'accent' : 'outline'} onClick={() => toggle(g, m.id!)} className="h-auto flex-col py-2">
                    <span>{m.name}</span>{m.priceDelta ? <span className="text-xs opacity-80">+{formatMoney(m.priceDelta)}</span> : null}
                  </Button>
                ))}
              </div>
            </div>
          ))}
          <DialogFooter><Button size="lg" disabled={!valid} onClick={confirm}>Add to order</Button></DialogFooter>
        </div>
      </DialogContent>
    </Dialog>
  )
}

// ---------- Discount ----------
export function DiscountDialog({ open, title, maxAmount, initial, onApply, onClose }: { open: boolean; title: string; maxAmount: number; initial: { type: DiscountType; value: number; reason: string }; onApply: (type: DiscountType, value: number, reason: string) => void; onClose: () => void }) {
  const [type, setType] = useState<DiscountType>(initial.type === 'None' ? 'Percent' : initial.type)
  const [value, setValue] = useState(initial.value)
  const [reason, setReason] = useState(initial.reason)
  useEffect(() => { setType(initial.type === 'None' ? 'Percent' : initial.type); setValue(initial.value); setReason(initial.reason) }, [initial, open])
  const preview = type === 'Percent' ? round2(maxAmount * Math.min(value, 100) / 100) : Math.min(value, maxAmount)
  return (
    <Dialog open={open} onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={title}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onApply(type, value, reason) }}>
          <div className="grid grid-cols-2 gap-2">
            <Button type="button" variant={type === 'Percent' ? 'accent' : 'outline'} onClick={() => setType('Percent')}>Percent %</Button>
            <Button type="button" variant={type === 'Amount' ? 'accent' : 'outline'} onClick={() => setType('Amount')}>Amount GH₵</Button>
          </div>
          <div className="grid grid-cols-4 gap-2">
            {(type === 'Percent' ? [5, 10, 15, 20] : [5, 10, 20, 50]).map((v) => <Button key={v} type="button" variant="outline" onClick={() => setValue(v)}>{v}{type === 'Percent' ? '%' : ''}</Button>)}
          </div>
          <Field label={type === 'Percent' ? 'Percent' : 'Amount'}><Input type="number" step="0.01" min={0} value={value} onChange={(e) => setValue(Number(e.target.value))} autoFocus /></Field>
          <Field label="Reason (required)"><Input value={reason} onChange={(e) => setReason(e.target.value)} required placeholder="e.g. Staff meal, complaint, manager approval" /></Field>
          <div className="text-sm text-muted-foreground">Discount: <b>{formatMoney(preview)}</b></div>
          <DialogFooter>
            {initial.type !== 'None' && <Button type="button" variant="ghost" onClick={() => onApply('None', 0, '')}>Remove discount</Button>}
            <Button type="submit" disabled={value <= 0 || !reason.trim()}>Apply</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ---------- Line editor ----------
export function LineDialog({ line, canDiscount, canVoid = false, canComp = false, onSave, onRemove, onVoid, onComp, onClose }: {
  line: CartLine | null; canDiscount: boolean; canVoid?: boolean; canComp?: boolean
  onSave: (patch: Partial<CartLine>) => void; onRemove: () => void; onVoid?: (reason: string) => void; onComp?: (reason: string | null) => void; onClose: () => void
}) {
  const [qty, setQty] = useState(1); const [notes, setNotes] = useState(''); const [dType, setDType] = useState<DiscountType>('None'); const [dValue, setDValue] = useState(0)
  const [reason, setReason] = useState(''); const [mode, setMode] = useState<null | 'void' | 'comp'>(null)
  useEffect(() => { if (line) { setQty(line.qty); setNotes(line.notes); setDType(line.discountType); setDValue(line.discountValue); setReason(''); setMode(null) } }, [line])
  if (!line) return null
  const sent = line.sentQty ?? 0
  // Below what the kitchen already has needs a supervisor (the kitchen gets a void ticket for the difference).
  const minQty = sent > 0 && !canVoid ? sent : 0.001
  const fixedPrice = !!line.compReason || !!line.promoName
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={line.name}>
        {mode ? (
          <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); if (!reason.trim()) return; if (mode === 'void') onVoid?.(reason.trim()); else onComp?.(reason.trim()) }}>
            <p className="text-sm text-muted-foreground">{mode === 'void' ? `${line.name} is already with the ${line.station ?? 'kitchen'}. Voiding sends them a cancel ticket and is logged against you.` : 'The line stays on the bill at no charge and shows on the staff report as a comp.'}</p>
            <Field label={mode === 'void' ? 'Why is it being voided?' : 'Why is it on the house?'}><Input autoFocus value={reason} onChange={(e) => setReason(e.target.value)} placeholder={mode === 'void' ? 'Guest changed order, wrong item…' : 'Birthday, regular guest, kitchen delay…'} maxLength={256} /></Field>
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setMode(null)}>Back</Button>
              <Button type="submit" variant={mode === 'void' ? 'destructive' : 'default'} disabled={!reason.trim()}>{mode === 'void' ? 'Void item' : 'Make it free'}</Button>
            </DialogFooter>
          </form>
        ) : (
          <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); onSave({ qty: Math.max(minQty, qty), notes, discountType: dValue > 0 ? dType : 'None', discountValue: dValue > 0 ? dValue : 0 }) }}>
            {sent > 0 && <div className="flex items-center gap-2 rounded-md bg-secondary px-3 py-2 text-sm"><ChefHat className="h-4 w-4" /> {sent >= line.qty ? 'Sent' : `${sent} of ${line.qty} sent`} to the {line.station ?? 'kitchen'}</div>}
            {line.compReason && <div className="rounded-md bg-success/15 px-3 py-2 text-sm text-success">On the house: {line.compReason}</div>}
            {line.promoName && <div className="rounded-md bg-accent/15 px-3 py-2 text-sm">{line.promoName} price</div>}
            <Field label="Quantity">
              <div className="flex items-center gap-2">
                <Button type="button" variant="outline" size="lg" onClick={() => setQty(Math.max(Math.max(1, minQty), qty - 1))}>−</Button>
                <Input type="number" step="any" min={minQty} className="text-center text-lg" value={qty} onChange={(e) => setQty(Number(e.target.value))} />
                <Button type="button" variant="outline" size="lg" onClick={() => setQty(qty + 1)}>+</Button>
              </div>
            </Field>
            <Field label="Note for kitchen / receipt" hint={sent > 0 ? 'Changing the note does not reprint what was already sent' : undefined}><Textarea rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} placeholder="No pepper, well done…" /></Field>
            {canDiscount && !fixedPrice && (
              <Field label="Line discount">
                <div className="flex gap-2">
                  <Select className="w-32" value={dType === 'None' ? 'Percent' : dType} onChange={(e) => setDType(e.target.value as DiscountType)}><option value="Percent">%</option><option value="Amount">GH₵</option></Select>
                  <Input type="number" step="0.01" min={0} value={dValue} onChange={(e) => setDValue(Number(e.target.value))} />
                </div>
              </Field>
            )}
            <DialogFooter className="flex-wrap">
              {sent > 0
                ? <Button type="button" variant="destructive" disabled={!canVoid || !onVoid} title={canVoid ? undefined : 'Needs a supervisor'} onClick={() => setMode('void')}><Ban /> Void</Button>
                : <Button type="button" variant="destructive" onClick={onRemove}><Trash2 /> Remove</Button>}
              {canComp && onComp && (line.compReason
                ? <Button type="button" variant="outline" onClick={() => onComp(null)}><Gift /> Charge again</Button>
                : <Button type="button" variant="outline" onClick={() => setMode('comp')}><Gift /> On the house</Button>)}
              <Button type="submit">Save</Button>
            </DialogFooter>
          </form>
        )}
      </DialogContent>
    </Dialog>
  )
}

// ---------- Tender ----------
const METHODS: { method: PaymentMethod; label: string; icon: typeof Banknote; permission?: string }[] = [
  { method: 'Cash', label: 'Cash', icon: Banknote },
  { method: 'MobileMoney', label: 'Mobile Money', icon: Smartphone },
  { method: 'Card', label: 'Card', icon: CreditCard },
  { method: 'BankTransfer', label: 'Transfer', icon: Landmark },
  { method: 'RoomCharge', label: 'Charge to room', icon: BedDouble, permission: 'sales.room_charge' },
  { method: 'Complimentary', label: 'Complimentary', icon: Gift, permission: 'sales.complimentary' },
  { method: 'Points', label: 'Points', icon: Star },
  { method: 'Voucher', label: 'Voucher', icon: Ticket },
]
const methodLabel = (m: PaymentMethod) => (m === 'RoomCharge' ? 'Room charge' : m === 'Points' ? 'Loyalty points' : m)

function Keypad({ onKey }: { onKey: (k: string) => void }) {
  return (
    <div className="grid grid-cols-3 gap-2">
      {['7', '8', '9', '4', '5', '6', '1', '2', '3', '.', '0', '⌫'].map((k) => (
        <Button key={k} type="button" variant="outline" size="xl" onClick={() => onKey(k)} aria-label={k === '⌫' ? 'Delete' : k}>{k === '⌫' ? <Delete /> : k}</Button>
      ))}
    </div>
  )
}

export function TenderDialog({ order, onPay, paying, error, onClose }: { order: OrderDto | null; onPay: (payments: PaymentRequest[]) => void; paying: boolean; error: unknown; onClose: () => void }) {
  const has = useSession((s) => s.has)
  const [method, setMethod] = useState<PaymentMethod>('Cash')
  const [amount, setAmount] = useState('')
  const [reference, setReference] = useState('')
  const [provider, setProvider] = useState(MOMO_PROVIDERS[0])
  const [note, setNote] = useState('')
  const [tip, setTip] = useState('')
  const [queued, setQueued] = useState<PaymentRequest[]>([])
  const online = useSession((s) => s.online)
  const [roomSearch, setRoomSearch] = useState('')
  const [room, setRoom] = useState<ChargeableRoom | null>(null)
  const rooms = useQuery({ queryKey: ['pos-rooms'], enabled: !!order && method === 'RoomCharge' && online, staleTime: 15_000, queryFn: () => get<ChargeableRoom[]>('/api/pos/rooms') })
  // Loyalty: the member on the bill and the voucher typed in (both checked again by the server when paying).
  const member = useQuery({ queryKey: ['pos-guest', order?.customerId], enabled: !!order?.customerId && online, staleTime: 15_000, queryFn: () => get<GuestCard>(`/api/crm/guests/card?guestId=${order!.customerId}`) })
  const [voucher, setVoucher] = useState<Voucher | null>(null)
  // Mobile money and card through the gateway (verified with the provider) unless the cashier chooses to record by hand.
  const gw = useGateway()
  const [manual, setManual] = useState(false)
  const [promptKey, setPromptKey] = useState(0)
  const lookup = useMutation({ mutationFn: (code: string) => get<Voucher>(`/api/crm/vouchers/lookup?code=${encodeURIComponent(code)}`), onSuccess: setVoucher, onError: (e) => { setVoucher(null); toast.error(e.message) } })
  const due = order ? round2(order.total - order.amountPaid) : 0
  const queuedTotal = round2(queued.reduce((s, p) => s + p.amount, 0))
  const remaining = round2(due - queuedTotal)
  useEffect(() => { setQueued([]); setAmount(''); setReference(''); setNote(''); setTip(''); setMethod('Cash'); setRoom(null); setRoomSearch(''); setVoucher(null); setManual(false) }, [order?.id])
  if (!order) return null
  const viaGateway = online && !!gw.data?.enabled && !manual && ((method === 'MobileMoney' && gw.data.mobileMoney) || (method === 'Card' && gw.data.paymentLinks))

  const entered = Number(amount) || 0
  const key = (k: string) => setAmount((a) => (k === '⌫' ? a.slice(0, -1) : k === '.' && a.includes('.') ? a : a + k))
  const quick = [remaining, Math.ceil(remaining / 10) * 10, Math.ceil(remaining / 50) * 50, Math.ceil(remaining / 100) * 100].filter((v, i, arr) => v > 0 && arr.indexOf(v) === i)

  const wallet = method === 'Points' || method === 'Voucher'
  const queuedPoints = round2(queued.filter((p) => p.method === 'Points').reduce((s, p) => s + p.amount, 0))
  const pointsLeft = member.data ? round2(member.data.pointsValue - queuedPoints) : 0
  const voucherLeft = voucher ? round2(voucher.balance - queued.filter((p) => p.method === 'Voucher' && p.reference === voucher.code).reduce((s, p) => s + p.amount, 0)) : 0
  const walletMax = method === 'Points' ? Math.min(remaining, pointsLeft) : method === 'Voucher' ? Math.min(remaining, voucherLeft) : remaining
  const tipAmount = method === 'Complimentary' || wallet ? 0 : Math.max(0, round2(Number(tip) || 0))
  const add = () => {
    // For cash the amount keyed is what the guest handed over (tip included); for other methods it is the bill part, the tip on top.
    const amt = method === 'Complimentary' ? remaining : wallet ? Math.min(entered > 0 ? entered : walletMax, walletMax) : entered > 0 ? (method === 'Cash' ? entered - tipAmount : entered) : remaining
    if (amt <= 0) return
    if (wallet) {
      setQueued([...queued, { id: uuid(), method, amount: round2(amt), reference: method === 'Voucher' ? voucher!.code : null, tip: 0 }]); setAmount('')
      return
    }
    const p: PaymentRequest = method === 'RoomCharge'
      ? { id: uuid(), method, amount: Math.min(amt, remaining), reference: `Room ${room!.roomNumber}`, note: room!.guestName, folioId: room!.folioId, tip: tipAmount }
      : { id: uuid(), method, amount: method === 'Cash' ? Math.min(amt, remaining) : amt, tendered: method === 'Cash' ? (entered > 0 ? entered : amt + tipAmount) : null, reference: reference || null, provider: method === 'MobileMoney' ? provider : null, note: note || null, tip: tipAmount }
    setQueued([...queued, p]); setAmount(''); setReference(''); setNote(''); setTip(''); setRoom(null)
  }
  const change = queued.filter((p) => p.method === 'Cash').reduce((s, p) => s + Math.max(0, (p.tendered ?? p.amount) - p.amount - (p.tip ?? 0)), 0)
  const tips = queued.reduce((s, p) => s + (p.tip ?? 0), 0)
  const canAdd = method === 'RoomCharge' ? !!room && online : method === 'Complimentary' ? note.trim().length > 0
    : wallet ? online && walletMax > 0 && entered <= walletMax + 0.004
    : (method === 'Cash' ? true : reference.trim().length > 0) && (entered > 0 || remaining > 0)
  /** A charge the provider confirmed: queued with its id so the server claims it (the bill part plus any tip must equal what was paid). */
  const addVerified = (c: Charge) => {
    if (queued.some((p) => p.gatewayChargeId === c.id)) return
    const bill = Math.min(round2(c.amount - tipAmount), remaining)
    setQueued((q) => [...q, { id: uuid(), method: c.channel === 'MobileMoney' ? 'MobileMoney' : method === 'Card' ? 'Card' : 'MobileMoney', amount: round2(bill), tip: round2(c.amount - bill),
      reference: c.providerReference ?? null, provider: c.network ? NETWORK_LABEL[c.network] ?? c.network : c.provider, gatewayChargeId: c.id, note: `Verified with ${c.provider}` }])
    setAmount(''); setTip(''); setPromptKey((k) => k + 1)
    toast.success(`${formatMoney(c.amount)} received`)
  }
  const settle = () => {
    // The cash payment carries the tendered amount; the server computes change.
    onPay(queued.map((p) => (p.method === 'Cash' && p.tendered ? { ...p, amount: round2(p.tendered - (p.tip ?? 0)) } : p)))
  }

  return (
    <Dialog open onOpenChange={(o) => !o && !paying && onClose()}>
      <DialogContent title={`Pay ${order.number}`} className="max-w-3xl">
        <div className="pos-mode grid gap-4 md:grid-cols-[1fr_280px]">
          <div className="space-y-3">
            <div className="flex items-end justify-between rounded-xl bg-muted p-4">
              <div><div className="text-xs text-muted-foreground">Amount due</div><div className="text-3xl font-semibold tabular-nums">{formatMoney(remaining)}</div></div>
              <div className="text-right text-sm text-muted-foreground">Bill {formatMoney(order.total)}{order.amountPaid > 0 && <div>Paid {formatMoney(order.amountPaid)}</div>}</div>
            </div>
            <div className="grid grid-cols-3 gap-2 sm:grid-cols-5">
              {METHODS.filter((m) => (!m.permission || has(m.permission)) && (m.method !== 'RoomCharge' || online) && (m.method !== 'Voucher' || online)
                && (m.method !== 'Points' || (online && !!member.data?.membershipNumber))).map((m) => (
                <Button key={m.method} type="button" variant={method === m.method ? 'accent' : 'outline'} className="h-auto flex-col gap-1 py-2 text-xs" onClick={() => setMethod(m.method)}><m.icon className="!size-5" />{m.label}</Button>
              ))}
            </div>
            {method !== 'Complimentary' && (
              <>
                <Input className="h-14 text-right text-2xl tabular-nums" inputMode="decimal" placeholder={formatMoney(wallet ? walletMax : remaining)} value={amount} onChange={(e) => setAmount(e.target.value.replace(/[^0-9.]/g, ''))} />
                {!wallet && <div className="grid grid-cols-4 gap-2">{quick.map((v) => <Button key={v} type="button" variant="secondary" onClick={() => setAmount(String(v))}>{formatMoney(v)}</Button>)}</div>}
              </>
            )}
            {(method === 'MobileMoney' || method === 'Card') && online && gw.data?.enabled && (
              method === 'MobileMoney' ? <MoMoModeSwitch manual={manual} onChange={setManual} />
                : gw.data.paymentLinks && (
                  <div className="flex gap-1 rounded-md bg-muted p-1 text-sm" role="group" aria-label="How to take the card">
                    <button type="button" className={cn('flex-1 rounded px-2 py-1', !manual && 'bg-background font-medium shadow-sm')} onClick={() => setManual(false)}>Pay by QR</button>
                    <button type="button" className={cn('flex-1 rounded px-2 py-1', manual && 'bg-background font-medium shadow-sm')} onClick={() => setManual(true)}>Card machine</button>
                  </div>
                )
            )}
            {viaGateway && remaining > 0 && (
              <GatewayPrompt key={promptKey} purpose="Order" purposeId={order.id} purposeRef={order.number} channel={method === 'MobileMoney' ? 'MobileMoney' : 'Link'}
                amount={round2(Math.min(entered > 0 ? entered : remaining, remaining) + tipAmount)} defaultPhone={order.customerPhone} onPaid={addVerified} />
            )}
            {method === 'MobileMoney' && !viaGateway && (
              <div className="grid grid-cols-[150px_1fr] gap-2">
                <Select value={provider} onChange={(e) => setProvider(e.target.value)}>{MOMO_PROVIDERS.map((p) => <option key={p}>{p}</option>)}</Select>
                <Input placeholder="Transaction ID (verified on phone)" value={reference} onChange={(e) => setReference(e.target.value)} />
              </div>
            )}
            {((method === 'Card' && !viaGateway) || method === 'BankTransfer') && <Input placeholder={method === 'Card' ? 'Approval / RRN' : 'Transfer reference'} value={reference} onChange={(e) => setReference(e.target.value)} />}
            {method === 'RoomCharge' && (
              <div className="space-y-2">
                <Input placeholder="Room number or guest name" value={roomSearch} onChange={(e) => setRoomSearch(e.target.value)} />
                <div className="grid max-h-48 grid-cols-2 gap-2 overflow-auto sm:grid-cols-3">
                  {rooms.isLoading && <Loading />}
                  {rooms.data?.length === 0 && <div className="col-span-full text-sm text-muted-foreground">No in-house room can take charges.</div>}
                  {rooms.data?.filter((r) => { const q = roomSearch.trim().toLowerCase(); return !q || r.roomNumber.toLowerCase().includes(q) || r.guestName.toLowerCase().includes(q) }).map((r) => (
                    <Button key={r.folioId} type="button" variant={room?.folioId === r.folioId ? 'accent' : 'outline'} className="h-auto flex-col items-start py-2 text-left" onClick={() => setRoom(r)}>
                      <span className="text-base font-semibold">{r.roomNumber}</span><span className="w-full truncate text-xs font-normal">{r.guestName}</span>
                    </Button>
                  ))}
                </div>
                {room && <div className="text-sm">Charging <b>{room.guestName}</b>, room {room.roomNumber}. Ask the guest to sign the bill.</div>}
              </div>
            )}
            {method === 'Complimentary' && <Input placeholder="Reason (required, e.g. manager's guest)" value={note} onChange={(e) => setNote(e.target.value)} />}
            {method === 'Points' && member.data && (
              <div className="rounded-md border p-2 text-sm"><b>{member.data.fullName}</b> has {Math.round(member.data.pointsBalance).toLocaleString('en-GB')} points worth <b>{formatMoney(member.data.pointsValue)}</b>
                {queuedPoints > 0 && <> ({formatMoney(pointsLeft)} still available)</>}. Up to {formatMoney(walletMax)} can go on points.</div>
            )}
            {method === 'Voucher' && (
              <div className="space-y-2">
                <form className="flex gap-2" onSubmit={(e) => { e.preventDefault(); if (reference.trim()) lookup.mutate(reference.trim()) }}>
                  <Input className="font-mono uppercase" placeholder="Voucher code (GV-XXXX-XXXX)" value={reference} onChange={(e) => { setReference(e.target.value.toUpperCase()); setVoucher(null) }} />
                  <Button type="submit" variant="outline" loading={lookup.isPending}>Check</Button>
                </form>
                {voucher && (voucher.status === 'Active'
                  ? <div className="rounded-md border p-2 text-sm">Voucher <span className="font-mono">{voucher.code}</span>{voucher.issuedToName ? ` for ${voucher.issuedToName}` : ''}: <b>{formatMoney(voucherLeft)}</b> available{voucher.expiresOn ? `, valid until ${new Date(voucher.expiresOn + 'T12:00:00').toLocaleDateString('en-GB')}` : ''}.</div>
                  : <div className="rounded-md border border-destructive/50 p-2 text-sm text-destructive">Voucher {voucher.code} is {voucher.status.toLowerCase()}.</div>)}
              </div>
            )}
            {method !== 'Complimentary' && !wallet && (
              <div className="flex items-center gap-2 text-sm"><span className="text-muted-foreground">Tip</span>
                <Input className="h-9 w-28 text-right tabular-nums" inputMode="decimal" placeholder="0.00" value={tip} onChange={(e) => setTip(e.target.value.replace(/[^0-9.]/g, ''))} />
                <span className="text-xs text-muted-foreground">{method === 'Cash' ? 'kept from the cash handed over' : 'added on top of the bill'}</span></div>
            )}
            {method === 'Cash' && entered - tipAmount > remaining && <div className="text-sm">Change: <b>{formatMoney(round2(entered - tipAmount - remaining))}</b></div>}
            {!viaGateway && <Button type="button" className="w-full" size="lg" variant="secondary" onClick={add} disabled={!canAdd || remaining <= 0}>Add payment{entered > 0 ? ` · ${formatMoney(method === 'Cash' ? Math.min(entered, remaining) : entered)}` : wallet ? (walletMax > 0 ? ` · ${formatMoney(walletMax)}` : '') : remaining > 0 ? ` · ${formatMoney(remaining)}` : ''}</Button>}
            {queued.length > 0 && (
              <div className="divide-y rounded-lg border text-sm">
                {queued.map((p) => (
                  <div key={p.id} className="flex items-center justify-between px-3 py-2">
                    <span>{methodLabel(p.method)}{p.gatewayChargeId ? ' ✓' : ''}{p.provider ? ` · ${p.provider}` : ''}{p.reference ? ` · ${p.reference}` : ''}{p.tendered && p.tendered > p.amount ? ` (tendered ${formatMoney(p.tendered)})` : ''}{p.tip ? ` · tip ${formatMoney(p.tip)}` : ''}</span>
                    <span className="flex items-center gap-2 tabular-nums">{formatMoney(p.amount)}<button type="button" onClick={() => setQueued(queued.filter((x) => x.id !== p.id))} className="text-muted-foreground"><Trash2 className="h-4 w-4" /></button></span>
                  </div>
                ))}
              </div>
            )}
            {error ? <ErrorBox error={error} /> : null}
          </div>
          <div className="space-y-2">
            {method !== 'Complimentary' && <Keypad onKey={key} />}
            <Button size="xl" className="w-full" disabled={queued.length === 0 || remaining > 0.004} loading={paying} onClick={settle}>
              {remaining > 0.004 ? `${formatMoney(remaining)} left` : change > 0 ? `Settle · change ${formatMoney(round2(change))}` : tips > 0 ? `Settle · tips ${formatMoney(round2(tips))}` : 'Settle'}
            </Button>
          </div>
        </div>
      </DialogContent>
    </Dialog>
  )
}

// ---------- Coupon ----------
interface CouponQuote { couponId: string; code: string; description: string; discountType: string; discountValue: number; discount: number }

/** Checks a coupon against the bill (and the guest on it) and applies its discount; the server checks it again when the bill is saved. */
export function CouponDialog({ open, subtotal, guestId, onApply, onClose }: { open: boolean; subtotal: number; guestId: string | null; onApply: (code: string, discount: number, reason: string) => void; onClose: () => void }) {
  const [code, setCode] = useState('')
  const [quote, setQuote] = useState<CouponQuote | null>(null)
  useEffect(() => { if (!open) { setCode(''); setQuote(null) } }, [open])
  const check = useMutation({ mutationFn: () => post<CouponQuote>('/api/crm/coupons/check', { code, guestId, subtotal }), onSuccess: setQuote, onError: (e) => { setQuote(null); toast.error(e.message) } })
  return (
    <Dialog open={open} onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Coupon">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); if (quote) onApply(quote.code, quote.discount, `Coupon ${quote.code}: ${quote.description}`); else check.mutate() }}>
          <Input autoFocus className="h-12 font-mono text-lg uppercase" placeholder="Code" value={code} onChange={(e) => { setCode(e.target.value.toUpperCase().replace(/\s/g, '')); setQuote(null) }} />
          {quote && <div className="rounded-md border border-success/50 bg-success/10 p-3 text-sm"><b>{quote.description}</b> — {formatMoney(quote.discount)} off this bill.</div>}
          {!guestId && !quote && <p className="text-xs text-muted-foreground">Some coupons are for loyalty members or once per guest: add the guest to the bill first.</p>}
          <DialogFooter><Button type="submit" disabled={code.length < 3} loading={check.isPending}>{quote ? 'Apply' : 'Check'}</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ---------- Receipt ----------
/** Prints to the terminal's ESC/POS printer through the desktop app, falling back to the browser print dialog. */
export async function printReceipt(r: ReceiptDto, cfg: PosConfig | undefined, copy = false, kickDrawer = false) {
  const target = parseTarget(cfg?.receiptPrinter)
  if (isDesktopApp() && target.kind !== 'browser') {
    try { await printBytes(target, receiptBytes(r, cfg, copy, kickDrawer)); return } catch (e) { toast.error((e as Error).message) }
  }
  printHtml(receiptHtml(r, cfg, copy))
}

/** Shows the server receipt for orderId, or a locally built receipt for a sale still in the offline outbox. */
export function ReceiptDialog({ orderId, receipt, cfg, onDone, onRefund, autoPrint = false }: { orderId: string | null; receipt?: ReceiptDto | null; cfg: PosConfig | undefined; onDone: () => void; onRefund?: (o: OrderDto) => void; autoPrint?: boolean }) {
  const has = useSession((s) => s.has)
  // While GRA has not signed the bill yet, ask again for a few seconds so the printed receipt carries the stamp.
  const [tries, setTries] = useState(0)
  useEffect(() => setTries(0), [orderId])
  const q = useQuery({ queryKey: ['receipt', orderId], enabled: !!orderId && !receipt, queryFn: () => { setTries((t) => t + 1); return get<ReceiptDto>(`/api/orders/${orderId}/receipt`) },
    refetchInterval: (qq) => (qq.state.data?.fiscal?.status === 'Pending' && tries < 4 ? 1_500 : false) })
  const data = receipt ?? q.data
  const html = useMemo(() => (data ? receiptHtml(data, cfg) : ''), [data, cfg])
  const [printed, setPrinted] = useState<string | null>(null)
  useEffect(() => {
    const waitingForGra = data?.fiscal?.status === 'Pending' && tries < 4
    if (autoPrint && data && !waitingForGra && printed !== data.order.id && isDesktopApp() && parseTarget(cfg?.receiptPrinter).kind !== 'browser') {
      setPrinted(data.order.id)
      void printReceipt(data, cfg, false, data.order.payments.some((p) => p.method === 'Cash' && p.status === 'Confirmed'))
    }
  }, [autoPrint, data, cfg, printed, tries])
  // Sprint 5.3: the customer screen and pole display show the total and the change for the bill just paid on this till.
  useEffect(() => {
    if (autoPrint && data && data.order.status === 'Closed') showPaid(cfg?.companyName ?? '', cfg?.hardware, data.order.total, data.order.amountPaid, data.order.changeDue)
  }, [autoPrint, data?.order.id, data?.order.status]) // eslint-disable-line react-hooks/exhaustive-deps
  if (!orderId && !receipt) return null
  const o = data?.order
  return (
    <Dialog open onOpenChange={(open) => !open && onDone()}>
      <DialogContent title={o ? `${o.status === 'Closed' ? 'Paid' : o.status} · ${o.number}` : 'Receipt'}>
        {!receipt && q.isLoading && <Loading />}
        {!receipt && q.error && <ErrorBox error={q.error} />}
        {o && (
          <div className="space-y-3">
            {receipt && <div className="flex items-center gap-2 rounded-lg border border-warning bg-warning/10 p-2 text-sm"><CloudOff className="h-4 w-4 shrink-0" /> Saved on this till. It goes to the server automatically when the connection is back.</div>}
            {o.changeDue > 0 && <div className="rounded-xl bg-accent/20 p-4 text-center"><div className="text-xs">Change due</div><div className="text-3xl font-semibold">{formatMoney(o.changeDue)}</div></div>}
            {o.amountRefunded > 0 && <div className="text-sm text-destructive">Refunded {formatMoney(o.amountRefunded)} ({o.refunds.map((r) => r.number).join(', ')})</div>}
            <iframe title="receipt" srcDoc={html} className="h-72 w-full rounded-lg border bg-white" />
          </div>
        )}
        <DialogFooter>
          {!receipt && o?.status === 'Closed' && onRefund && has('sales.refund') && o.amountPaid - o.amountRefunded > 0.004 && <Button variant="destructive" onClick={() => onRefund(o)}>Refund</Button>}
          <Button variant="outline" onClick={() => data && printReceipt(data, cfg, printed === data.order.id)} disabled={!html}><Printer /> {printed === o?.id ? 'Print copy' : 'Print'}</Button>
          <Button onClick={onDone} autoFocus>{o?.status === 'Closed' || o?.status === 'Quotation' ? 'New sale' : 'Close'}</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

// ---------- Held / recent orders ----------
export function OrdersDialog({ open, onPick, onClose }: { open: boolean; onPick: (o: OrderDto) => void; onClose: () => void }) {
  const [tab, setTab] = useState<'Held' | 'Open' | 'Closed' | 'Quotation'>('Held')
  const q = useQuery({ queryKey: ['orders', tab], enabled: open, queryFn: () => get<{ items: OrderSummary[] }>('/api/orders', { status: tab, pageSize: 50 }) })
  const [picking, setPicking] = useState<string | null>(null)
  const pick = async (id: string) => { setPicking(id); try { onPick(await get<OrderDto>(`/api/orders/${id}`)) } finally { setPicking(null) } }
  return (
    <Dialog open={open} onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Orders" className="max-w-2xl">
        <div className="flex gap-1">{(['Held', 'Open', 'Closed', 'Quotation'] as const).map((t) => <Button key={t} size="sm" variant={tab === t ? 'default' : 'secondary'} onClick={() => setTab(t)}>{t === 'Closed' ? 'Recent paid' : t === 'Quotation' ? 'Quotes' : t}</Button>)}</div>
        {q.isLoading && <Loading />}
        {q.error && <ErrorBox error={q.error} />}
        <div className="max-h-[50dvh] divide-y overflow-y-auto rounded-lg border">
          {q.data?.items.map((o) => (
            <button key={o.id} className={cn('flex w-full items-center justify-between px-3 py-3 text-left text-sm hover:bg-secondary', picking === o.id && 'opacity-50')} onClick={() => pick(o.id)} disabled={!!picking}>
              <span><span className="font-mono text-xs">{o.number}</span> {o.tableName ? `· ${o.tableName} ` : ''}{o.customerName ? `· ${o.customerName} ` : ''}<span className="text-muted-foreground">· {o.lineCount} item{o.lineCount === 1 ? '' : 's'} · {formatDateTime(o.openedAt)}</span></span>
              <span className="flex items-center gap-2 tabular-nums"><Badge variant={o.status === 'Closed' ? 'success' : o.status === 'Held' ? 'warning' : o.status === 'Quotation' ? 'accent' : 'secondary'}>{o.status === 'Quotation' ? 'Quote' : o.status}</Badge>{formatMoney(o.total)}</span>
            </button>
          ))}
          {q.data?.items.length === 0 && <div className="p-6 text-center text-sm text-muted-foreground">Nothing here.</div>}
        </div>
      </DialogContent>
    </Dialog>
  )
}

// ---------- Refund ----------
const REFUND_METHODS: PaymentMethod[] = ['Cash', 'MobileMoney', 'Card', 'BankTransfer']

export function RefundDialog({ order, onDone, onClose }: { order: OrderDto | null; onDone: (o: OrderDto) => void; onClose: () => void }) {
  const [qty, setQty] = useState<Record<string, number>>({})
  const [amountMode, setAmountMode] = useState(false)
  const [amount, setAmount] = useState('')
  const [method, setMethod] = useState<PaymentMethod>('Cash')
  const [reason, setReason] = useState('')
  const [reference, setReference] = useState('')
  const [restock, setRestock] = useState(true)
  // Payments verified through the gateway can be sent back to the same wallet or card by the provider (Paystack); others are refunded by hand.
  const gw = useGateway()
  const gatewayPays = (order?.payments ?? []).filter((p) => p.gatewayChargeId && p.status === 'Confirmed' && !p.reversalOfId)
  const [viaCharge, setViaCharge] = useState<string>('')
  useEffect(() => {
    setQty({}); setAmountMode(false); setAmount(''); setReason(''); setReference(''); setMethod((order?.payments.find((p) => p.status === 'Confirmed')?.method as PaymentMethod) ?? 'Cash')
    setViaCharge(order?.payments.find((p) => p.gatewayChargeId && p.status === 'Confirmed')?.gatewayChargeId ?? '')
  }, [order?.id])
  const m = useMutation({
    mutationFn: (body: RefundRequest) => post<OrderDto>(`/api/orders/${order!.id}/refunds`, body),
    onSuccess: (o) => { toast.success(`Refunded ${formatMoney(o.amountRefunded)}`); onDone(o) },
  })
  if (!order) return null
  const refundable = round2(order.amountPaid - order.amountRefunded)
  const already = (lineId: string) => order.refunds.flatMap((r) => r.lines).filter((l) => l.orderLineId === lineId).reduce((s, l) => s + l.qty, 0)
  const ratio = order.subtotal ? (order.subtotal - order.discountAmount) / order.subtotal : 1
  const lineAmount = (l: OrderDto['lines'][number]) => round2((l.lineTotal / l.qty) * (qty[l.id] ?? 0) * ratio)
  const total = amountMode ? Number(amount) || 0 : round2(order.lines.reduce((s, l) => s + lineAmount(l), 0))
  const throughGateway = !!viaCharge && !!gw.data?.refunds && (method === 'MobileMoney' || method === 'Card')
  const valid = total > 0 && total <= refundable + 0.004 && reason.trim().length > 0 && (method === 'Cash' || throughGateway || reference.trim().length > 0)
  const submit = () => m.mutate({ id: uuid(), lines: amountMode ? null : order.lines.filter((l) => (qty[l.id] ?? 0) > 0).map((l) => ({ orderLineId: l.id, qty: qty[l.id] })), amount: amountMode ? total : null, method, reason: reason.trim(),
    reference: throughGateway ? null : reference || null, restockItems: restock, gatewayChargeId: throughGateway ? viaCharge : null })
  return (
    <Dialog open onOpenChange={(o) => !o && !m.isPending && onClose()}>
      <DialogContent title={`Refund ${order.number}`} description={`Refundable: ${formatMoney(refundable)}`} className="max-w-xl">
        <div className="space-y-3">
          <div className="flex gap-2"><Button size="sm" variant={!amountMode ? 'default' : 'secondary'} onClick={() => setAmountMode(false)}>By items</Button><Button size="sm" variant={amountMode ? 'default' : 'secondary'} onClick={() => setAmountMode(true)}>By amount</Button></div>
          {!amountMode ? (
            <div className="divide-y rounded-lg border text-sm">
              {order.lines.filter((l) => !l.isVoided).map((l) => {
                const max = l.qty - already(l.id)
                return (
                  <div key={l.id} className="flex items-center gap-2 px-3 py-2">
                    <div className="min-w-0 flex-1"><div className="truncate">{l.name}</div><div className="text-xs text-muted-foreground">{l.qty} sold{already(l.id) ? ` · ${already(l.id)} refunded` : ''}</div></div>
                    <Button variant="outline" size="sm" className="h-8 w-8 p-0" disabled={(qty[l.id] ?? 0) <= 0} onClick={() => setQty({ ...qty, [l.id]: (qty[l.id] ?? 0) - 1 })}>−</Button>
                    <span className="w-6 text-center tabular-nums">{qty[l.id] ?? 0}</span>
                    <Button variant="outline" size="sm" className="h-8 w-8 p-0" disabled={(qty[l.id] ?? 0) >= max} onClick={() => setQty({ ...qty, [l.id]: (qty[l.id] ?? 0) + 1 })}>+</Button>
                    <span className="w-20 text-right tabular-nums">{formatMoney(lineAmount(l))}</span>
                  </div>
                )
              })}
            </div>
          ) : (
            <Field label="Amount (GH₵)"><Input type="number" step="0.01" min={0.01} max={refundable} inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} className="h-12 text-right text-xl tabular-nums" /></Field>
          )}
          <div className="grid grid-cols-4 gap-2">{REFUND_METHODS.map((x) => <Button key={x} type="button" size="sm" variant={method === x ? 'accent' : 'outline'} onClick={() => setMethod(x)}>{x === 'MobileMoney' ? 'MoMo' : x === 'BankTransfer' ? 'Transfer' : x}</Button>)}</div>
          {(method === 'MobileMoney' || method === 'Card') && gatewayPays.length > 0 && gw.data?.refunds && (
            <Select value={viaCharge} onChange={(e) => setViaCharge(e.target.value)} aria-label="Where the money goes back">
              {gatewayPays.map((p) => <option key={p.id} value={p.gatewayChargeId!}>Back through {gw.data!.provider} to {p.provider ?? p.method} {p.reference} ({formatMoney(p.amount + (p.tip ?? 0))})</option>)}
              <option value="">Refund by hand (enter the reference)</option>
            </Select>
          )}
          {method !== 'Cash' && !throughGateway && <Input placeholder="Reference of the refund transaction" value={reference} onChange={(e) => setReference(e.target.value)} />}
          <Field label="Reason (required)"><Input value={reason} onChange={(e) => setReason(e.target.value)} placeholder="e.g. Wrong item served, customer complaint" /></Field>
          {!amountMode && <SwitchField label="Return items to stock" checked={restock} onCheckedChange={setRestock} />}
          {m.error ? <ErrorBox error={m.error} /> : null}
          <DialogFooter><Button variant="destructive" size="lg" disabled={!valid} loading={m.isPending} onClick={submit}>Refund {formatMoney(total)}</Button></DialogFooter>
        </div>
      </DialogContent>
    </Dialog>
  )
}
