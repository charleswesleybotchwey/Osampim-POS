import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Trash2, Zap, Clock } from 'lucide-react'
import { get, post } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { cn, formatDateTime, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { useBoard } from './shared'
import type { LaundryOrder, LaundryPrice, LaundryServiceKind, LaundryStatus } from './types'
import { SERVICE_LABEL } from './types'

const COLUMNS: { status: LaundryStatus; label: string; next?: LaundryStatus; action?: string }[] = [
  { status: 'Received', label: 'Received', next: 'Processing', action: 'Start' },
  { status: 'Processing', label: 'In the laundry', next: 'Ready', action: 'Ready' },
  { status: 'Ready', label: 'Ready to deliver', next: 'Delivered', action: 'Delivered' },
]

/** Guest laundry: bags logged from rooms (charged to the folio at once), worked through to delivery. */
export function LaundryPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const can = has('laundry.manage')
  const [history, setHistory] = useState(false)
  const [newOpen, setNewOpen] = useState(false)
  const orders = useQuery({ queryKey: ['laundry-orders', history], queryFn: () => get<LaundryOrder[]>('/api/laundry/orders', { active: !history }), refetchInterval: 60_000 })
  const move = useMutation({
    mutationFn: ({ id, status }: { id: string; status: LaundryStatus }) => post<LaundryOrder>(`/api/laundry/orders/${id}/status`, { status }),
    onSuccess: (o) => { toast.success(`${o.number}: ${o.status === 'Cancelled' ? 'cancelled and taken off the bill' : o.status.toLowerCase()}`); qc.invalidateQueries({ queryKey: ['laundry-orders'] }) },
    onError: (e) => toast.error(e.message),
  })
  if (orders.isLoading) return <Loading />
  if (orders.error) return <ErrorBox error={orders.error} />
  const list = orders.data ?? []
  return (
    <>
      <PageHeader title="Guest laundry" description="Charged to the guest's folio when the bag is logged; cancelling before it is ready takes the charge off."
        actions={<div className="flex gap-2"><Button variant="outline" onClick={() => setHistory(!history)}>{history ? 'Active orders' : 'Last 30 days'}</Button>{can && <Button onClick={() => setNewOpen(true)}><Plus /> Laundry bag</Button>}</div>} />
      {history ? (
        <Table>
          <THead><TR><TH>Order</TH><TH>Room</TH><TH>Received</TH><TH>Status</TH><TH className="text-right">Total</TH></TR></THead>
          <TBody>
            {list.length === 0 && <EmptyRow colSpan={5}>No laundry in the last 30 days.</EmptyRow>}
            {list.map((o) => <TR key={o.id}><TD className="font-medium">{o.number}{o.express && ' ⚡'}</TD><TD>{o.roomNumber} · {o.guestName}</TD><TD className="text-xs">{formatDateTime(o.receivedAt)}</TD><TD>{o.status}</TD><TD className="text-right tabular-nums">{formatMoney(o.total)}</TD></TR>)}
          </TBody>
        </Table>
      ) : (
        <div className="grid gap-4 md:grid-cols-3">
          {COLUMNS.map((c) => (
            <section key={c.status} className="rounded-xl bg-secondary/40 p-2">
              <h3 className="mb-2 px-1 text-xs font-semibold uppercase tracking-wide text-muted-foreground">{c.label} · {list.filter((o) => o.status === c.status).length}</h3>
              <div className="space-y-2">
                {list.filter((o) => o.status === c.status).map((o) => (
                  <div key={o.id} className={cn('rounded-lg border bg-card p-3 text-sm', o.overdue && 'border-destructive')}>
                    <div className="flex items-center justify-between gap-2">
                      <span className="font-semibold">Room {o.roomNumber}</span>
                      <span className="flex items-center gap-1 text-xs">{o.express && <Zap className="h-3.5 w-3.5 text-accent" />}{o.number}</span>
                    </div>
                    <div className="text-xs text-muted-foreground">{o.guestName}</div>
                    <ul className="mt-1.5 text-xs">{o.lines.map((l) => <li key={l.id}>{l.qty}× {l.itemName} · {SERVICE_LABEL[l.service]}{l.note ? ` (${l.note})` : ''}</li>)}</ul>
                    <div className={cn('mt-1.5 flex items-center gap-1 text-xs', o.overdue ? 'font-medium text-destructive' : 'text-muted-foreground')}><Clock className="h-3.5 w-3.5" />Due {formatDateTime(o.dueAt)}</div>
                    <div className="mt-2 flex items-center justify-between gap-2">
                      <span className="font-medium tabular-nums">{formatMoney(o.total)}</span>
                      {can && <div className="flex gap-1.5">
                        {(o.status === 'Received' || o.status === 'Processing') && <Button size="sm" variant="ghost" onClick={() => { if (confirm(`Cancel ${o.number} and take ${formatMoney(o.total)} off the guest's bill?`)) move.mutate({ id: o.id, status: 'Cancelled' }) }}>Cancel</Button>}
                        {c.next && <Button size="sm" onClick={() => move.mutate({ id: o.id, status: c.next! })}>{c.action}</Button>}
                      </div>}
                    </div>
                  </div>
                ))}
              </div>
            </section>
          ))}
        </div>
      )}
      {newOpen && <NewOrderDialog onClose={() => setNewOpen(false)} />}
    </>
  )
}

type Line = { key: string; itemName: string; service: LaundryServiceKind; qty: number; unitPrice: number; note: string }

function NewOrderDialog({ onClose }: { onClose: () => void }) {
  const qc = useQueryClient()
  const board = useBoard()
  const prices = useQuery({ queryKey: ['laundry-prices'], queryFn: () => get<LaundryPrice[]>('/api/laundry/prices') })
  const [roomId, setRoomId] = useState(''); const [express, setExpress] = useState(false); const [notes, setNotes] = useState('')
  const [lines, setLines] = useState<Line[]>([]); const [id] = useState(uuid)
  const occupied = (board.data?.rooms ?? []).filter((r) => r.occupied)
  const sub = useMemo(() => lines.reduce((s, l) => s + l.qty * l.unitPrice, 0), [lines])
  const add = (p: LaundryPrice, service: LaundryServiceKind) => {
    const price = service === 'Wash' ? p.washPrice : service === 'DryClean' ? p.dryCleanPrice : p.pressPrice
    if (!price) return
    const existing = lines.find((l) => l.itemName === p.name && l.service === service && !l.note)
    if (existing) setLines(lines.map((l) => (l === existing ? { ...l, qty: l.qty + 1 } : l)))
    else setLines([...lines, { key: uuid(), itemName: p.name, service, qty: 1, unitPrice: price, note: '' }])
  }
  const save = useMutation({
    mutationFn: () => post<LaundryOrder>('/api/laundry/orders', { id, roomId, express, notes: notes.trim() || null, lines: lines.map((l) => ({ itemName: l.itemName, service: l.service, qty: l.qty, unitPrice: l.unitPrice, note: l.note.trim() || null })) }),
    onSuccess: (o) => { toast.success(`${o.number}: ${formatMoney(o.total)} charged to room ${o.roomNumber}`); qc.invalidateQueries({ queryKey: ['laundry-orders'] }); onClose() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Laundry bag" className="max-w-2xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); if (roomId && lines.length) save.mutate() }}>
          <Field label="Room">
            <Select value={roomId} onChange={(e) => setRoomId(e.target.value)}><option value="">Choose an occupied room…</option>{occupied.map((r) => <option key={r.roomId} value={r.roomId}>{r.number} · {r.guestName}</option>)}</Select>
          </Field>
          <div>
            <div className="mb-1 text-sm font-medium">Tap to add</div>
            <div className="max-h-48 divide-y overflow-y-auto rounded-lg border">
              {prices.data?.filter((p) => p.isActive).map((p) => (
                <div key={p.id} className="flex items-center justify-between gap-2 px-3 py-1.5 text-sm">
                  <span className="min-w-0 truncate">{p.name}</span>
                  <div className="flex gap-1">
                    {(['Wash', 'DryClean', 'Press'] as LaundryServiceKind[]).map((s) => {
                      const price = s === 'Wash' ? p.washPrice : s === 'DryClean' ? p.dryCleanPrice : p.pressPrice
                      return price ? <Button key={s} type="button" size="sm" variant="outline" onClick={() => add(p, s)}>{SERVICE_LABEL[s].split(' ')[0]} {formatMoney(price)}</Button> : null
                    })}
                  </div>
                </div>
              ))}
              {prices.data?.length === 0 && <div className="p-3 text-sm text-muted-foreground">No price list yet (Setup).</div>}
            </div>
          </div>
          {lines.length > 0 && (
            <div className="space-y-1.5">
              {lines.map((l) => (
                <div key={l.key} className="grid grid-cols-[1fr_4rem_6rem_2.25rem] items-center gap-2 text-sm">
                  <div className="min-w-0"><div className="truncate font-medium">{l.itemName}</div><div className="text-xs text-muted-foreground">{SERVICE_LABEL[l.service]}</div>
                    <Input className="mt-1 h-7 text-xs" placeholder="Stain, colour, brand…" value={l.note} onChange={(e) => setLines(lines.map((x) => (x.key === l.key ? { ...x, note: e.target.value } : x)))} /></div>
                  <Input type="number" min={1} value={l.qty} onChange={(e) => setLines(lines.map((x) => (x.key === l.key ? { ...x, qty: Math.max(1, Number(e.target.value)) } : x)))} />
                  <span className="text-right tabular-nums">{formatMoney(l.qty * l.unitPrice)}</span>
                  <Button type="button" variant="ghost" size="icon" className="h-8 w-8" onClick={() => setLines(lines.filter((x) => x.key !== l.key))}><Trash2 /></Button>
                </div>
              ))}
            </div>
          )}
          <SwitchField label="Express" hint="Faster turnaround with a surcharge (Settings → System → Business rules)" checked={express} onCheckedChange={setExpress} />
          <Field label="Notes"><Textarea rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} placeholder="Fold, hang, starch…" /></Field>
          <DialogFooter className="items-center sm:justify-between">
            <span className="text-sm">{lines.reduce((s, l) => s + l.qty, 0)} pieces · <b className="tabular-nums">{formatMoney(sub)}</b>{express && ' + express'}</span>
            <Button type="submit" disabled={!roomId || lines.length === 0} loading={save.isPending}>Log and charge to room</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
