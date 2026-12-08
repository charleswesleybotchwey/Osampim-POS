import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Printer, PackageCheck, FileText, Undo2 } from 'lucide-react'
import { get, post } from '@/lib/api'
import { cn, uuid } from '@/lib/utils'
import { printTables } from '@/lib/export'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { BudgetNote, DepartmentSelect, LineEditor, LocationSelect, ORDER_LABEL, StatusBadge, SupplierSelect, blankLine, money, qty, todayIso, useMe, useProcSettings, type EditLine } from './shared'
import type { Invoice, Order, OrderStatus, OrderSummary, Receipt, Requisition, SupplierReturn } from './types'

export function OrdersPage() {
  const has = useSession((s) => s.has)
  const [status, setStatus] = useState<OrderStatus | ''>('')
  const [search, setSearch] = useState('')
  const list = useQuery({ queryKey: ['proc-orders', status, search], queryFn: () => get<OrderSummary[]>('/api/procurement/orders', { status: status || undefined, search: search || undefined }) })
  const [edit, setEdit] = useState<Order | 'new' | null>(null)
  const [open, setOpen] = useState<string | null>(null)
  return (
    <>
      <PageHeader title="Purchase orders" description="Orders within the approval limit are approved when submitted; larger ones wait for a second person. Large orders need competing quotes or a reason."
        actions={has('procurement.po.create') && <Button onClick={() => setEdit('new')}><Plus /> Purchase order</Button>} />
      <div className="mb-3 flex flex-wrap gap-2">
        <Select className="h-9 w-48" value={status} onChange={(e) => setStatus(e.target.value as OrderStatus | '')}>
          <option value="">All statuses</option>{(Object.keys(ORDER_LABEL) as OrderStatus[]).map((s) => <option key={s} value={s}>{ORDER_LABEL[s]}</option>)}
        </Select>
        <Input className="h-9 w-56" placeholder="Search number or supplier" value={search} onChange={(e) => setSearch(e.target.value)} />
      </div>
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Order</TH><TH>Supplier</TH><TH>Department</TH><TH>Expected</TH><TH className="text-right">Total</TH><TH>Status</TH></TR></THead>
            <TBody>
              {list.data!.length === 0 && <EmptyRow colSpan={6}>No purchase orders.</EmptyRow>}
              {list.data!.map((o) => (
                <TR key={o.id} className="cursor-pointer" onClick={() => setOpen(o.id)}>
                  <TD className="whitespace-nowrap font-mono text-xs">{o.number}<div className="font-sans text-muted-foreground">{o.orderDate}</div></TD>
                  <TD>{o.supplierName}</TD><TD>{o.department}</TD>
                  <TD className={cn('text-sm', o.late && 'font-medium text-destructive')}>{o.expectedDate ?? '—'}{o.late && ' · late'}</TD>
                  <TD className="text-right tabular-nums">{money(o.total)}</TD>
                  <TD><StatusBadge status={o.status} /></TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      {edit && <OrderEditor order={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onSaved={(o) => { setEdit(null); setOpen(o.id) }} />}
      {open && <OrderDetail id={open} onClose={() => setOpen(null)} onEdit={(o) => { setOpen(null); setEdit(o) }} />}
    </>
  )
}

export function OrderEditor({ order, fromRequisition, onClose, onSaved }: { order?: Order | null; fromRequisition?: Requisition; onClose: () => void; onSaved: (o: Order) => void }) {
  const qc = useQueryClient()
  const settings = useProcSettings()
  const tax = String(settings.data?.defaultTaxRate ?? 20)
  const [id] = useState(() => order?.id ?? uuid())
  const [supplier, setSupplier] = useState(order?.supplierId ?? '')
  const [dept, setDept] = useState(order?.department ?? fromRequisition?.department ?? '')
  const [expected, setExpected] = useState(order?.expectedDate ?? '')
  const [loc, setLoc] = useState(order?.deliverToLocationId ?? fromRequisition?.deliverToLocationId ?? '')
  const [terms, setTerms] = useState(order?.terms ?? ''); const [notes, setNotes] = useState(order?.notes ?? '')
  const [lines, setLines] = useState<EditLine[]>(() => order
    ? order.lines.map((l) => ({ ...blankLine(), itemId: l.itemId ?? '', description: l.itemId ? '' : l.description, unit: l.unit, qty: String(l.qty), price: String(l.unitPrice), taxRate: String(l.taxRate), accountId: l.accountId ?? '', requisitionLineId: l.requisitionLineId }))
    : fromRequisition ? fromRequisition.lines.map((l) => ({ ...blankLine(tax), itemId: l.itemId ?? '', description: l.itemId ? '' : l.description, unit: l.unit, qty: String(l.qty), price: String(l.estimatedUnitCost), accountId: l.accountId ?? '', requisitionLineId: l.id }))
    : [blankLine(tax)])
  const net = lines.reduce((s, l) => s + (Number(l.qty) || 0) * (Number(l.price) || 0), 0)
  const taxTotal = lines.reduce((s, l) => s + (Number(l.qty) || 0) * (Number(l.price) || 0) * (Number(l.taxRate) || 0) / 100, 0)
  const save = useMutation({
    mutationFn: () => post<Order>('/api/procurement/orders', {
      id, supplierId: supplier, department: dept, requisitionId: order?.requisitionId ?? fromRequisition?.id ?? null, orderDate: null, expectedDate: expected || null, deliverToLocationId: loc || null,
      terms: terms || null, notes: notes || null,
      lines: lines.map((l) => ({ itemId: l.itemId || null, requisitionLineId: l.requisitionLineId ?? null, description: l.description, unit: l.unit || null, qty: Number(l.qty), unitPrice: Number(l.price) || 0,
        taxRate: l.taxRate === '' ? null : Number(l.taxRate), accountId: l.itemId ? null : l.accountId || null })),
    }),
    onSuccess: (o) => { toast.success(`${o.number} saved as a draft`); qc.invalidateQueries({ queryKey: ['proc-orders'] }); onSaved(o) },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={order ? `Edit ${order.number}` : fromRequisition ? `Order for ${fromRequisition.number}` : 'New purchase order'} className="max-w-4xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-4">
            <Field label="Supplier"><SupplierSelect value={supplier} onChange={setSupplier} required /></Field>
            <Field label="Department"><DepartmentSelect value={dept} onChange={setDept} /></Field>
            <Field label="Expected delivery"><Input type="date" value={expected} min={todayIso()} onChange={(e) => setExpected(e.target.value)} /></Field>
            <Field label="Deliver to"><LocationSelect value={loc} onChange={setLoc} /></Field>
          </div>
          <LineEditor lines={lines} setLines={setLines} withTax priceLabel="Unit price" />
          <div className="text-right text-sm">Net {money(net)} · input tax {money(taxTotal)} · <span className="font-semibold">total {money(net + taxTotal)}</span></div>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Terms"><Textarea rows={2} value={terms} onChange={(e) => setTerms(e.target.value)} placeholder="Delivery to back gate, 8am–2pm" /></Field>
            <Field label="Notes"><Textarea rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
          </div>
          <DialogFooter><Button type="submit" loading={save.isPending} disabled={!supplier || !dept || lines.length === 0}>Save draft</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export function printOrder(o: Order) {
  printTables({ title: `Purchase order ${o.number}`, subtitle: `${o.supplierName} · ordered ${o.orderDate}${o.expectedDate ? ` · deliver by ${o.expectedDate}` : ''} · ${o.department}` }, [{
    name: 'Items', showTotals: false, rows: o.lines,
    columns: [
      { header: 'Item', kind: 'text', value: (l: Order['lines'][number]) => l.description },
      { header: 'Qty', kind: 'qty', value: (l: Order['lines'][number]) => l.qty },
      { header: 'Unit', kind: 'text', value: (l: Order['lines'][number]) => l.unit },
      { header: 'Unit price', kind: 'money', value: (l: Order['lines'][number]) => l.unitPrice },
      { header: 'Tax %', kind: 'qty', value: (l: Order['lines'][number]) => l.taxRate },
      { header: 'Net', kind: 'money', value: (l: Order['lines'][number]) => l.net },
    ],
  }], [{ label: 'Net', value: money(o.subtotal) }, { label: 'Input tax', value: money(o.taxTotal) }, { label: 'Total', value: money(o.total) },
    { label: 'Approved by', value: o.approvedByName ?? '—' }])
}

function OrderDetail({ id, onClose, onEdit }: { id: string; onClose: () => void; onEdit: (o: Order) => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has); const me = useMe()
  const q = useQuery({ queryKey: ['proc-order', id], queryFn: () => get<Order>(`/api/procurement/orders/${id}`) })
  const [dialog, setDialog] = useState<'receive' | 'invoice' | 'return' | null>(null)
  const refresh = () => { for (const k of ['proc-orders', 'proc-order', 'proc-dash', 'proc-receipts', 'proc-invoices', 'proc-payables', 'proc-reqs']) qc.invalidateQueries({ queryKey: [k] }) }
  const act = useMutation({
    mutationFn: ({ path, body }: { path: string; body?: unknown }) => post<Order>(`/api/procurement/orders/${id}/${path}`, body ?? {}),
    onSuccess: (o) => { toast.success(`${o.number}: ${ORDER_LABEL[o.status].toLowerCase()}`); refresh() },
    onError: (e) => toast.error(e.message),
  })
  const o = q.data
  const submit = useMutation({
    mutationFn: (singleSourceReason: string | null) => post<Order>(`/api/procurement/orders/${id}/submit`, { singleSourceReason }),
    onSuccess: (x) => { toast.success(`${x.number}: ${ORDER_LABEL[x.status].toLowerCase()}`); refresh() },
    onError: (e) => {
      if (!/quotation/i.test(e.message)) { toast.error(e.message); return }
      const r = prompt(`${e.message}\n\nWhy buy from this supplier without competing quotes?`)
      if (r?.trim()) submit.mutate(r.trim())
    },
  })
  return (
    <Dialog open onOpenChange={(x) => !x && onClose()}>
      <DialogContent title={o ? `${o.number} · ${o.supplierName}` : 'Purchase order'} className="max-w-4xl">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : o && (
          <div className="space-y-3">
            <div className="flex flex-wrap items-center gap-2 text-sm"><StatusBadge status={o.status} /><span>{o.department}</span>
              {o.requisitionNumber && <span className="text-muted-foreground">from {o.requisitionNumber}</span>}{o.rfqNumber && <span className="text-muted-foreground">· {o.rfqNumber}</span>}
              {o.late && <span className="font-medium text-destructive">late (expected {o.expectedDate})</span>}</div>
            {(o.approvedByName || o.singleSourceReason || o.decisionNote) && <div className="text-xs text-muted-foreground">
              {o.approvedByName && `${o.status === 'Rejected' ? 'Rejected' : 'Approved'} by ${o.approvedByName}. `}{o.decisionNote && `${o.decisionNote}. `}{o.singleSourceReason && `Single source: ${o.singleSourceReason}`}</div>}
            <div className="overflow-x-auto">
              <Table>
                <THead><TR><TH>Item</TH><TH className="text-right">Ordered</TH><TH className="text-right">Price</TH><TH className="text-right">Received</TH><TH className="text-right">Returned</TH><TH className="text-right">Invoiced</TH><TH className="text-right">Net</TH></TR></THead>
                <TBody>
                  {o.lines.map((l) => (
                    <TR key={l.id}>
                      <TD>{l.description}{!l.itemId && <div className="text-xs text-muted-foreground">service / non-stock</div>}</TD>
                      <TD className="text-right tabular-nums">{qty(l.qty)} {l.unit}</TD><TD className="text-right tabular-nums">{money(l.unitPrice)}<div className="text-xs text-muted-foreground">+{l.taxRate}%</div></TD>
                      <TD className="text-right tabular-nums">{qty(l.qtyReceived)}</TD><TD className="text-right tabular-nums">{l.qtyReturned ? qty(l.qtyReturned) : '—'}</TD>
                      <TD className="text-right tabular-nums">{qty(l.qtyInvoiced)}</TD><TD className="text-right tabular-nums">{money(l.net)}</TD>
                    </TR>
                  ))}
                  <TR><TD colSpan={6} className="text-right">Net · tax · <b>total</b></TD><TD className="text-right tabular-nums">{money(o.subtotal)}<div>{money(o.taxTotal)}</div><b>{money(o.total)}</b></TD></TR>
                </TBody>
              </Table>
            </div>
            <BudgetNote b={o.budget} />
            {(o.receipts.length + o.returns.length + o.invoices.length > 0) && <div className="text-sm text-muted-foreground">
              {[...o.receipts.map((x) => `${x.number} received`), ...o.returns.map((x) => `${x.number} returned`), ...o.invoices.map((x) => `${x.number} ${x.status === 'OnHold' ? 'on hold' : x.status.toLowerCase()}`)].join(' · ')}</div>}
            <DialogFooter className="flex-wrap gap-2">
              <Button variant="outline" onClick={() => printOrder(o)}><Printer /> Print</Button>
              {(o.status === 'Draft' || o.status === 'Rejected') && has('procurement.po.create') && <Button variant="outline" onClick={() => onEdit(o)}>Edit</Button>}
              {o.status === 'Draft' && has('procurement.po.create') && <Button onClick={() => submit.mutate(null)} loading={submit.isPending}>Submit</Button>}
              {o.status === 'PendingApproval' && has('procurement.po.approve') && o.submittedBy !== me && <>
                <Button variant="outline" onClick={() => { const n = prompt('Why is the order rejected?'); if (n?.trim()) act.mutate({ path: 'decide', body: { approve: false, note: n.trim() } }) }}>Reject</Button>
                <Button onClick={() => act.mutate({ path: 'decide', body: { approve: true, note: null } })} loading={act.isPending}>Approve</Button>
              </>}
              {(o.status === 'Approved' || o.status === 'PartReceived') && has('procurement.grn') && <Button onClick={() => setDialog('receive')}><PackageCheck /> Receive goods</Button>}
              {o.receipts.length > 0 && has('procurement.grn') && o.status !== 'Cancelled' && <Button variant="outline" onClick={() => setDialog('return')}><Undo2 /> Return goods</Button>}
              {['PartReceived', 'Received', 'Closed'].includes(o.status) && o.lines.some((l) => l.qtyInvoiceable > 0) && has('procurement.invoice.verify') && <Button variant="outline" onClick={() => setDialog('invoice')}><FileText /> Enter invoice</Button>}
              {o.status === 'PartReceived' && has('procurement.po.create') && <Button variant="ghost" onClick={() => { const n = prompt('Close the order — why is the rest not coming?'); if (n?.trim()) act.mutate({ path: 'close', body: { reason: n.trim() } }) }}>Close short</Button>}
              {['Draft', 'PendingApproval', 'Approved', 'Rejected'].includes(o.status) && o.lines.every((l) => l.qtyReceived === 0) && has('procurement.po.create') &&
                <Button variant="ghost" onClick={() => { const n = prompt('Why cancel the order?'); if (n?.trim()) act.mutate({ path: 'cancel', body: { reason: n.trim() } }) }}>Cancel order</Button>}
            </DialogFooter>
          </div>
        )}
        {dialog === 'receive' && o && <ReceiveDialog order={o} onClose={() => setDialog(null)} onDone={() => { setDialog(null); refresh() }} />}
        {dialog === 'invoice' && o && <InvoiceDialog order={o} onClose={() => setDialog(null)} onDone={() => { setDialog(null); refresh() }} />}
        {dialog === 'return' && o && <ReturnDialog order={o} onClose={() => setDialog(null)} onDone={() => { setDialog(null); refresh() }} />}
      </DialogContent>
    </Dialog>
  )
}

export function ReceiveDialog({ order, onClose, onDone }: { order: Order; onClose: () => void; onDone: () => void }) {
  const [id] = useState(uuid)
  const open = order.lines.filter((l) => l.qtyOutstanding > 0)
  const [rows, setRows] = useState(() => Object.fromEntries(open.map((l) => [l.id, { accepted: String(l.qtyOutstanding), rejected: '', reason: '', lot: '', expiry: '' }])))
  const [loc, setLoc] = useState(order.deliverToLocationId ?? ''); const [dn, setDn] = useState(''); const [notes, setNotes] = useState('')
  const set = (lineId: string, patch: Partial<(typeof rows)[string]>) => setRows({ ...rows, [lineId]: { ...rows[lineId], ...patch } })
  const save = useMutation({
    mutationFn: () => post<Receipt>('/api/procurement/receipts', { id, orderId: order.id, locationId: loc || null, deliveryNote: dn || null, notes: notes || null,
      lines: open.map((l) => ({ orderLineId: l.id, qtyAccepted: Number(rows[l.id].accepted) || 0, qtyRejected: Number(rows[l.id].rejected) || 0, rejectReason: rows[l.id].reason || null,
        lot: rows[l.id].lot || null, expiry: rows[l.id].expiry || null })) }),
    onSuccess: (r) => { toast.success(`${r.number}: ${money(r.value)} received`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(x) => !x && onClose()}>
      <DialogContent title={`Receive against ${order.number}`} description="Count what arrived. Stock goes into the store at the order price; rejected items stay outstanding." className="max-w-3xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Into store"><LocationSelect value={loc} onChange={setLoc} /></Field>
            <Field label="Supplier's delivery note"><Input value={dn} onChange={(e) => setDn(e.target.value)} /></Field>
          </div>
          {open.map((l) => (
            <div key={l.id} className="grid grid-cols-2 gap-2 rounded-lg border p-2 sm:grid-cols-6">
              <div className="col-span-2 text-sm font-medium">{l.description}<div className="text-xs font-normal text-muted-foreground">{qty(l.qtyOutstanding)} {l.unit} outstanding</div></div>
              <Input type="number" step="0.001" min={0} placeholder="Accepted" value={rows[l.id].accepted} onChange={(e) => set(l.id, { accepted: e.target.value })} />
              <Input type="number" step="0.001" min={0} placeholder="Rejected" value={rows[l.id].rejected} onChange={(e) => set(l.id, { rejected: e.target.value })} />
              <Input className="col-span-2" placeholder="Why rejected" value={rows[l.id].reason} disabled={!Number(rows[l.id].rejected)} onChange={(e) => set(l.id, { reason: e.target.value })} />
              {l.itemId && <><Input className="col-span-1 sm:col-start-3" placeholder="Batch / lot" value={rows[l.id].lot} onChange={(e) => set(l.id, { lot: e.target.value })} />
                <Input type="date" title="Expiry" value={rows[l.id].expiry} onChange={(e) => set(l.id, { expiry: e.target.value })} /></>}
            </div>
          ))}
          <Field label="Notes"><Textarea rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending}>Post GRN</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function InvoiceDialog({ order, onClose, onDone }: { order: Order; onClose: () => void; onDone: () => void }) {
  const [id] = useState(uuid)
  const open = order.lines.filter((l) => l.qtyInvoiceable > 0)
  const [rows, setRows] = useState(() => Object.fromEntries(open.map((l) => [l.id, { qty: String(l.qtyInvoiceable), price: String(l.unitPrice), tax: (Math.round(l.qtyInvoiceable * l.unitPrice * l.taxRate) / 100).toFixed(2) }])))
  const [ref, setRef] = useState(''); const [date, setDate] = useState(todayIso()); const [due, setDue] = useState('')
  const set = (lineId: string, patch: Partial<(typeof rows)[string]>) => setRows({ ...rows, [lineId]: { ...rows[lineId], ...patch } })
  const total = open.reduce((s, l) => s + (Number(rows[l.id].qty) || 0) * (Number(rows[l.id].price) || 0) + (Number(rows[l.id].tax) || 0), 0)
  const save = useMutation({
    mutationFn: () => post<Invoice>('/api/procurement/invoices', { id, orderId: order.id, supplierRef: ref, invoiceDate: date, dueDate: due || null,
      lines: open.map((l) => ({ orderLineId: l.id, qty: Number(rows[l.id].qty) || 0, unitPrice: Number(rows[l.id].price) || 0, taxAmount: Number(rows[l.id].tax) || 0 })) }),
    onSuccess: (i) => { i.status === 'Posted' ? toast.success(`${i.number} matched — bill ${i.billNumber} raised`) : toast.warning(`${i.number} is on hold: ${i.holdReasons.join('; ')}`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(x) => !x && onClose()}>
      <DialogContent title={`Supplier invoice for ${order.number}`} description="Matched against the order and what was received. Prices or tax outside tolerance put the invoice on hold." className="max-w-3xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Supplier's invoice number"><Input value={ref} onChange={(e) => setRef(e.target.value)} required /></Field>
            <Field label="Invoice date"><Input type="date" value={date} onChange={(e) => setDate(e.target.value)} required /></Field>
            <Field label="Due date"><Input type="date" value={due} onChange={(e) => setDue(e.target.value)} placeholder={`${order.paymentTermsDays} days`} /></Field>
          </div>
          <Table>
            <THead><TR><TH>Item</TH><TH>Qty</TH><TH>Unit price</TH><TH>Tax amount</TH></TR></THead>
            <TBody>{open.map((l) => {
              const diff = l.unitPrice ? (Number(rows[l.id].price) - l.unitPrice) / l.unitPrice * 100 : 0
              return (
                <TR key={l.id}>
                  <TD className="text-sm">{l.description}<div className="text-xs text-muted-foreground">{qty(l.qtyInvoiceable)} {l.unit} to invoice at {money(l.unitPrice)}</div></TD>
                  <TD><Input className="w-24" type="number" step="0.001" min={0} max={l.qtyInvoiceable} value={rows[l.id].qty} onChange={(e) => set(l.id, { qty: e.target.value })} /></TD>
                  <TD><Input className="w-28" type="number" step="0.0001" min={0} value={rows[l.id].price} onChange={(e) => set(l.id, { price: e.target.value })} />
                    {Math.abs(diff) > 0.005 && <div className={cn('text-xs', Math.abs(diff) > 2 ? 'text-destructive' : 'text-muted-foreground')}>{diff > 0 ? '+' : ''}{diff.toFixed(1)}%</div>}</TD>
                  <TD><Input className="w-28" type="number" step="0.01" min={0} value={rows[l.id].tax} onChange={(e) => set(l.id, { tax: e.target.value })} /></TD>
                </TR>
              )
            })}</TBody>
          </Table>
          <div className="text-right text-sm">Invoice total <b className="tabular-nums">{money(total)}</b></div>
          <DialogFooter><Button type="submit" loading={save.isPending}>Match invoice</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function ReturnDialog({ order, onClose, onDone }: { order: Order; onClose: () => void; onDone: () => void }) {
  const receipts = useQuery({ queryKey: ['proc-receipts', order.id], queryFn: () => get<Receipt[]>('/api/procurement/receipts', { orderId: order.id }) })
  const [id] = useState(uuid)
  const [grn, setGrn] = useState(''); const [reason, setReason] = useState('')
  const [rows, setRows] = useState<Record<string, string>>({})
  const r = (receipts.data ?? []).find((x) => x.id === grn)
  const lines = (r?.lines ?? []).filter((l) => l.itemId && l.qtyAccepted - l.qtyReturned > 0)
  const save = useMutation({
    mutationFn: () => post<SupplierReturn>('/api/procurement/returns', { id, receiptId: grn, reason, lines: lines.map((l) => ({ orderLineId: l.orderLineId, qty: Number(rows[l.orderLineId]) || 0 })) }),
    onSuccess: (x) => { toast.success(`${x.number}: ${money(x.value)} back to the supplier${x.debitNoteAmount ? `; debit note ${money(x.debitNoteAmount)} raised` : ''}`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(x) => !x && onClose()}>
      <DialogContent title={`Return goods on ${order.number}`} description="Stock leaves the store. If it was already invoiced, a debit note is raised against the supplier.">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="From delivery"><Select value={grn} onChange={(e) => { setGrn(e.target.value); setRows({}) }} required>
            <option value="">Choose the GRN…</option>{(receipts.data ?? []).map((x) => <option key={x.id} value={x.id}>{x.number} · {new Date(x.receivedAt).toLocaleDateString('en-GB')}</option>)}</Select></Field>
          {r && lines.length === 0 && <p className="text-sm text-muted-foreground">Nothing from this delivery can go back.</p>}
          {lines.map((l) => (
            <div key={l.id} className="flex items-center gap-2"><div className="flex-1 text-sm">{l.description}<div className="text-xs text-muted-foreground">up to {qty(l.qtyAccepted - l.qtyReturned)} {l.unit}</div></div>
              <Input className="w-28" type="number" step="0.001" min={0} max={l.qtyAccepted - l.qtyReturned} value={rows[l.orderLineId] ?? ''} onChange={(e) => setRows({ ...rows, [l.orderLineId]: e.target.value })} /></div>
          ))}
          <Field label="Why"><Input value={reason} onChange={(e) => setReason(e.target.value)} required placeholder="Weevils in two bags" /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending} disabled={!grn || lines.length === 0}>Return</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
