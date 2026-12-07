import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Bike, CheckCircle2, Sparkles, Users, X } from 'lucide-react'
import { get, post } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { cn, uuid } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { ErrorBox, Loading } from '@/components/ui/page'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import type { DiningTable, FloorPlan, OrderDto, OrderSummary, TableState, TableStatus, Waiter } from './types'

export const PLAN_W = 1000
export const PLAN_H = 600

export const useFloorPlan = (outletId: string | null | undefined) =>
  useQuery({ queryKey: ['floor-plan', outletId], enabled: !!outletId, staleTime: 60_000, queryFn: () => get<FloorPlan>('/api/tables/plan', { outletId: outletId! }) })
export const useTableBoard = (outletId: string | null | undefined, enabled = true) =>
  useQuery({ queryKey: ['table-board', outletId], enabled: !!outletId && enabled, refetchInterval: 10_000, queryFn: () => get<TableStatus[]>('/api/tables/board', { outletId: outletId! }) })
export const useWaiters = (outletId: string | null | undefined) =>
  useQuery({ queryKey: ['waiters', outletId], staleTime: 5 * 60_000, queryFn: () => get<Waiter[]>('/api/pos/waiters', { outletId: outletId ?? undefined }) })

export const STATE_STYLE: Record<TableState, string> = {
  Free: 'border-success/60 bg-success/10 text-foreground',
  Occupied: 'border-sky-500 bg-sky-500/15 text-foreground',
  Bill: 'border-warning bg-warning/30 text-foreground',
  Dirty: 'border-muted-foreground/40 bg-muted text-muted-foreground [background-image:repeating-linear-gradient(45deg,transparent,transparent_6px,hsl(var(--muted-foreground)/0.12)_6px,hsl(var(--muted-foreground)/0.12)_12px)]',
}
export const STATE_LABEL: Record<TableState, string> = { Free: 'Free', Occupied: 'Seated', Bill: 'Bill printed', Dirty: 'To clear' }

const minutes = (iso?: string | null) => (iso ? Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 60_000)) : 0)

/** Tables drawn at their plan positions, scaled to the container width. */
export function TableMap({ tables, status, selected, onPick, children }: { tables: DiningTable[]; status?: Map<string, TableStatus>; selected?: string | null; onPick?: (t: DiningTable) => void; children?: React.ReactNode }) {
  return (
    <div className="relative w-full overflow-hidden rounded-xl border bg-[radial-gradient(hsl(var(--border))_1px,transparent_1px)] [background-size:20px_20px]" style={{ aspectRatio: `${PLAN_W} / ${PLAN_H}` }}>
      {tables.map((t) => {
        const s = status?.get(t.id)
        const state = s?.state ?? 'Free'
        return (
          <button key={t.id} type="button" onClick={() => onPick?.(t)}
            className={cn('absolute flex flex-col items-center justify-center overflow-hidden border-2 p-1 text-center shadow-sm transition active:scale-[0.97]', STATE_STYLE[state],
              t.shape === 'Round' ? 'rounded-full' : 'rounded-xl', selected === t.id && 'ring-4 ring-primary/60')}
            style={{ left: `${(t.x / PLAN_W) * 100}%`, top: `${(t.y / PLAN_H) * 100}%`, width: `${(t.width / PLAN_W) * 100}%`, height: `${(t.height / PLAN_H) * 100}%` }}>
            <span className="text-sm font-bold leading-tight sm:text-base">{t.name}</span>
            {s && s.bills.length > 0 ? (
              <>
                <span className="text-[10px] font-medium tabular-nums sm:text-xs">{formatMoney(s.total)}</span>
                <span className="hidden text-[10px] text-muted-foreground sm:block">{s.covers ? `${s.covers} pax · ` : ''}{minutes(s.seatedAt)}m{s.bills.length > 1 ? ` · ${s.bills.length} bills` : ''}</span>
              </>
            ) : <span className="text-[10px] text-muted-foreground">{t.seats} seats</span>}
          </button>
        )
      })}
      {children}
    </div>
  )
}

/** Full-screen table board for the POS: pick a table to open or start its bill. */
export function TablesView({ outletId, onClose, onOpenBill, onNewBill }: {
  outletId: string; onClose: () => void; onOpenBill: (orderId: string) => void; onNewBill: (t: DiningTable, covers: number) => void
}) {
  const qc = useQueryClient()
  const plan = useFloorPlan(outletId)
  const board = useTableBoard(outletId)
  const [area, setArea] = useState<string>('')
  const [picked, setPicked] = useState<DiningTable | null>(null)
  const [covers, setCovers] = useState('2')
  useEffect(() => { if (!area && plan.data?.areas[0]) setArea(plan.data.areas[0].id) }, [plan.data, area])
  const status = useMemo(() => new Map((board.data ?? []).map((s) => [s.tableId, s])), [board.data])
  const clear = useMutation({ mutationFn: (id: string) => post(`/api/tables/${id}/clear`), onSuccess: () => { qc.invalidateQueries({ queryKey: ['table-board'] }); setPicked(null) }, onError: (e) => toast.error(e.message) })
  const pickedStatus = picked ? status.get(picked.id) : undefined
  const counts = (board.data ?? []).reduce<Record<string, number>>((a, s) => ({ ...a, [s.state]: (a[s.state] ?? 0) + 1 }), {})
  const pick = (t: DiningTable) => {
    const s = status.get(t.id)
    if (s && s.bills.length === 1 && s.state !== 'Dirty') { onOpenBill(s.bills[0].orderId); return }
    setCovers(String(Math.min(t.seats, 2))); setPicked(t)
  }
  return (
    <div className="fixed inset-0 z-50 flex flex-col bg-background safe-top">
      <header className="flex h-14 shrink-0 items-center gap-2 border-b px-2 md:px-4">
        <Button variant="ghost" size="icon" onClick={onClose} aria-label="Close"><X /></Button>
        <div className="font-semibold">Tables</div>
        <div className="ml-2 flex gap-1 overflow-x-auto">
          {plan.data?.areas.map((a) => <Button key={a.id} size="sm" variant={area === a.id ? 'default' : 'secondary'} onClick={() => setArea(a.id)}>{a.name}</Button>)}
        </div>
        <div className="ml-auto hidden gap-2 text-xs sm:flex">
          {(['Free', 'Occupied', 'Bill', 'Dirty'] as TableState[]).map((s) => <span key={s} className={cn('rounded-full border-2 px-2 py-0.5', STATE_STYLE[s])}>{STATE_LABEL[s]} {counts[s] ?? 0}</span>)}
        </div>
      </header>
      <div className="min-h-0 flex-1 overflow-auto p-3">
        {(plan.isLoading || board.isLoading) && <Loading />}
        {plan.error && <ErrorBox error={plan.error} />}
        {plan.data && plan.data.tables.length === 0 && <div className="p-8 text-center text-sm text-muted-foreground">No floor plan for this outlet yet. A manager can draw one under Settings → Floor plans.</div>}
        {plan.data && (
          <>
            {/* Phones get a grid of table cards; the drawn plan is too small to tap there. */}
            <div className="grid grid-cols-3 gap-2 sm:hidden">
              {plan.data.tables.filter((t) => t.areaId === area).map((t) => {
                const s = status.get(t.id); const state = s?.state ?? 'Free'
                return (
                  <button key={t.id} onClick={() => pick(t)} className={cn('flex min-h-20 flex-col items-center justify-center rounded-xl border-2 p-2', STATE_STYLE[state])}>
                    <span className="text-base font-bold">{t.name}</span>
                    <span className="text-xs tabular-nums">{s && s.bills.length ? formatMoney(s.total) : `${t.seats} seats`}</span>
                    <span className="text-[10px] text-muted-foreground">{STATE_LABEL[state]}{s && s.bills.length ? ` · ${minutes(s.seatedAt)}m` : ''}</span>
                  </button>
                )
              })}
            </div>
            <div className="mx-auto hidden max-w-6xl sm:block"><TableMap tables={plan.data.tables.filter((t) => t.areaId === area)} status={status} selected={picked?.id} onPick={pick} /></div>
          </>
        )}
      </div>
      <Dialog open={!!picked} onOpenChange={(o) => !o && setPicked(null)}>
        <DialogContent title={picked ? `Table ${picked.name}` : 'Table'}>
          {picked && (
            <div className="space-y-3">
              {pickedStatus?.state === 'Dirty' && <div className="flex items-center justify-between gap-2 rounded-lg bg-muted p-3 text-sm">The last guests have left; the table needs clearing.<Button size="sm" variant="outline" loading={clear.isPending} onClick={() => clear.mutate(picked.id)}><Sparkles /> Cleared</Button></div>}
              {pickedStatus && pickedStatus.bills.length > 0 && (
                <div className="divide-y rounded-lg border">
                  {pickedStatus.bills.map((b) => (
                    <button key={b.orderId} className="flex w-full items-center justify-between gap-2 px-3 py-2 text-left text-sm hover:bg-secondary/60" onClick={() => onOpenBill(b.orderId)}>
                      <span><b>{b.number}</b> · {b.covers} pax · {b.waiterName ?? '—'} · {minutes(b.openedAt)} min{b.billPrinted && <Badge variant="warning" className="ml-1">bill</Badge>}</span>
                      <span className="tabular-nums">{formatMoney(b.balance)}</span>
                    </button>
                  ))}
                </div>
              )}
              <div className="flex items-end gap-2">
                <Field label="Guests"><Input type="number" min={1} max={50} className="w-24" value={covers} onChange={(e) => setCovers(e.target.value)} /></Field>
                <Button className="flex-1" onClick={() => { onNewBill(picked, Math.max(1, Number(covers) || 1)); setPicked(null) }}><Users /> {pickedStatus?.bills.length ? 'Another bill on this table' : 'Seat guests'}</Button>
              </div>
              {picked.waiterName && <div className="text-xs text-muted-foreground">Section: {picked.waiterName}</div>}
            </div>
          )}
        </DialogContent>
      </Dialog>
    </div>
  )
}

/** Choose a table (move a bill or seat a split bill elsewhere). */
export function MoveTableDialog({ open, outletId, current, onPick, onClose }: { open: boolean; outletId: string; current?: string | null; onPick: (t: DiningTable) => void; onClose: () => void }) {
  const plan = useFloorPlan(open ? outletId : null)
  const board = useTableBoard(outletId, open)
  const [area, setArea] = useState('')
  useEffect(() => { if (open && !area && plan.data?.areas[0]) setArea(plan.data.areas[0].id) }, [open, plan.data, area])
  const status = useMemo(() => new Map((board.data ?? []).map((s) => [s.tableId, s])), [board.data])
  return (
    <Dialog open={open} onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Move to table" className="max-w-4xl">
        <div className="flex gap-1 overflow-x-auto">{plan.data?.areas.map((a) => <Button key={a.id} size="sm" variant={area === a.id ? 'default' : 'secondary'} onClick={() => setArea(a.id)}>{a.name}</Button>)}</div>
        {plan.data ? <TableMap tables={plan.data.tables.filter((t) => t.areaId === area)} status={status} selected={current} onPick={(t) => t.id !== current && onPick(t)} /> : <Loading />}
      </DialogContent>
    </Dialog>
  )
}

/** Split: choose how many of each item go to a new bill (or onto another open bill). */
export function SplitDialog({ order, others, onDone, onClose }: { order: OrderDto | null; others: OrderSummary[]; onDone: (r: { source: OrderDto; target: OrderDto }) => void; onClose: () => void }) {
  const [qty, setQty] = useState<Record<string, number>>({})
  const [target, setTarget] = useState('')
  useEffect(() => { setQty({}); setTarget('') }, [order?.id])
  const go = useMutation({
    mutationFn: () => post<{ source: OrderDto; target: OrderDto }>(`/api/orders/${order!.id}/transfer-lines`, {
      targetOrderId: target || null, newOrderId: target ? null : uuid(),
      lines: Object.entries(qty).filter(([, q]) => q > 0).map(([lineId, q]) => ({ lineId, qty: q, newLineId: uuid() })),
    }),
    onSuccess: (r) => { toast.success(target ? `Moved to ${r.target.number}` : `New bill ${r.target.number}`); onDone(r) },
  })
  if (!order) return null
  const lines = order.lines.filter((l) => !l.isVoided)
  const moving = Object.values(qty).reduce((a, b) => a + b, 0)
  const movedValue = lines.reduce((s, l) => s + (l.qty ? (l.lineTotal / l.qty) * (qty[l.id] ?? 0) : 0), 0)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Split ${order.number}`}>
        <div className="max-h-[50vh] divide-y overflow-y-auto rounded-lg border">
          {lines.map((l) => {
            const q = qty[l.id] ?? 0
            return (
              <div key={l.id} className="flex items-center gap-2 px-3 py-2 text-sm">
                <div className="min-w-0 flex-1"><div className="truncate font-medium">{l.name}</div><div className="text-xs text-muted-foreground">{l.qty} × {formatMoney(l.qty ? l.lineTotal / l.qty : 0)}</div></div>
                <Button size="sm" variant="outline" className="h-9 w-9 p-0" disabled={q <= 0} onClick={() => setQty({ ...qty, [l.id]: Math.max(0, q - 1) })}>−</Button>
                <span className="w-8 text-center tabular-nums">{q}</span>
                <Button size="sm" variant="outline" className="h-9 w-9 p-0" disabled={q >= l.qty} onClick={() => setQty({ ...qty, [l.id]: Math.min(l.qty, q + 1) })}>+</Button>
                <Button size="sm" variant="ghost" onClick={() => setQty({ ...qty, [l.id]: l.qty })}>All</Button>
              </div>
            )
          })}
        </div>
        <Field label="Move to">
          <Select value={target} onChange={(e) => setTarget(e.target.value)}>
            <option value="">A new bill (same table)</option>
            {others.filter((o) => o.id !== order.id).map((o) => <option key={o.id} value={o.id}>{o.number}{o.tableName ? ` · ${o.tableName}` : ''} · {formatMoney(o.total)}</option>)}
          </Select>
        </Field>
        {go.error && <ErrorBox error={go.error} />}
        <DialogFooter>
          <span className="mr-auto self-center text-sm text-muted-foreground">{moving} item(s) · about {formatMoney(movedValue)}</span>
          <Button variant="ghost" onClick={onClose}>Cancel</Button>
          <Button disabled={moving === 0} loading={go.isPending} onClick={() => go.mutate()}>Split</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

/** Merge other open bills into the one on screen. */
export function MergeDialog({ order, others, onDone, onClose }: { order: OrderDto | null; others: OrderSummary[]; onDone: (o: OrderDto) => void; onClose: () => void }) {
  const [sel, setSel] = useState<string[]>([])
  useEffect(() => setSel([]), [order?.id])
  const go = useMutation({ mutationFn: () => post<OrderDto>(`/api/orders/${order!.id}/merge`, { sourceOrderIds: sel }), onSuccess: (o) => { toast.success(`Merged into ${o.number}`); onDone(o) } })
  if (!order) return null
  const list = others.filter((o) => o.id !== order.id && o.amountPaid === 0)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Merge into ${order.number}`}>
        {list.length === 0 ? <div className="text-sm text-muted-foreground">No other unpaid open bills in this outlet.</div> : (
          <div className="max-h-[50vh] divide-y overflow-y-auto rounded-lg border">
            {list.map((o) => (
              <label key={o.id} className="flex cursor-pointer items-center gap-3 px-3 py-2 text-sm">
                <input type="checkbox" className="h-5 w-5" checked={sel.includes(o.id)} onChange={(e) => setSel(e.target.checked ? [...sel, o.id] : sel.filter((x) => x !== o.id))} />
                <span className="flex-1"><b>{o.number}</b>{o.tableName ? ` · ${o.tableName}` : ''} · {o.lineCount} item(s)</span>
                <span className="tabular-nums">{formatMoney(o.total)}</span>
              </label>
            ))}
          </div>
        )}
        {go.error && <ErrorBox error={go.error} />}
        <DialogFooter><Button variant="ghost" onClick={onClose}>Cancel</Button><Button disabled={sel.length === 0} loading={go.isPending} onClick={() => go.mutate()}>Merge {sel.length || ''}</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

export function WaiterDialog({ open, outletId, current, onPick, onClose }: { open: boolean; outletId: string | null; current?: string | null; onPick: (w: Waiter) => void; onClose: () => void }) {
  const waiters = useWaiters(open ? outletId : null)
  return (
    <Dialog open={open} onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Hand the bill to">
        {waiters.isLoading ? <Loading /> : (
          <div className="grid grid-cols-2 gap-2">
            {waiters.data?.map((w) => <Button key={w.id} variant={w.id === current ? 'accent' : 'outline'} onClick={() => onPick(w)}>{w.name}</Button>)}
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}

/** Deliveries not yet handed over: dispatch with a rider, mark delivered. */
export function DeliveriesDialog({ open, onOpen, onClose }: { open: boolean; onOpen: (orderId: string) => void; onClose: () => void }) {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['orders', 'deliveries'], enabled: open, refetchInterval: open ? 15_000 : false, queryFn: () => get<{ items: OrderSummary[] }>('/api/orders', { type: 'Delivery', activeDelivery: true, pageSize: 100 }) })
  const [rider, setRider] = useState<Record<string, string>>({})
  const act = useMutation({
    mutationFn: ({ id, status }: { id: string; status: 'Dispatched' | 'Delivered' }) => post<OrderDto>(`/api/orders/${id}/delivery`, { status, riderName: rider[id] || null }),
    onSuccess: (o) => { qc.invalidateQueries({ queryKey: ['orders'] }); toast.success(`${o.number}: ${o.deliveryStatus === 'Delivered' ? 'delivered' : `out with ${o.riderName}`}`) },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open={open} onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Deliveries" className="max-w-2xl">
        {q.isLoading && <Loading />}
        {q.data?.items.length === 0 && <div className="text-sm text-muted-foreground">No deliveries waiting.</div>}
        <div className="max-h-[60vh] divide-y overflow-y-auto">
          {q.data?.items.map((o) => (
            <div key={o.id} className="flex flex-wrap items-center gap-2 py-2 text-sm">
              <button className="min-w-0 flex-1 text-left" onClick={() => onOpen(o.id)}>
                <b>{o.number}</b> · {o.customerName ?? 'Customer'}{o.customerPhone ? ` · ${o.customerPhone}` : ''}
                <div className="text-xs text-muted-foreground">{formatMoney(o.total)} · {o.amountPaid >= o.total - 0.004 ? 'paid' : 'to collect'} · {o.deliveryStatus}</div>
              </button>
              {o.deliveryStatus === 'Pending' && <Input className="h-9 w-32" placeholder="Rider" value={rider[o.id] ?? ''} onChange={(e) => setRider({ ...rider, [o.id]: e.target.value })} />}
              {o.deliveryStatus === 'Pending' && <Button size="sm" variant="outline" onClick={() => act.mutate({ id: o.id, status: 'Dispatched' })}><Bike /> Out</Button>}
              <Button size="sm" variant="outline" onClick={() => act.mutate({ id: o.id, status: 'Delivered' })}><CheckCircle2 /> Delivered</Button>
            </div>
          ))}
        </div>
      </DialogContent>
    </Dialog>
  )
}
