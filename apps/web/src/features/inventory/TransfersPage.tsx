import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus } from 'lucide-react'
import { get, post } from '@/lib/api'
import { uuid, formatDateTime } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { LinesEditor, LocationSelect, useItems, useLocations, type LineState } from './shared'
import type { Location, Transfer, TransferStatus } from './types'

const STATUS_VARIANT: Record<TransferStatus, 'secondary' | 'accent' | 'warning' | 'success' | 'destructive'> = { Requested: 'warning', Approved: 'accent', Issued: 'secondary', Received: 'success', Rejected: 'destructive', Cancelled: 'destructive' }

export function TransfersPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [status, setStatus] = useState('')
  const [creating, setCreating] = useState(false)
  const [openId, setOpenId] = useState<string | null>(null)
  const q = useQuery({ queryKey: ['inv-transfers', status], queryFn: () => get<{ items: Transfer[] }>('/api/inventory/transfers', { status, pageSize: 100 }) })
  const open = q.data?.items.find((t) => t.id === openId) ?? null
  const refresh = () => ['inv-transfers', 'inv-stock', 'inv-alerts'].forEach((k) => qc.invalidateQueries({ queryKey: [k] }))
  return (
    <>
      <PageHeader title="Transfers" description="Move stock between stores: request → approve → issue (stock leaves) → receive (stock arrives)."
        actions={has('inventory.transfer.request') && <Button onClick={() => setCreating(true)}><Plus /> Request transfer</Button>} />
      <div className="mb-4 w-full sm:w-56"><Select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All statuses</option>{['Requested', 'Approved', 'Issued', 'Received', 'Rejected'].map((s) => <option key={s}>{s}</option>)}</Select></div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>Number</TH><TH>Requested</TH><TH>From → to</TH><TH>Items</TH><TH>Status</TH></TR></THead>
          <TBody>
            {q.data?.items.map((t) => (
              <TR key={t.id} className="cursor-pointer" onClick={() => setOpenId(t.id)}>
                <TD className="font-mono text-xs">{t.number}</TD>
                <TD className="text-muted-foreground">{formatDateTime(t.requestedAt)}</TD>
                <TD>{t.fromLocationName} → {t.toLocationName}{t.interBranch && <Badge variant="outline" className="ml-2">Between branches</Badge>}</TD>
                <TD>{t.lines.length}</TD>
                <TD><Badge variant={STATUS_VARIANT[t.status]}>{t.status}</Badge></TD>
              </TR>
            ))}
            {q.data?.items.length === 0 && <EmptyRow colSpan={5}>No transfers.</EmptyRow>}
          </TBody>
        </Table>
      )}
      {creating && <CreateTransferDialog onClose={() => setCreating(false)} onCreated={() => { setCreating(false); refresh() }} />}
      {open && <TransferDialog transfer={open} onClose={() => setOpenId(null)} onChanged={refresh} />}
    </>
  )
}

function CreateTransferDialog({ onClose, onCreated }: { onClose: () => void; onCreated: () => void }) {
  const locations = useLocations()
  const others = useQuery({ queryKey: ['inv-other-locations'], queryFn: () => get<Location[]>('/api/inventory/locations/other-branches') })
  const branches = useQuery({ queryKey: ['branches'], queryFn: () => get<{ id: string; name: string }[]>('/api/branches') })
  const [between, setBetween] = useState<'' | 'from' | 'to'>('')
  const label = (l: Location) => ({ ...l, name: `${branches.data?.find((b) => b.id === l.branchId)?.name ?? 'Other branch'} · ${l.name}` })
  const items = useItems()
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [notes, setNotes] = useState('')
  const [lines, setLines] = useState<LineState[]>([])
  const fromList = between === 'from' ? others.data?.map(label) : locations.data
  const toList = (between === 'to' ? others.data?.map(label) : locations.data)?.filter((l) => l.id !== (from || ''))
  const fromId = from || (between === 'from' ? '' : locations.data?.find((l) => l.isDefault)?.id || '')
  const m = useMutation({
    mutationFn: () => post<Transfer>('/api/inventory/transfers', { id: uuid(), fromLocationId: fromId, toLocationId: to, notes: notes || null, lines: lines.filter((l) => Number(l.qty) > 0).map((l) => ({ itemId: l.itemId, qty: Number(l.qty), unit: l.unit || null, note: null })) }),
    onSuccess: (t) => { toast.success(`${t.number} requested`); onCreated() },
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Request transfer" className="max-w-3xl">
        {locations.isLoading || items.isLoading ? <Loading /> : (
          <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); m.mutate() }}>
            {(others.data?.length ?? 0) > 0 && (
              <div className="flex flex-wrap gap-1 text-sm" role="radiogroup" aria-label="Kind of transfer">
                {([['', 'Within this branch'], ['from', 'From another branch'], ['to', 'To another branch']] as const).map(([v, l]) => (
                  <Button key={v} type="button" size="sm" role="radio" aria-checked={between === v} variant={between === v ? 'default' : 'secondary'}
                    onClick={() => { setBetween(v); setFrom(''); setTo('') }}>{l}</Button>
                ))}
              </div>
            )}
            <div className="grid gap-3 sm:grid-cols-2">
              <Field label="From"><LocationSelect value={fromId} onChange={setFrom} locations={fromList} /></Field>
              <Field label="To"><LocationSelect value={to} onChange={setTo} locations={toList?.filter((l) => l.id !== fromId)} /></Field>
            </div>
            {between && <p className="text-sm text-muted-foreground">The sending branch approves and issues; your branch books the stock in. Value moves through goods in transit until it is received.</p>}
            <LinesEditor lines={lines} setLines={setLines} items={items.data ?? []} />
            <Field label="Notes"><Input value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
            {m.error && <ErrorBox error={m.error} />}
            <DialogFooter><Button type="submit" disabled={!fromId || !to || lines.length === 0} loading={m.isPending}>Send request</Button></DialogFooter>
          </form>
        )}
      </DialogContent>
    </Dialog>
  )
}

function TransferDialog({ transfer: t, onClose, onChanged }: { transfer: Transfer; onClose: () => void; onChanged: () => void }) {
  const has = useSession((s) => s.has)
  const [qty, setQty] = useState<Record<string, string>>({})
  const [notes, setNotes] = useState('')
  const action = useMutation({
    mutationFn: async (kind: 'approve' | 'reject' | 'issue' | 'receive') => {
      if (kind === 'reject') { const reason = prompt('Reason for rejecting?'); if (!reason) throw new Error('Rejection needs a reason.'); return post<Transfer>(`/api/inventory/transfers/${t.id}/reject`, { reason }) }
      if (kind === 'approve') return post<Transfer>(`/api/inventory/transfers/${t.id}/approve`)
      const lines = t.lines.map((l) => ({ lineId: l.id, qty: qty[l.id] === undefined || qty[l.id] === '' ? (kind === 'issue' ? l.qtyRequested : l.qtyIssued) : Number(qty[l.id]), note: null }))
      return post<Transfer>(`/api/inventory/transfers/${t.id}/${kind}`, kind === 'issue' ? { lines } : { lines, notes: notes || null })
    },
    onSuccess: (r) => { toast.success(`${r.number}: ${r.status}`); setQty({}); onChanged() },
  })
  const editable = t.status === 'Approved' ? 'issue' : t.status === 'Issued' ? 'receive' : null
  const value = t.lines.reduce((s, l) => s + l.qtyIssued * l.unitCost, 0)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`${t.number} · ${t.fromLocationName} → ${t.toLocationName}`} description={`${t.status}${t.rejectReason ? ' — ' + t.rejectReason : ''}${t.notes ? ' · ' + t.notes : ''}`} className="max-w-2xl">
        <Table>
          <THead><TR><TH>Item</TH><TH className="text-right">Requested</TH><TH className="text-right">Issued</TH><TH className="text-right">Received</TH></TR></THead>
          <TBody>
            {t.lines.map((l) => (
              <TR key={l.id}>
                <TD>{l.itemName}<div className="text-xs text-muted-foreground">{l.baseUnit}</div></TD>
                <TD className="text-right tabular-nums">{l.qtyRequested}</TD>
                <TD className="text-right tabular-nums">{editable === 'issue' ? <Input className="ml-auto h-9 w-24 text-right" type="number" step="any" min={0} placeholder={String(l.qtyRequested)} value={qty[l.id] ?? ''} onChange={(e) => setQty({ ...qty, [l.id]: e.target.value })} /> : l.qtyIssued}</TD>
                <TD className="text-right tabular-nums">{editable === 'receive' ? <Input className="ml-auto h-9 w-24 text-right" type="number" step="any" min={0} max={l.qtyIssued} placeholder={String(l.qtyIssued)} value={qty[l.id] ?? ''} onChange={(e) => setQty({ ...qty, [l.id]: e.target.value })} /> : l.qtyReceived}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
        {value > 0 && <div className="text-right text-sm text-muted-foreground">Issued value {formatMoney(value)}</div>}
        {editable === 'receive' && <Field label="Receiving notes (shortfalls are written off as wastage)"><Textarea rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>}
        {action.error && <ErrorBox error={action.error} />}
        <DialogFooter>
          {(t.status === 'Requested' || t.status === 'Approved') && has('inventory.transfer.approve') && <Button variant="ghost" onClick={() => action.mutate('reject')}>Reject</Button>}
          {t.status === 'Requested' && has('inventory.transfer.approve') && <Button onClick={() => action.mutate('approve')} loading={action.isPending}>Approve</Button>}
          {t.status === 'Approved' && has('inventory.transfer') && <Button onClick={() => action.mutate('issue')} loading={action.isPending}>Issue stock</Button>}
          {t.status === 'Issued' && has('inventory.transfer.request') && <Button onClick={() => action.mutate('receive')} loading={action.isPending}>Confirm received</Button>}
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
