import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { BellRing, QrCode, Receipt } from 'lucide-react'
import { get, post } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { getHub } from '@/lib/signalr'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select } from '@/components/ui/input'
import { Dialog, DialogContent } from '@/components/ui/dialog'
import type { GuestRequest } from '@/features/online/types'

const age = (iso: string) => { const m = Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 60_000)); return m < 1 ? 'just now' : `${m} min ago` }

function beep() {
  try {
    const ctx = new AudioContext(); const o = ctx.createOscillator(); const g = ctx.createGain()
    o.frequency.value = 660; g.gain.value = 0.08; o.connect(g); g.connect(ctx.destination); o.start(); o.stop(ctx.currentTime + 0.18)
  } catch { /* no audio */ }
}

/**
 * Orders and calls from table QR codes for this outlet. A guest's order reaches the kitchen only when someone accepts it here:
 * it goes on the table's open bill (or a new one) through the normal till rules.
 */
export function QrRequestsButton({ outletId, onOpenBill }: { outletId: string; onOpenBill: (orderId: string) => void }) {
  const qc = useQueryClient()
  const [open, setOpen] = useState(false)
  const q = useQuery({
    queryKey: ['qr-requests', outletId], refetchInterval: 20_000,
    queryFn: () => get<GuestRequest[]>('/api/portal/requests', { outletId, status: 'Pending' }),
  })
  useEffect(() => {
    const hub = getHub()
    const onNew = (r: { kind: string; label: string }) => {
      qc.invalidateQueries({ queryKey: ['qr-requests', outletId] })
      beep()
      toast(r.kind === 'Order' ? `New QR order from ${r.label}` : r.kind === 'Bill' ? `${r.label} asks for the bill` : `${r.label} is calling a waiter`, { action: { label: 'Open', onClick: () => setOpen(true) }, duration: 10_000 })
    }
    const onHandled = () => qc.invalidateQueries({ queryKey: ['qr-requests', outletId] })
    hub.on('qr.request', onNew); hub.on('qr.request.handled', onHandled)
    return () => { hub.off('qr.request', onNew); hub.off('qr.request.handled', onHandled) }
  }, [outletId, qc])
  const n = q.data?.length ?? 0
  if (q.error && (q.error as { status?: number }).status === 403) return null
  return (
    <>
      <Button variant="ghost" size="icon" title="Table QR requests" className="relative" onClick={() => setOpen(true)}>
        <QrCode />
        {n > 0 && <span className="absolute -right-0.5 -top-0.5 flex h-5 min-w-5 items-center justify-center rounded-full bg-destructive px-1 text-[11px] font-semibold text-destructive-foreground">{n}</span>}
      </Button>
      {open && <RequestsDialog list={q.data ?? []} onClose={() => setOpen(false)} onOpenBill={(id) => { setOpen(false); onOpenBill(id) }} />}
    </>
  )
}

function RequestsDialog({ list, onClose, onOpenBill }: { list: GuestRequest[]; onClose: () => void; onOpenBill: (orderId: string) => void }) {
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Table QR requests" description="Accept an order to put it on the table's bill and send it to the kitchen. Decline with a reason the guest sees." className="max-w-2xl">
        {list.length === 0 && <p className="text-sm text-muted-foreground">Nothing waiting.</p>}
        <div className="space-y-3">{list.map((r) => <RequestCard key={r.id} r={r} onOpenBill={onOpenBill} />)}</div>
      </DialogContent>
    </Dialog>
  )
}

function RequestCard({ r, onOpenBill }: { r: GuestRequest; onOpenBill: (orderId: string) => void }) {
  const qc = useQueryClient()
  const [declining, setDeclining] = useState(false)
  const [reason, setReason] = useState('')
  const [target, setTarget] = useState('')
  const bills = useQuery({ queryKey: ['qr-bills', r.id], enabled: r.kind === 'Order' && !!r.tableId, queryFn: () => get<{ orderId: string; number: string; total: number }[]>(`/api/portal/requests/${r.id}/bills`) })
  const done = () => qc.invalidateQueries({ queryKey: ['qr-requests'] })
  const accept = useMutation({
    mutationFn: () => post<GuestRequest>(`/api/portal/requests/${r.id}/accept`, { targetOrderId: target || null, sendToKitchen: null }),
    onSuccess: (x) => { done(); toast.success(`Added to bill ${x.orderNumber}`, { action: { label: 'Open bill', onClick: () => onOpenBill(x.orderId!) } }) },
    onError: (e) => { toast.error(e.message); done() },
  })
  const decline = useMutation({ mutationFn: () => post(`/api/portal/requests/${r.id}/reject`, { reason }), onSuccess: () => { done(); toast.success('Declined; the guest is told') }, onError: (e) => toast.error(e.message) })
  const finish = useMutation({ mutationFn: () => post(`/api/portal/requests/${r.id}/done`), onSuccess: done, onError: (e) => toast.error(e.message) })

  if (r.kind !== 'Order') return (
    <div className="flex items-center justify-between gap-3 rounded-lg border p-3">
      <div className="flex items-center gap-2">{r.kind === 'Bill' ? <Receipt className="h-5 w-5" /> : <BellRing className="h-5 w-5" />}<div><div className="font-medium">{r.label}</div><div className="text-xs text-muted-foreground">{r.kind === 'Bill' ? 'Asks for the bill' : 'Calls a waiter'}, {age(r.createdAt)}</div></div></div>
      <Button size="sm" loading={finish.isPending} onClick={() => finish.mutate()}>Done</Button>
    </div>
  )
  return (
    <div className="rounded-lg border p-3">
      <div className="flex items-start justify-between gap-3">
        <div><div className="font-medium">{r.label}{r.customerName ? `, ${r.customerName}` : ''}</div><div className="text-xs text-muted-foreground">{age(r.createdAt)}{r.customerPhone ? `, ${r.customerPhone}` : ''}</div></div>
        <Badge variant="secondary">{formatMoney(r.estimatedTotal)}</Badge>
      </div>
      <ul className="mt-2 space-y-0.5 text-sm">
        {r.items.map((i, k) => <li key={k}><b>{i.qty} ×</b> {i.name}{i.modifiers.length > 0 && <span className="text-muted-foreground"> ({i.modifiers.join(', ')})</span>}{i.notes && <span className="italic text-muted-foreground"> “{i.notes}”</span>}</li>)}
      </ul>
      {r.note && <p className="mt-1 text-sm">Note: {r.note}</p>}
      {declining ? (
        <form className="mt-3 flex gap-2" onSubmit={(e) => { e.preventDefault(); decline.mutate() }}>
          <Input autoFocus required maxLength={256} placeholder="Reason shown to the guest" value={reason} onChange={(e) => setReason(e.target.value)} />
          <Button type="submit" variant="destructive" loading={decline.isPending}>Decline</Button>
          <Button type="button" variant="ghost" onClick={() => setDeclining(false)}>Back</Button>
        </form>
      ) : (
        <div className="mt-3 flex flex-wrap items-center gap-2">
          {(bills.data?.length ?? 0) > 1 && (
            <Select className="h-9 w-48" value={target} onChange={(e) => setTarget(e.target.value)}>
              <option value="">Newest bill on the table</option>{bills.data!.map((b) => <option key={b.orderId} value={b.orderId}>{b.number} ({formatMoney(b.total)})</option>)}
            </Select>
          )}
          <Button loading={accept.isPending} onClick={() => accept.mutate()}>{r.tableId ? ((bills.data?.length ?? 0) > 0 ? 'Add to the bill' : 'Open a bill') : 'Accept'}</Button>
          <Button variant="outline" onClick={() => setDeclining(true)}>Decline</Button>
        </div>
      )}
    </div>
  )
}
