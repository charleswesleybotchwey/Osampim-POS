import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Pencil, CheckCircle2, Wallet, Undo2, XCircle, UserX, Printer, BedDouble, Receipt } from 'lucide-react'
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
import { DEPOSIT_LABEL, KIND_LABEL, SOURCE_LABEL, STATUS_LABEL, STATUS_VARIANT, fmtDay, todayIso, type DepositMethod, type Reservation } from './types'
import { printConfirmation } from './print'
import { CheckInDialog } from './CheckInDialog'
import { GatewayPrompt, MoMoModeSwitch, useGateway } from '@/features/payments/gateway'
import type { Charge } from '@/features/payments/types'
import { GuestInsight } from '@/features/crm/GuestInsight'
import { FolioDialog } from './FolioDialog'
import type { Stay } from './office'

type Action = 'deposit' | 'refund' | 'cancel' | 'noshow' | null

export function ReservationDetail({ id, onClose, onEdit }: { id: string | null; onClose: () => void; onEdit: (r: Reservation) => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const q = useQuery({ queryKey: ['fd-reservation', id], enabled: !!id, queryFn: () => get<Reservation>(`/api/frontdesk/reservations/${id}`) })
  const rooms = useRooms()
  const [action, setAction] = useState<Action>(null)
  const [money, setMoney] = useState({ amount: '', method: 'Cash' as DepositMethod, reference: '', note: '' })
  const [reason, setReason] = useState('')
  const [waive, setWaive] = useState(false)
  const gw = useGateway()
  const [manual, setManual] = useState(false)
  const [refundVia, setRefundVia] = useState<string | null>(null)
  const [checkIn, setCheckIn] = useState(false)
  const [folio, setFolio] = useState<Stay | null>(null)
  const stays = useQuery({ queryKey: ['fd-stays', 'reservation', id], enabled: !!id, queryFn: () => get<Stay[]>('/api/frontdesk/stays', { reservationId: id! }) })
  const preview = useQuery({ queryKey: ['fd-cancel-preview', id], enabled: !!id && action === 'cancel', queryFn: () => get<{ fee: number; withinFreeWindow: boolean; freeUntil: string; depositBalance: number; refundable: number }>(`/api/frontdesk/reservations/${id}/cancellation`) })
  const done = (r: Reservation, msg: string) => {
    qc.setQueryData(['fd-reservation', r.id], r); qc.invalidateQueries({ queryKey: ['fd-calendar'] }); qc.invalidateQueries({ queryKey: ['fd-reservations'] })
    setAction(null); setReason(''); setWaive(false); setManual(false); setRefundVia(null); setMoney({ amount: '', method: 'Cash', reference: '', note: '' }); toast.success(msg)
  }
  const confirm = useMutation({ mutationFn: () => post<Reservation>(`/api/frontdesk/reservations/${id}/confirm`), onSuccess: (r) => done(r, 'Booking confirmed'), onError: (e) => toast.error(e.message) })
  const act = useMutation({
    mutationFn: (charge?: Charge): Promise<Reservation> => {
      // A verified gateway charge is recorded for exactly what the payer paid.
      if (action === 'deposit' && charge) return post(`/api/frontdesk/reservations/${id}/deposits`, { id: uuid(), amount: charge.amount, method: charge.channel === 'MobileMoney' ? 'MobileMoney' : 'Card', reference: null, note: money.note || null, gatewayChargeId: charge.id })
      if (action === 'deposit') return post(`/api/frontdesk/reservations/${id}/deposits`, { id: uuid(), amount: Number(money.amount), method: money.method, reference: money.reference || null, note: money.note || null })
      if (action === 'refund') return post(`/api/frontdesk/reservations/${id}/refunds`, { id: uuid(), amount: Number(money.amount), method: money.method, reason: money.note, reference: refundThrough ? null : money.reference || null, gatewayChargeId: refundThrough })
      if (action === 'cancel') return post(`/api/frontdesk/reservations/${id}/cancel`, { reason, waiveFee: waive })
      return post(`/api/frontdesk/reservations/${id}/no-show`, { waiveFee: waive, note: reason || null })
    },
    onSuccess: (r) => done(r, action === 'deposit' ? 'Deposit recorded' : action === 'refund' ? 'Refund recorded' : action === 'cancel' ? 'Booking cancelled' : 'Marked as no-show'),
  })
  const assign = useMutation({
    mutationFn: ({ lineId, roomId }: { lineId: string; roomId: string }) => put<Reservation>(`/api/frontdesk/reservations/${id}/rooms/${lineId}/room`, { roomId: roomId || null }),
    onSuccess: (r) => done(r, 'Room assigned'), onError: (e) => toast.error(e.message),
  })
  if (!id) return null
  const r = q.data
  const viaGateway = action === 'deposit' && !!gw.data?.enabled && !manual && ((money.method === 'MobileMoney' && gw.data.mobileMoney) || (money.method === 'Card' && gw.data.paymentLinks))
  const gatewayDeposits = (r?.deposits ?? []).filter((d) => d.amount > 0 && d.gatewayChargeId)
  const refundThrough = action === 'refund' && gw.data?.refunds && (money.method === 'MobileMoney' || money.method === 'Card') ? (refundVia ?? gatewayDeposits[0]?.gatewayChargeId ?? null) || null : null
  const editable = r && (r.status === 'Tentative' || r.status === 'Confirmed')
  const canManage = has('frontdesk.reservations.manage')
  const retained = r ? (r.status === 'Cancelled' ? r.cancellationFee : r.status === 'NoShow' ? r.noShowFee : 0) : 0
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={r ? `Booking ${r.number}` : 'Booking'} className="max-w-3xl">
        {q.isLoading && <Loading />}
        {q.error && <ErrorBox error={q.error} />}
        {r && (
          <div className="space-y-4">
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant={STATUS_VARIANT[r.status]}>{STATUS_LABEL[r.status]}</Badge>
              <Badge variant="secondary">{KIND_LABEL[r.kind]}</Badge>
              <Badge variant="outline">{SOURCE_LABEL[r.source]}{r.externalReference ? ` · ${r.externalReference}` : ''}</Badge>
              {r.deposits.length === 0 && r.depositRequired > 0 && editable && <Badge variant="warning">Deposit due {formatMoney(r.depositRequired)}</Badge>}
            </div>
            <div className="grid gap-3 sm:grid-cols-3">
              <div className="rounded-lg bg-muted p-3 text-sm"><div className="text-xs text-muted-foreground">Guest</div><div className="font-medium">{r.guest.fullName}{r.guest.isVip && ' ★'}</div><div className="text-muted-foreground">{[r.guest.phone, r.guest.email].filter(Boolean).join(' · ')}</div>{r.corporateName && <div>{r.corporateName}</div>}{r.groupName && <div>Group: {r.groupName}</div>}</div>
              <GuestInsight guestId={r.guest.id} from={r.arrival} to={r.departure} />
              <div className="rounded-lg bg-muted p-3 text-sm"><div className="text-xs text-muted-foreground">Stay</div><div className="font-medium">{fmtDay(r.arrival, { weekday: 'short', day: 'numeric', month: 'short' })} → {fmtDay(r.departure, { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' })}</div><div className="text-muted-foreground">{r.nights} night{r.nights === 1 ? '' : 's'}{r.eta ? ` · ETA ${r.eta.slice(0, 5)}` : ''}</div></div>
              <div className="rounded-lg bg-muted p-3 text-sm"><div className="text-xs text-muted-foreground">Money</div><div className="font-medium">{formatMoney(r.totalAmount)} rooms</div><div className="text-muted-foreground">Deposit {formatMoney(r.depositBalance)} of {formatMoney(r.depositRequired)}</div>{retained > 0 && <div className="text-destructive">{r.status === 'Cancelled' ? 'Cancellation' : 'No-show'} fee {formatMoney(retained)}</div>}</div>
            </div>
            {(r.specialRequests || r.notes || r.cancelReason) && (
              <div className="space-y-1 text-sm">{r.specialRequests && <div><b>Requests:</b> {r.specialRequests}</div>}{r.notes && <div className="whitespace-pre-line"><b>Notes:</b> {r.notes}</div>}{r.cancelReason && <div className="text-destructive"><b>Cancelled:</b> {r.cancelReason} · {formatDateTime(r.cancelledAt)}</div>}</div>
            )}
            <Table>
              <THead><TR><TH>Room type</TH><TH>Plan</TH><TH>Guests</TH><TH>Dates</TH><TH>Room</TH><TH className="text-right">Total</TH></TR></THead>
              <TBody>
                {r.rooms.map((x) => (
                  <TR key={x.id} className={x.isCancelled ? 'opacity-50 line-through' : ''}>
                    <TD>{x.roomTypeName}{x.guestName && <div className="text-xs text-muted-foreground">{x.guestName}</div>}</TD><TD>{x.ratePlanName}</TD><TD>{x.adults}A{x.children ? ` ${x.children}C` : ''}</TD>
                    <TD className="whitespace-nowrap">{fmtDay(x.arrival)} – {fmtDay(x.departure)}</TD>
                    <TD>
                      {editable && canManage && !x.isCancelled ? (
                        <Select className="h-8 w-28" value={x.roomId ?? ''} onChange={(e) => assign.mutate({ lineId: x.id, roomId: e.target.value })}>
                          <option value="">Unassigned</option>
                          {rooms.data?.filter((m) => m.roomTypeId === x.roomTypeId && m.isActive).map((m) => <option key={m.id} value={m.id}>{m.number}</option>)}
                        </Select>
                      ) : x.roomNumber ?? '—'}
                    </TD>
                    <TD className="text-right tabular-nums">{formatMoney(x.total)}{x.nights.some((n) => n.isOverride) && <div className="text-xs text-warning">price changed</div>}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
            {(stays.data?.length ?? 0) > 0 && (
              <Table>
                <THead><TR><TH>Room</TH><TH>Guest</TH><TH>In</TH><TH>Out</TH><TH>Folio</TH><TH className="text-right">Balance</TH></TR></THead>
                <TBody>{stays.data!.map((s) => (
                  <TR key={s.id} className="cursor-pointer" onClick={() => setFolio(s)}>
                    <TD>{s.roomNumber}</TD><TD>{s.guestName}</TD><TD>{formatDateTime(s.checkedInAt)}</TD><TD>{s.checkedOutAt ? formatDateTime(s.checkedOutAt) : <Badge variant="success">In house</Badge>}</TD>
                    <TD><span className="inline-flex items-center gap-1 text-primary underline-offset-2 hover:underline"><Receipt className="h-3.5 w-3.5" />{s.folioNumber}</span></TD><TD className="text-right tabular-nums">{formatMoney(s.balance)}</TD>
                  </TR>
                ))}</TBody>
              </Table>
            )}
            {r.deposits.length > 0 && (
              <Table>
                <THead><TR><TH>Deposit</TH><TH>Method</TH><TH>Reference</TH><TH>When</TH><TH className="text-right">Amount</TH></TR></THead>
                <TBody>{r.deposits.map((d) => <TR key={d.id}><TD>{d.amount < 0 ? `Refund${d.note ? `: ${d.note}` : ''}` : d.note ?? 'Deposit'}</TD><TD>{DEPOSIT_LABEL[d.method]}</TD><TD>{d.reference ?? '—'}</TD><TD>{formatDateTime(d.receivedAt)}</TD><TD className={`text-right tabular-nums ${d.amount < 0 ? 'text-destructive' : ''}`}>{formatMoney(d.amount)}</TD></TR>)}</TBody>
              </Table>
            )}

            {action && (
              <form className="space-y-3 rounded-xl border p-3" onSubmit={(e) => { e.preventDefault(); if (!viaGateway) act.mutate(undefined) }}>
                {(action === 'deposit' || action === 'refund') && (
                  <div className="grid gap-2 sm:grid-cols-4">
                    <Field label={action === 'deposit' ? 'Amount received' : `Amount to refund (max ${formatMoney(Math.max(0, r.depositBalance - retained))})`}><Input type="number" min={0.01} step="0.01" required autoFocus value={money.amount} onChange={(e) => setMoney({ ...money, amount: e.target.value })} /></Field>
                    <Field label="Method"><Select value={money.method} onChange={(e) => setMoney({ ...money, method: e.target.value as DepositMethod })}>{(Object.keys(DEPOSIT_LABEL) as DepositMethod[]).map((m) => <option key={m} value={m}>{DEPOSIT_LABEL[m]}</option>)}</Select></Field>
                    {!viaGateway && !refundThrough && <Field label="Reference"><Input value={money.reference} required={money.method !== 'Cash'} placeholder={money.method === 'MobileMoney' ? 'MoMo transaction ID' : ''} onChange={(e) => setMoney({ ...money, reference: e.target.value })} /></Field>}
                    <Field label={action === 'refund' ? 'Reason' : 'Note'}><Input value={money.note} required={action === 'refund'} onChange={(e) => setMoney({ ...money, note: e.target.value })} /></Field>
                  </div>
                )}
                {action === 'deposit' && money.method === 'MobileMoney' && <MoMoModeSwitch manual={manual} onChange={setManual} />}
                {viaGateway && r && (
                  <GatewayPrompt purpose="Deposit" purposeId={r.id} purposeRef={r.number} channel={money.method === 'MobileMoney' ? 'MobileMoney' : 'Link'} amount={Number(money.amount) || 0}
                    defaultPhone={r.guest.phone} busy={act.isPending} onPaid={(c) => act.mutate(c)} />
                )}
                {action === 'refund' && gw.data?.refunds && (money.method === 'MobileMoney' || money.method === 'Card') && gatewayDeposits.length > 0 && (
                  <Field label="Send back">
                    <Select value={refundThrough ?? ''} onChange={(e) => setRefundVia(e.target.value)}>
                      {gatewayDeposits.map((d) => <option key={d.id} value={d.gatewayChargeId!}>Through {gw.data!.provider} to {d.reference} ({formatMoney(d.amount)})</option>)}
                      <option value="">By hand (enter the reference)</option>
                    </Select>
                  </Field>
                )}
                {action === 'cancel' && (
                  <>
                    {preview.data && <div className="text-sm">{preview.data.withinFreeWindow ? <>Free cancellation (until {formatDateTime(preview.data.freeUntil)}).</> : <>Late cancellation: fee <b>{formatMoney(preview.data.fee)}</b>.</>} Deposit held {formatMoney(preview.data.depositBalance)}; refundable {formatMoney(preview.data.refundable)}.</div>}
                    <Field label="Reason"><Input value={reason} required autoFocus onChange={(e) => setReason(e.target.value)} placeholder="e.g. guest's flight cancelled" /></Field>
                  </>
                )}
                {action === 'noshow' && <Field label="Note"><Input value={reason} onChange={(e) => setReason(e.target.value)} placeholder="e.g. called twice, no answer" /></Field>}
                {(action === 'cancel' || action === 'noshow') && has('frontdesk.folio.adjust') && <SwitchField label="Waive the fee" checked={waive} onCheckedChange={setWaive} />}
                {act.error && <ErrorBox error={act.error} />}
                <div className="flex justify-end gap-2"><Button type="button" variant="ghost" onClick={() => setAction(null)}>Back</Button><Button type="submit" className={viaGateway ? 'hidden' : undefined} variant={action === 'deposit' ? 'default' : 'destructive'} loading={act.isPending}>{action === 'deposit' ? 'Record deposit' : action === 'refund' ? 'Record refund' : action === 'cancel' ? 'Cancel booking' : 'Mark no-show'}</Button></div>
              </form>
            )}

            <DialogFooter className="flex-wrap">
              <Button variant="outline" onClick={() => printConfirmation(r)}><Printer /> Confirmation</Button>
              {editable && canManage && <Button variant="outline" onClick={() => onEdit(r)}><Pencil /> Edit</Button>}
              {r.status === 'Tentative' && canManage && <Button variant="outline" onClick={() => confirm.mutate()} loading={confirm.isPending}><CheckCircle2 /> Confirm</Button>}
              {editable && canManage && <Button variant="outline" onClick={() => setAction('deposit')}><Wallet /> Deposit</Button>}
              {r.depositBalance - retained > 0.004 && has('frontdesk.folio.adjust') && <Button variant="outline" onClick={() => setAction('refund')}><Undo2 /> Refund</Button>}
              {editable && canManage && r.arrival <= todayIso() && <Button variant="outline" onClick={() => setAction('noshow')}><UserX /> No-show</Button>}
              {editable && canManage && <Button variant="destructive" onClick={() => setAction('cancel')}><XCircle /> Cancel</Button>}
              {(editable || r.status === 'CheckedIn') && has('frontdesk.checkin') && r.arrival <= todayIso() && r.rooms.some((x) => !x.isCancelled && !stays.data?.some((s) => s.reservationRoomId === x.id)) && (
                <Button onClick={() => setCheckIn(true)}><BedDouble /> Check in</Button>
              )}
            </DialogFooter>
          </div>
        )}
      </DialogContent>
      {checkIn && r && <CheckInDialog reservation={r} checkedIn={stays.data?.map((s) => s.reservationRoomId) ?? []} onClose={() => setCheckIn(false)}
        onDone={(s) => { setCheckIn(false); qc.invalidateQueries({ queryKey: ['fd-stays'] }); q.refetch(); if (s.length === 1) setFolio(s[0]) }} />}
      <FolioDialog folioId={folio?.folioId ?? null} stay={folio ? stays.data?.find((x) => x.id === folio.id) ?? folio : null} onClose={() => { setFolio(null); stays.refetch(); q.refetch() }} />
    </Dialog>
  )
}
