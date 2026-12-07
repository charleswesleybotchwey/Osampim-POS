import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { get, post } from '@/lib/api'
import { uuid, formatDateTime } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Card, CardContent } from '@/components/ui/card'
import { Dialog, DialogContent } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { LinesEditor, LocationSelect, toRequestLines, useItems, useLocations, type LineState } from './shared'
import type { MovementKind, StockDocument } from './types'

function useInvalidateStock() {
  const qc = useQueryClient()
  return () => ['inv-stock', 'inv-alerts', 'inv-docs', 'inv-items-all', 'inv-moves'].forEach((k) => qc.invalidateQueries({ queryKey: [k] }))
}

export function ReceivePage() {
  const locations = useLocations()
  const items = useItems()
  const invalidate = useInvalidateStock()
  const [locationId, setLocationId] = useState('')
  const [supplier, setSupplier] = useState('')
  const [reference, setReference] = useState('')
  const [notes, setNotes] = useState('')
  const [lines, setLines] = useState<LineState[]>([])
  const [done, setDone] = useState<StockDocument | null>(null)
  const loc = locationId || locations.data?.find((l) => l.isDefault)?.id || ''
  const m = useMutation({
    mutationFn: () => post<StockDocument>('/api/inventory/receipts', { id: uuid(), locationId: loc, supplier: supplier || null, reference: reference || null, notes: notes || null, lines: toRequestLines(lines) }),
    onSuccess: (d) => { toast.success(`${d.number} posted · ${formatMoney(d.totalValue)}`); setDone(d); setLines([]); setReference(''); setNotes(''); invalidate() },
  })
  if (locations.isLoading || items.isLoading) return <Loading />
  return (
    <>
      <PageHeader title="Receive goods" description="Goods received note: adds stock at cost and updates the average cost. Purchase orders arrive in the procurement sprint." />
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); m.mutate() }}>
        <Card><CardContent className="grid gap-3 pt-5 md:grid-cols-3">
          <Field label="Into location"><LocationSelect value={loc} onChange={setLocationId} locations={locations.data} /></Field>
          <Field label="Supplier"><Input value={supplier} onChange={(e) => setSupplier(e.target.value)} placeholder="e.g. Kasapreko depot" /></Field>
          <Field label="Invoice / waybill no."><Input value={reference} onChange={(e) => setReference(e.target.value)} /></Field>
        </CardContent></Card>
        <LinesEditor lines={lines} setLines={setLines} items={items.data ?? []} withCost withBatch />
        <Field label="Notes"><Textarea rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
        {m.error && <ErrorBox error={m.error} />}
        <div className="flex justify-end"><Button type="submit" size="lg" disabled={!loc || lines.length === 0} loading={m.isPending}>Post receipt</Button></div>
      </form>
      <DocumentDialog doc={done} onClose={() => setDone(null)} />
    </>
  )
}

const ADJ_KINDS: { value: MovementKind; label: string; hint: string }[] = [
  { value: 'Wastage', label: 'Wastage / spill', hint: 'Quantity lost' },
  { value: 'Breakage', label: 'Breakage', hint: 'Quantity broken' },
  { value: 'Damage', label: 'Damaged', hint: 'Quantity damaged' },
  { value: 'Expiry', label: 'Expired', hint: 'Quantity expired' },
  { value: 'Adjustment', label: 'Correction (±)', hint: '+ found, − missing' },
  { value: 'Opening', label: 'Opening balance', hint: 'Quantity and cost on go-live' },
]

export function AdjustPage() {
  const locations = useLocations()
  const items = useItems()
  const invalidate = useInvalidateStock()
  const [locationId, setLocationId] = useState('')
  const [kind, setKind] = useState<MovementKind>('Wastage')
  const [reason, setReason] = useState('')
  const [lines, setLines] = useState<LineState[]>([])
  const [done, setDone] = useState<StockDocument | null>(null)
  const loc = locationId || locations.data?.find((l) => l.isDefault)?.id || ''
  const m = useMutation({
    mutationFn: () => post<StockDocument>('/api/inventory/adjustments', { id: uuid(), locationId: loc, kind, reason, lines: toRequestLines(lines) }),
    onSuccess: (d) => { toast.success(`${d.number} posted`); setDone(d); setLines([]); setReason(''); invalidate() },
  })
  if (locations.isLoading || items.isLoading) return <Loading />
  const meta = ADJ_KINDS.find((k) => k.value === kind)!
  return (
    <>
      <PageHeader title="Adjust stock" description="Every adjustment needs a reason and is kept in the audit trail. Use stock counts for full recounts." />
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); m.mutate() }}>
        <Card><CardContent className="space-y-3 pt-5">
          <div className="grid gap-3 md:grid-cols-2">
            <Field label="Location"><LocationSelect value={loc} onChange={setLocationId} locations={locations.data} /></Field>
            <Field label="Reason (required)"><Input value={reason} onChange={(e) => setReason(e.target.value)} required placeholder="e.g. Bottle dropped during service" /></Field>
          </div>
          <div className="flex flex-wrap gap-2">{ADJ_KINDS.map((k) => <Button key={k.value} type="button" size="sm" variant={kind === k.value ? 'accent' : 'outline'} onClick={() => setKind(k.value)}>{k.label}</Button>)}</div>
          <p className="text-xs text-muted-foreground">Quantity: {meta.hint}.</p>
        </CardContent></Card>
        <LinesEditor lines={lines} setLines={setLines} items={items.data ?? []} withCost={kind === 'Opening' || kind === 'Adjustment'} withBatch={kind === 'Opening'} signed={kind === 'Adjustment'} />
        {m.error && <ErrorBox error={m.error} />}
        <div className="flex justify-end"><Button type="submit" size="lg" variant={kind === 'Opening' || kind === 'Adjustment' ? 'default' : 'destructive'} disabled={!loc || lines.length === 0 || !reason.trim()} loading={m.isPending}>Post {meta.label.toLowerCase()}</Button></div>
      </form>
      <DocumentDialog doc={done} onClose={() => setDone(null)} />
    </>
  )
}

export function DocumentsPage() {
  const [type, setType] = useState('')
  const [open, setOpen] = useState<string | null>(null)
  const q = useQuery({ queryKey: ['inv-docs', type], queryFn: () => get<{ items: StockDocument[] }>('/api/inventory/documents', { type, pageSize: 100 }) })
  const doc = useQuery({ queryKey: ['inv-doc', open], enabled: !!open, queryFn: () => get<StockDocument>(`/api/inventory/documents/${open}`) })
  return (
    <>
      <PageHeader title="Receipts & adjustments" description="Posted documents. They cannot be edited; post a correcting adjustment instead." />
      <div className="mb-4 w-full sm:w-56"><Select value={type} onChange={(e) => setType(e.target.value)}><option value="">All documents</option><option value="Receipt">Goods received</option><option value="Adjustment">Adjustments</option></Select></div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>Number</TH><TH>Date</TH><TH>Type</TH><TH>Location</TH><TH>Supplier / reason</TH><TH className="text-right">Value</TH></TR></THead>
          <TBody>
            {q.data?.items.map((d) => (
              <TR key={d.id} className="cursor-pointer" onClick={() => setOpen(d.id)}>
                <TD className="font-mono text-xs">{d.number}</TD>
                <TD className="text-muted-foreground">{formatDateTime(d.postedAt)}</TD>
                <TD><Badge variant={d.type === 'Receipt' ? 'success' : 'secondary'}>{d.type === 'Receipt' ? 'GRN' : d.kind}</Badge></TD>
                <TD>{d.locationName}</TD>
                <TD>{d.supplier ?? d.reason}{d.reference ? <span className="text-muted-foreground"> · {d.reference}</span> : null}</TD>
                <TD className="text-right tabular-nums">{formatMoney(d.totalValue)}</TD>
              </TR>
            ))}
            {q.data?.items.length === 0 && <EmptyRow colSpan={6}>No documents yet.</EmptyRow>}
          </TBody>
        </Table>
      )}
      <DocumentDialog doc={doc.data ?? null} onClose={() => setOpen(null)} />
    </>
  )
}

function DocumentDialog({ doc, onClose }: { doc: StockDocument | null; onClose: () => void }) {
  if (!doc) return null
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`${doc.number} · ${doc.type === 'Receipt' ? 'Goods received' : doc.kind}`} description={`${doc.locationName} · ${formatDateTime(doc.postedAt)}${doc.supplier ? ' · ' + doc.supplier : ''}${doc.reason ? ' · ' + doc.reason : ''}`} className="max-w-2xl">
        <Table>
          <THead><TR><TH>Item</TH><TH className="text-right">Qty</TH><TH className="text-right">Unit cost</TH><TH className="text-right">Value</TH></TR></THead>
          <TBody>
            {doc.lines.map((l) => <TR key={l.id}><TD>{l.itemName}{l.lot ? <div className="text-xs text-muted-foreground">lot {l.lot}{l.expiry ? ` · exp ${l.expiry}` : ''}</div> : null}</TD><TD className="text-right tabular-nums">{l.qty} {l.baseUnit}</TD><TD className="text-right tabular-nums">{formatMoney(l.unitCost)}</TD><TD className="text-right tabular-nums">{formatMoney(l.value)}</TD></TR>)}
          </TBody>
        </Table>
        <div className="text-right text-sm">Total <b>{formatMoney(doc.totalValue)}</b></div>
      </DialogContent>
    </Dialog>
  )
}
