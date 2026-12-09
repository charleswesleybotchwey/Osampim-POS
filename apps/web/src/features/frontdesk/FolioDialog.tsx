import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Wallet, Undo2, Percent, ArrowRightLeft, Printer, LogOut, MoveRight, CalendarPlus, RotateCcw } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { formatDateTime, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { SwitchField } from '@/components/ui/switch'
import { Loading, ErrorBox } from '@/components/ui/page'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD } from '@/components/ui/table'
import { useRooms } from './hooks'
import { DEPOSIT_LABEL, addDays, fmtDay, todayIso, type DepositMethod } from './types'
import { KIND_LABEL, printFolio, type Folio, type Posting, type Stay } from './office'
import { GuestLinkButton } from './GuestStay'
import { GatewayPrompt, MoMoModeSwitch, useGateway } from '@/features/payments/gateway'
import type { Charge } from '@/features/payments/types'

type Action = 'charge' | 'pay' | 'refund' | 'allowance' | 'transfer' | 'reverse' | 'move' | 'dates' | 'checkout' | null

/** A guest bill: postings, payments, corrections, room move, date change and check-out. */
export function FolioDialog({ folioId, stay, onClose }: { folioId: string | null; stay?: Stay | null; onClose: () => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const q = useQuery({ queryKey: ['fd-folio', folioId], enabled: !!folioId, queryFn: () => get<Folio>(`/api/frontdesk/folios/${folioId}`) })
  const openFolios = useQuery({ queryKey: ['fd-open-folios'], enabled: !!folioId, queryFn: () => get<Folio[]>('/api/frontdesk/folios') })
  const rooms = useRooms()
  const [action, setAction] = useState<Action>(null)
  const [target, setTarget] = useState<Posting | null>(null)
  const [f, setF] = useState({ kind: 'Extra', description: '', qty: '1', price: '', inclusive: true, amount: '', method: 'Cash' as DepositMethod, reference: '', reason: '', folio: '', room: '', departure: '', bill: false })
  const gw = useGateway()
  const [manual, setManual] = useState(false)
  const [refundVia, setRefundVia] = useState<string | null>(null)
  const reset = () => { setAction(null); setTarget(null); setManual(false); setRefundVia(null); setF((x) => ({ ...x, description: '', qty: '1', price: '', amount: '', reference: '', reason: '', folio: '', room: '', departure: '', bill: false })) }
  const refresh = () => ['fd-stays', 'fd-open-folios', 'fd-rooms', 'fd-calendar', 'fd-reservation', 'fd-reservations'].forEach((k) => qc.invalidateQueries({ queryKey: [k] }))
  const act = useMutation({
    mutationFn: async (charge?: Charge): Promise<string> => {
      const base = `/api/frontdesk/folios/${folioId}`
      const id = uuid()
      if (action === 'charge') { await post(`${base}/charges`, { id, kind: f.kind, description: f.description, quantity: Number(f.qty), unitPrice: Number(f.price), taxInclusive: f.inclusive, reference: f.reference || null }); return 'Charge posted' }
      if (action === 'pay' && charge) { await post(`${base}/payments`, { id, amount: charge.amount, method: charge.channel === 'MobileMoney' ? 'MobileMoney' : 'Card', reference: null, note: f.reason || null, gatewayChargeId: charge.id }); return 'Payment recorded' }
      if (action === 'pay') { await post(`${base}/payments`, { id, amount: Number(f.amount), method: f.method, reference: f.reference || null, note: f.reason || null }); return 'Payment recorded' }
      if (action === 'refund') { await post(`${base}/refunds`, { id, amount: Number(f.amount), method: f.method, reference: refundThrough ? null : f.reference || null, note: f.reason, gatewayChargeId: refundThrough }); return 'Refund recorded' }
      if (action === 'allowance') { await post(`${base}/adjustments`, { id, amount: Number(f.amount), reason: f.reason }); return 'Allowance posted' }
      if (action === 'transfer') { await post(`${base}/transfers`, { id, targetFolioId: f.folio, amount: Number(f.amount), reason: f.reason }); return 'Transferred' }
      if (action === 'reverse' && target) { await post(`${base}/postings/${target.id}/reverse`, { id, reason: f.reason }); return 'Line reversed' }
      if (action === 'move' && stay) { await post(`/api/frontdesk/stays/${stay.id}/move`, { roomId: f.room, reason: f.reason }); return 'Guest moved' }
      if (action === 'dates' && stay) { await put(`/api/frontdesk/stays/${stay.id}/departure`, { departure: f.departure }); return 'Departure changed' }
      if (action === 'checkout' && stay) { await post(`/api/frontdesk/stays/${stay.id}/check-out`, { billToCompany: f.bill, note: f.reason || null }); return 'Checked out' }
      throw new Error('Nothing to do')
    },
    onSuccess: (msg) => { qc.invalidateQueries({ queryKey: ['fd-folio', folioId] }); refresh(); toast.success(msg); if (action === 'checkout') onClose(); reset() },
  })
  const charges = useMutation({
    mutationFn: (allow: boolean) => put(`/api/frontdesk/stays/${stay!.id}/charges`, { allowCharges: allow }),
    onSuccess: () => { refresh(); toast.success('Saved') }, onError: (e) => toast.error(e.message),
  })
  if (!folioId) return null
  const fo = q.data
  const open = fo?.status === 'Open'
  const inHouse = stay?.status === 'InHouse'
  const money = action === 'pay' || action === 'refund'
  const viaGateway = action === 'pay' && !!gw.data?.enabled && !manual && ((f.method === 'MobileMoney' && gw.data.mobileMoney) || (f.method === 'Card' && gw.data.paymentLinks))
  const gatewayPays = (fo?.postings ?? []).filter((p) => p.kind === 'Payment' && p.gatewayChargeId && !p.isReversed)
  const refundThrough = action === 'refund' && gw.data?.refunds && (f.method === 'MobileMoney' || f.method === 'Card') ? (refundVia ?? gatewayPays[0]?.gatewayChargeId ?? null) || null : null
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={fo ? `Folio ${fo.number}` : 'Folio'} className="max-w-4xl">
        {q.isLoading && <Loading />}
        {q.error && <ErrorBox error={q.error} />}
        {fo && (
          <div className="min-w-0 space-y-4">
            <div className="flex flex-wrap items-center gap-2 text-sm">
              <b className="text-base">{fo.name}</b>
              <Badge variant={open ? 'success' : 'secondary'}>{fo.status}</Badge>
              {fo.reservationNumber && <Badge variant="outline">Booking {fo.reservationNumber}</Badge>}
              {fo.corporateName && <Badge variant="outline">{fo.corporateName}</Badge>}
              {stay && <span className="text-muted-foreground">Room {stay.roomNumber} · {fmtDay(stay.arrival)} – {fmtDay(stay.departure)}</span>}
            </div>
            <div className="grid gap-2 sm:grid-cols-3">
              {[['Charges', fo.charges], ['Payments & credits', fo.credits], ['Balance', fo.balance]].map(([l, v]) => (
                <div key={l as string} className="rounded-lg bg-muted p-3"><div className="text-xs text-muted-foreground">{l}</div><div className={`text-lg font-semibold tabular-nums ${l === 'Balance' && (v as number) > 0 ? 'text-destructive' : ''}`}>{formatMoney(v as number)}</div></div>
              ))}
            </div>
            <div className="max-h-[45vh] min-w-0 overflow-auto">
              <Table>
                <THead><TR><TH>Date</TH><TH>Description</TH><TH className="hidden sm:table-cell">Type</TH><TH className="hidden md:table-cell">By</TH><TH className="text-right">Amount</TH><TH /></TR></THead>
                <TBody>
                  {fo.postings.map((p) => (
                    <TR key={p.id} className={p.isReversed ? 'opacity-50 line-through' : ''}>
                      <TD className="whitespace-nowrap">{fmtDay(p.businessDate)}</TD>
                      <TD>{p.description}{p.method && <span className="text-muted-foreground"> · {DEPOSIT_LABEL[p.method]}{p.reference ? ` ${p.reference}` : ''}</span>}{p.note && p.kind !== 'Adjustment' && <div className="text-xs text-muted-foreground">{p.note}</div>}{p.reversalOfId && p.note && <div className="text-xs text-muted-foreground">{p.note}</div>}</TD>
                      <TD className="hidden sm:table-cell"><Badge variant="outline">{KIND_LABEL[p.kind]}</Badge></TD>
                      <TD className="hidden text-xs text-muted-foreground md:table-cell" title={formatDateTime(p.postedAt)}>{p.postedByName ?? (p.kind === 'Pos' ? 'Outlet' : 'Audit')}</TD>
                      <TD className={`text-right tabular-nums ${p.amount < 0 ? 'text-success' : ''}`}>{formatMoney(p.amount)}</TD>
                      <TD>{open && !p.isReversed && !p.reversalOfId && !['Transfer', 'CityLedger', 'Deposit'].includes(p.kind) && has('frontdesk.folio.adjust') && (
                        <Button size="sm" variant="ghost" title="Reverse" onClick={() => { setTarget(p); setAction('reverse') }}><RotateCcw className="h-4 w-4" /></Button>
                      )}</TD>
                    </TR>
                  ))}
                </TBody>
              </Table>
            </div>
            {stay && inHouse && <SwitchField label="Outlets may charge bills to this room" checked={stay.allowCharges} onCheckedChange={(v) => charges.mutate(v)} />}

            {action && (
              <form className="space-y-3 rounded-xl border p-3" onSubmit={(e) => { e.preventDefault(); if (!viaGateway) act.mutate(undefined) }}>
                {action === 'charge' && (
                  <div className="grid gap-2 sm:grid-cols-[8rem_1fr_5rem_8rem]">
                    <Field label="Type"><Select value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}><option value="Extra">Extra</option><option value="Fee">Fee</option></Select></Field>
                    <Field label="Description"><Input required autoFocus value={f.description} placeholder="Laundry, airport pick-up, late check-out…" onChange={(e) => setF({ ...f, description: e.target.value })} /></Field>
                    <Field label="Qty"><Input type="number" min={0.01} step="0.01" required value={f.qty} onChange={(e) => setF({ ...f, qty: e.target.value })} /></Field>
                    <Field label="Unit price"><Input type="number" min={0.01} step="0.01" required value={f.price} onChange={(e) => setF({ ...f, price: e.target.value })} /></Field>
                    <div className="sm:col-span-4"><SwitchField label="Price includes taxes" checked={f.inclusive} onCheckedChange={(v) => setF({ ...f, inclusive: v })} /></div>
                  </div>
                )}
                {(money || action === 'allowance' || action === 'transfer') && (
                  <div className="grid gap-2 sm:grid-cols-4">
                    <Field label={action === 'refund' ? `Amount (credit ${formatMoney(Math.max(0, -fo.balance))})` : action === 'pay' ? `Amount (due ${formatMoney(Math.max(0, fo.balance))})` : 'Amount'}>
                      <Input type="number" min={0.01} step="0.01" required autoFocus value={f.amount} onChange={(e) => setF({ ...f, amount: e.target.value })} />
                    </Field>
                    {money && <Field label="Method"><Select value={f.method} onChange={(e) => setF({ ...f, method: e.target.value as DepositMethod })}>{(Object.keys(DEPOSIT_LABEL) as DepositMethod[]).map((x) => <option key={x} value={x}>{DEPOSIT_LABEL[x]}</option>)}</Select></Field>}
                    {money && !viaGateway && !refundThrough && <Field label="Reference"><Input value={f.reference} required={f.method !== 'Cash'} placeholder={f.method === 'MobileMoney' ? 'MoMo transaction ID' : ''} onChange={(e) => setF({ ...f, reference: e.target.value })} /></Field>}
                    {action === 'transfer' && <Field label="To folio"><Select required value={f.folio} onChange={(e) => setF({ ...f, folio: e.target.value })}><option value="">Choose…</option>{openFolios.data?.filter((x) => x.id !== fo.id && x.status === 'Open').map((x) => <option key={x.id} value={x.id}>{x.number} · {x.name}</option>)}</Select></Field>}
                    <Field label={action === 'pay' ? 'Note' : 'Reason'}><Input value={f.reason} required={action !== 'pay'} onChange={(e) => setF({ ...f, reason: e.target.value })} /></Field>
                  </div>
                )}
                {action === 'pay' && f.method === 'MobileMoney' && <MoMoModeSwitch manual={manual} onChange={setManual} />}
                {viaGateway && fo && (
                  <GatewayPrompt purpose="Folio" purposeId={fo.id} purposeRef={fo.number} channel={f.method === 'MobileMoney' ? 'MobileMoney' : 'Link'} amount={Number(f.amount) || 0}
                    busy={act.isPending} onPaid={(c) => act.mutate(c)} />
                )}
                {action === 'refund' && gw.data?.refunds && (f.method === 'MobileMoney' || f.method === 'Card') && gatewayPays.length > 0 && (
                  <Field label="Send back">
                    <Select value={refundThrough ?? ''} onChange={(e) => setRefundVia(e.target.value)}>
                      {gatewayPays.map((p) => <option key={p.id} value={p.gatewayChargeId!}>Through {gw.data!.provider} to {p.reference} ({formatMoney(-p.amount)})</option>)}
                      <option value="">By hand (enter the reference)</option>
                    </Select>
                  </Field>
                )}
                {action === 'reverse' && target && <><div className="text-sm">Reverse <b>{target.description}</b> ({formatMoney(target.amount)})?</div><Field label="Reason"><Input required autoFocus value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} /></Field></>}
                {action === 'move' && stay && (
                  <div className="grid gap-2 sm:grid-cols-2">
                    <Field label="New room"><Select required value={f.room} onChange={(e) => setF({ ...f, room: e.target.value })}><option value="">Choose…</option>
                      {rooms.data?.filter((m) => m.isActive && !m.isOccupied && !m.currentBlock && m.housekeeping !== 'Dirty' && m.id !== stay.roomId).map((m) => <option key={m.id} value={m.id}>{m.number} · {m.roomTypeName}</option>)}</Select></Field>
                    <Field label="Reason"><Input required value={f.reason} placeholder="AC fault, upgrade, guest request…" onChange={(e) => setF({ ...f, reason: e.target.value })} /></Field>
                  </div>
                )}
                {action === 'dates' && stay && <Field label={`New departure (now ${fmtDay(stay.departure, { weekday: 'short', day: 'numeric', month: 'short' })})`}><Input type="date" required min={addDays(todayIso(), 1)} value={f.departure} onChange={(e) => setF({ ...f, departure: e.target.value })} /></Field>}
                {action === 'checkout' && stay && (
                  <div className="space-y-2 text-sm">
                    <div>Nights up to today are charged; unused nights are dropped. Balance now {formatMoney(fo.balance)}.</div>
                    {stay.corporateAccountId && <SwitchField label={`Bill the balance to ${stay.corporateName}`} checked={f.bill} onCheckedChange={(v) => setF({ ...f, bill: v })} />}
                    {f.bill && <Field label="Invoice note"><Input value={f.reason} placeholder="PO number, department…" onChange={(e) => setF({ ...f, reason: e.target.value })} /></Field>}
                  </div>
                )}
                {act.error && <ErrorBox error={act.error} />}
                <div className="flex justify-end gap-2"><Button type="button" variant="ghost" onClick={reset}>Back</Button><Button type="submit" className={viaGateway ? 'hidden' : undefined} variant={action === 'reverse' || action === 'refund' ? 'destructive' : 'default'} loading={act.isPending}>
                  {({ charge: 'Post charge', pay: 'Record payment', refund: 'Record refund', allowance: 'Post allowance', transfer: 'Transfer', reverse: 'Reverse line', move: 'Move guest', dates: 'Change departure', checkout: 'Check out' } as Record<string, string>)[action]}
                </Button></div>
              </form>
            )}

            <DialogFooter className="flex-wrap">
              <Button variant="outline" onClick={() => printFolio(fo, stay ?? undefined)}><Printer /> Print bill</Button>
              {open && has('frontdesk.folio.post') && <Button variant="outline" onClick={() => setAction('charge')}><Plus /> Charge</Button>}
              {open && has('frontdesk.folio.post') && <Button variant="outline" onClick={() => setAction('pay')}><Wallet /> Payment</Button>}
              {fo.balance < -0.004 && has('frontdesk.folio.adjust') && <Button variant="outline" onClick={() => setAction('refund')}><Undo2 /> Refund</Button>}
              {open && has('frontdesk.folio.adjust') && <Button variant="outline" onClick={() => setAction('allowance')}><Percent /> Allowance</Button>}
              {open && has('frontdesk.folio.transfer') && <Button variant="outline" onClick={() => setAction('transfer')}><ArrowRightLeft /> Transfer</Button>}
              {inHouse && has('frontdesk.room_move') && <Button variant="outline" onClick={() => setAction('move')}><MoveRight /> Move room</Button>}
              {inHouse && has('frontdesk.checkin') && <Button variant="outline" onClick={() => setAction('dates')}><CalendarPlus /> Change dates</Button>}
              {inHouse && stay && has('frontdesk.checkin') && <GuestLinkButton stayId={stay.id} />}
              {inHouse && has('frontdesk.checkout') && <Button onClick={() => setAction('checkout')}><LogOut /> Check out</Button>}
            </DialogFooter>
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}
