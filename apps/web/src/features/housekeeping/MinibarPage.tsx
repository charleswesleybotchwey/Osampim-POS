import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Minus, Plus } from 'lucide-react'
import { get, post } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { formatDateTime, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { useBoard } from './shared'
import type { MinibarCharge, MinibarConsumption, MinibarItem } from './types'

const today = () => new Date().toLocaleDateString('en-CA')

/** Count what was taken from a room's minibar and charge it to the guest's bill; see what was used to restock. */
export function MinibarPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const items = useQuery({ queryKey: ['minibar-items'], queryFn: () => get<MinibarItem[]>('/api/housekeeping/minibar/items') })
  const board = useBoard()
  const [from, setFrom] = useState(today()); const [to, setTo] = useState(today())
  const charges = useQuery({ queryKey: ['minibar-charges', from, to], queryFn: () => get<MinibarCharge[]>('/api/housekeeping/minibar/charges', { from, to }) })
  const consumption = useQuery({ queryKey: ['minibar-consumption', from, to], queryFn: () => get<MinibarConsumption[]>('/api/housekeeping/minibar/consumption', { from, to }) })
  const [roomId, setRoomId] = useState(''); const [qty, setQty] = useState<Record<string, number>>({}); const [key, setKey] = useState(uuid)
  const occupied = (board.data?.rooms ?? []).filter((r) => r.occupied)
  const active = (items.data ?? []).filter((i) => i.isActive)
  const total = useMemo(() => active.reduce((s, i) => s + (qty[i.id] ?? 0) * i.price, 0), [active, qty])
  const charge = useMutation({
    mutationFn: () => post<MinibarCharge>('/api/housekeeping/minibar/charges', { id: key, roomId, lines: Object.entries(qty).filter(([, q]) => q > 0).map(([itemId, q]) => ({ itemId, qty: q })) }),
    onSuccess: (c) => { toast.success(`${formatMoney(c.total)} charged to room ${c.roomNumber}`); setQty({}); setKey(uuid()); qc.invalidateQueries({ queryKey: ['minibar-charges'] }); qc.invalidateQueries({ queryKey: ['minibar-consumption'] }) },
    onError: (e) => toast.error(e.message),
  })
  if (items.isLoading) return <Loading />
  if (items.error) return <ErrorBox error={items.error} />
  const bump = (id: string, d: number) => setQty({ ...qty, [id]: Math.max(0, (qty[id] ?? 0) + d) })
  return (
    <>
      <PageHeader title="Minibar" description="Charges go straight to the in-house guest's folio (prices include tax)." />
      <div className="grid gap-6 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.2fr)]">
        {has('housekeeping.minibar') && (
          <form className="space-y-3 rounded-xl border bg-card p-4" onSubmit={(e) => { e.preventDefault(); if (roomId && total > 0) charge.mutate() }}>
            <Field label="Room">
              <Select value={roomId} onChange={(e) => setRoomId(e.target.value)}>
                <option value="">Choose an occupied room…</option>
                {occupied.map((r) => <option key={r.roomId} value={r.roomId}>{r.number} · {r.guestName}</option>)}
              </Select>
            </Field>
            {active.length === 0 && <p className="text-sm text-muted-foreground">No minibar items yet. Add them under Setup.</p>}
            <div className="divide-y rounded-lg border">
              {active.map((i) => (
                <div key={i.id} className="flex items-center justify-between gap-2 px-3 py-2">
                  <div className="min-w-0"><div className="truncate text-sm font-medium">{i.name}</div><div className="text-xs text-muted-foreground">{formatMoney(i.price)} · par {i.par}</div></div>
                  <div className="flex items-center gap-1">
                    <Button type="button" variant="outline" size="icon" className="h-9 w-9" onClick={() => bump(i.id, -1)}><Minus /></Button>
                    <span className="w-8 text-center tabular-nums">{qty[i.id] ?? 0}</span>
                    <Button type="button" variant="outline" size="icon" className="h-9 w-9" onClick={() => bump(i.id, 1)}><Plus /></Button>
                  </div>
                </div>
              ))}
            </div>
            <div className="flex items-center justify-between">
              <span className="text-lg font-semibold tabular-nums">{formatMoney(total)}</span>
              <Button type="submit" disabled={!roomId || total <= 0} loading={charge.isPending}>Charge to room</Button>
            </div>
          </form>
        )}
        <div className="space-y-4">
          <div className="flex flex-wrap items-end gap-2">
            <Field label="From"><Input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
            <Field label="To"><Input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
          </div>
          <div>
            <h3 className="mb-2 text-sm font-semibold">Used (restock list)</h3>
            <Table>
              <THead><TR><TH>Item</TH><TH className="text-right">Qty</TH><TH className="text-right">Value</TH></TR></THead>
              <TBody>
                {(consumption.data ?? []).length === 0 && <EmptyRow colSpan={3}>Nothing charged in this period.</EmptyRow>}
                {consumption.data?.map((c) => <TR key={c.itemId}><TD>{c.name}</TD><TD className="text-right">{c.qty}</TD><TD className="text-right tabular-nums">{formatMoney(c.amount)}</TD></TR>)}
              </TBody>
            </Table>
          </div>
          <div>
            <h3 className="mb-2 text-sm font-semibold">Charges</h3>
            <Table>
              <THead><TR><TH>When</TH><TH>Room</TH><TH>Items</TH><TH className="text-right">Total</TH></TR></THead>
              <TBody>
                {(charges.data ?? []).length === 0 && <EmptyRow colSpan={4}>No charges.</EmptyRow>}
                {charges.data?.map((c) => (
                  <TR key={c.id}><TD className="whitespace-nowrap text-xs">{formatDateTime(c.postedAt)}<div className="text-muted-foreground">{c.postedByName}</div></TD><TD className="font-medium">{c.roomNumber}</TD>
                    <TD className="text-sm">{c.lines.map((l) => `${l.qty}× ${l.name}`).join(', ')}</TD><TD className="text-right tabular-nums">{formatMoney(c.total)}</TD></TR>
                ))}
              </TBody>
            </Table>
          </div>
        </div>
      </div>
    </>
  )
}
