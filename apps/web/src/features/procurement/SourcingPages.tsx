import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Trophy, Trash2 } from 'lucide-react'
import { get, post, put, del } from '@/lib/api'
import { cn, formatDateTime, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { DepartmentSelect, LineEditor, LocationSelect, StatusBadge, SupplierSelect, blankLine, money, qty, useProcSettings, type EditLine } from './shared'
import type { Dashboard, Rfq, RfqStatus } from './types'

// ================= overview =================

export function OverviewPage() {
  const nav = useNavigate()
  const d = useQuery({ queryKey: ['proc-dash'], queryFn: () => get<Dashboard>('/api/procurement/dashboard') })
  const s = useProcSettings()
  if (d.isLoading) return <Loading />
  if (d.error) return <ErrorBox error={d.error} />
  const x = d.data!
  const tiles: { label: string; value: string | number; to: string; hot?: boolean }[] = [
    { label: 'Requisitions to approve', value: x.requisitionsToApprove, to: 'requisitions', hot: x.requisitionsToApprove > 0 },
    { label: 'Approved, not yet ordered', value: x.requisitionsToOrder, to: 'requisitions' },
    { label: 'Open requests for quotation', value: x.openRfqs, to: 'quotations' },
    { label: 'Orders to approve', value: x.ordersToApprove, to: 'orders', hot: x.ordersToApprove > 0 },
    { label: 'Orders to receive', value: x.ordersToReceive, to: 'receiving' },
    { label: 'Invoices on hold', value: x.invoicesOnHold, to: 'invoices', hot: x.invoicesOnHold > 0 },
    { label: 'Payments to approve', value: x.paymentsToApprove, to: 'payments', hot: x.paymentsToApprove > 0 },
    { label: 'Received, not invoiced', value: money(x.awaitingInvoiceValue), to: 'invoices' },
    { label: 'Open orders', value: money(x.openOrdersValue), to: 'orders' },
  ]
  return (
    <>
      <PageHeader title="Procurement" description="Requisition → approval → quotations → purchase order → goods received → invoice matched → payment approved." />
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
        {tiles.map((t) => (
          <button key={t.label} onClick={() => nav(`/procurement/${t.to}`)} className={cn('rounded-xl border bg-card p-4 text-left transition-colors hover:bg-muted/50', t.hot && 'border-warning')}>
            <div className="text-xs text-muted-foreground">{t.label}</div>
            <div className="mt-1 text-2xl font-semibold tabular-nums">{t.value}</div>
          </button>
        ))}
      </div>
      {s.data && <p className="mt-4 text-xs text-muted-foreground">
        Orders up to {money(s.data.approvalLimit)} are approved on submission. Above {money(s.data.quotesRequiredAbove)} an order needs {s.data.minQuotes} quotations or a reason.
        Invoice prices may differ by {s.data.tolerancePercent}% before an invoice is held. Budgets: {s.data.budgetControl === 'block' ? 'going over is refused' : s.data.budgetControl === 'off' ? 'not checked' : 'going over is flagged'}.
        Change these in Settings → System.</p>}
    </>
  )
}

// ================= quotations =================

export function QuotationsPage() {
  const has = useSession((s) => s.has)
  const [status, setStatus] = useState<RfqStatus | ''>('Open')
  const list = useQuery({ queryKey: ['proc-rfqs', status], queryFn: () => get<Rfq[]>('/api/procurement/rfqs', { status: status || undefined }) })
  const [open, setOpen] = useState<string | null>(null)
  const [create, setCreate] = useState(false)
  return (
    <>
      <PageHeader title="Quotations" description="Ask several suppliers to price the same lines, compare side by side, and award the best one as a draft order."
        actions={has('procurement.po.create') && <Button onClick={() => setCreate(true)}><Plus /> Request for quotation</Button>} />
      <Select className="mb-3 h-9 w-40" value={status} onChange={(e) => setStatus(e.target.value as RfqStatus | '')}>
        <option value="Open">Open</option><option value="Awarded">Awarded</option><option value="Cancelled">Cancelled</option><option value="">All</option>
      </Select>
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <Table>
          <THead><TR><TH>Request</TH><TH>For</TH><TH>Quotes</TH><TH>Lowest complete</TH><TH>Status</TH></TR></THead>
          <TBody>
            {list.data!.length === 0 && <EmptyRow colSpan={5}>Nothing here.</EmptyRow>}
            {list.data!.map((r) => {
              const best = r.quotes.find((q) => q.id === r.cheapestQuoteId)
              return (
                <TR key={r.id} className="cursor-pointer" onClick={() => setOpen(r.id)}>
                  <TD className="whitespace-nowrap font-mono text-xs">{r.number}<div className="font-sans text-muted-foreground">{formatDateTime(r.createdAt)}</div></TD>
                  <TD>{r.title}<div className="text-xs text-muted-foreground">{r.department}{r.requisitionNumber && ` · ${r.requisitionNumber}`}{r.closesOn && ` · closes ${r.closesOn}`}</div></TD>
                  <TD>{r.quotes.length}</TD>
                  <TD className="text-sm">{best ? `${best.supplierName} · ${money(best.subtotal)}` : '—'}</TD>
                  <TD><StatusBadge status={r.status} />{r.orderNumber && <div className="text-xs text-muted-foreground">{r.orderNumber}</div>}</TD>
                </TR>
              )
            })}
          </TBody>
        </Table>
      )}
      {create && <RfqCreator onClose={() => setCreate(false)} onDone={(r) => { setCreate(false); setOpen(r.id) }} />}
      {open && <RfqDetail id={open} onClose={() => setOpen(null)} />}
    </>
  )
}

function RfqCreator({ onClose, onDone }: { onClose: () => void; onDone: (r: Rfq) => void }) {
  const qc = useQueryClient()
  const [id] = useState(uuid)
  const [title, setTitle] = useState(''); const [dept, setDept] = useState(''); const [closes, setCloses] = useState(''); const [loc, setLoc] = useState('')
  const [lines, setLines] = useState<EditLine[]>([blankLine()])
  const save = useMutation({
    mutationFn: () => post<Rfq>('/api/procurement/rfqs', { id, requisitionId: null, title, department: dept, closesOn: closes || null, deliverToLocationId: loc || null,
      lines: lines.map((l) => ({ itemId: l.itemId || null, description: l.description, unit: l.unit || null, qty: Number(l.qty), accountId: l.itemId ? null : l.accountId || null })) }),
    onSuccess: (r) => { toast.success(`${r.number} opened`); qc.invalidateQueries({ queryKey: ['proc-rfqs'] }); onDone(r) },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Request for quotation" description="Usually started from an approved requisition; here you list the lines yourself." className="max-w-3xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-4">
            <Field label="Title" className="sm:col-span-2"><Input value={title} onChange={(e) => setTitle(e.target.value)} required placeholder="Linen replacement 2027" /></Field>
            <Field label="Department"><DepartmentSelect value={dept} onChange={setDept} /></Field>
            <Field label="Quotes due"><Input type="date" value={closes} onChange={(e) => setCloses(e.target.value)} /></Field>
          </div>
          <Field label="Deliver to"><LocationSelect value={loc} onChange={setLoc} /></Field>
          <LineEditor lines={lines} setLines={setLines} priceLabel="(not priced)" />
          <DialogFooter><Button type="submit" loading={save.isPending} disabled={!dept}>Open request</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function RfqDetail({ id, onClose }: { id: string; onClose: () => void }) {
  const qc = useQueryClient(); const nav = useNavigate()
  const has = useSession((s) => s.has)
  const q = useQuery({ queryKey: ['proc-rfq', id], queryFn: () => get<Rfq>(`/api/procurement/rfqs/${id}`) })
  const [quoteFor, setQuoteFor] = useState<string | 'new' | null>(null)
  const refresh = () => { qc.invalidateQueries({ queryKey: ['proc-rfqs'] }); qc.invalidateQueries({ queryKey: ['proc-rfq', id] }); qc.invalidateQueries({ queryKey: ['proc-dash'] }) }
  const award = useMutation({
    mutationFn: ({ quoteId, note }: { quoteId: string; note: string | null }) => post<Rfq>(`/api/procurement/rfqs/${id}/award`, { quoteId, orderId: uuid(), note }),
    onSuccess: (r) => { toast.success(`Awarded — ${r.orderNumber} drafted; submit it from Purchase orders`); refresh(); qc.invalidateQueries({ queryKey: ['proc-orders'] }); nav('/procurement/orders') },
    onError: (e) => toast.error(e.message),
  })
  const remove = useMutation({ mutationFn: (quoteId: string) => del<Rfq>(`/api/procurement/rfqs/${id}/quotes/${quoteId}`), onSuccess: refresh, onError: (e) => toast.error(e.message) })
  const cancel = useMutation({ mutationFn: (reason: string) => post<Rfq>(`/api/procurement/rfqs/${id}/cancel`, { reason }), onSuccess: () => { refresh(); onClose() }, onError: (e) => toast.error(e.message) })
  const r = q.data
  const doAward = (quoteId: string) => {
    if (!r) return
    const note = quoteId !== r.cheapestQuoteId && r.cheapestQuoteId ? prompt('This is not the lowest complete quote. Why choose it?') : null
    if (quoteId !== r.cheapestQuoteId && r.cheapestQuoteId && !note?.trim()) return
    award.mutate({ quoteId, note: note?.trim() || null })
  }
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={r ? `${r.number} · ${r.title}` : 'Request for quotation'} className="max-w-5xl">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : r && (
          <div className="space-y-3">
            <div className="flex flex-wrap items-center gap-2 text-sm"><StatusBadge status={r.status} /><span>{r.department}</span>{r.requisitionNumber && <span className="text-muted-foreground">from {r.requisitionNumber}</span>}
              {r.awardNote && <span className="text-muted-foreground">— {r.awardNote}</span>}</div>
            <div className="overflow-x-auto">
              <Table>
                <THead><TR><TH>Line</TH>{r.quotes.map((x) => (
                  <TH key={x.id} className={cn('text-right', x.id === r.cheapestQuoteId && 'bg-success/10')}>
                    <button className="font-medium underline-offset-2 hover:underline" disabled={r.status !== 'Open'} onClick={() => setQuoteFor(x.supplierId)}>{x.supplierName}</button>
                    <div className="text-xs font-normal text-muted-foreground">{x.deliveryDays ? `${x.deliveryDays} days` : ''}{x.validUntil ? ` · until ${x.validUntil}` : ''}</div></TH>))}</TR></THead>
                <TBody>
                  {r.lines.map((l) => {
                    const prices = r.quotes.map((x) => x.lines.find((y) => y.rfqLineId === l.id)?.unitPrice ?? null)
                    const low = Math.min(...prices.filter((p): p is number => p !== null))
                    return (
                      <TR key={l.id}>
                        <TD>{l.description}<div className="text-xs text-muted-foreground">{qty(l.qty)} {l.unit}</div></TD>
                        {prices.map((p, i) => <TD key={r.quotes[i].id} className={cn('text-right tabular-nums', p === low && 'font-semibold text-success')}>{p === null ? <span className="text-muted-foreground">—</span> : money(p)}</TD>)}
                      </TR>
                    )
                  })}
                  <TR><TD className="font-medium">Before tax</TD>{r.quotes.map((x) => <TD key={x.id} className="text-right tabular-nums font-medium">{money(x.subtotal)}{!x.complete && <div className="text-xs font-normal text-warning">incomplete</div>}</TD>)}</TR>
                  <TR><TD className="text-muted-foreground">With tax</TD>{r.quotes.map((x) => <TD key={x.id} className="text-right tabular-nums text-muted-foreground">{money(x.total)}</TD>)}</TR>
                  {r.status === 'Open' && has('procurement.po.create') && <TR><TD />{r.quotes.map((x) => <TD key={x.id} className="text-right">
                    <Button size="sm" variant={x.id === r.cheapestQuoteId ? 'default' : 'outline'} onClick={() => doAward(x.id)} loading={award.isPending}><Trophy /> Award</Button>
                    <Button size="icon" variant="ghost" onClick={() => remove.mutate(x.id)} aria-label="Remove quote"><Trash2 /></Button></TD>)}</TR>}
                  {r.quotes.length === 0 && <EmptyRow colSpan={2}>No quotes entered yet.</EmptyRow>}
                </TBody>
              </Table>
            </div>
            {r.status === 'Open' && has('procurement.po.create') && <DialogFooter>
              <Button variant="ghost" onClick={() => { const n = prompt('Why cancel the request?'); if (n?.trim()) cancel.mutate(n.trim()) }}>Cancel request</Button>
              <Button onClick={() => setQuoteFor('new')}><Plus /> Enter a quote</Button>
            </DialogFooter>}
          </div>
        )}
        {quoteFor && r && <QuoteDialog rfq={r} supplierId={quoteFor === 'new' ? '' : quoteFor} onClose={() => setQuoteFor(null)} onDone={() => { setQuoteFor(null); refresh() }} />}
      </DialogContent>
    </Dialog>
  )
}

function QuoteDialog({ rfq, supplierId, onClose, onDone }: { rfq: Rfq; supplierId: string; onClose: () => void; onDone: () => void }) {
  const existing = rfq.quotes.find((q) => q.supplierId === supplierId)
  const settings = useProcSettings()
  const [supplier, setSupplier] = useState(supplierId)
  const [ref, setRef] = useState(existing?.reference ?? ''); const [valid, setValid] = useState(existing?.validUntil ?? ''); const [days, setDays] = useState(String(existing?.deliveryDays ?? ''))
  const [tax, setTax] = useState(String(existing?.taxRate ?? settings.data?.defaultTaxRate ?? 20)); const [notes, setNotes] = useState(existing?.notes ?? '')
  const [prices, setPrices] = useState<Record<string, string>>(() => Object.fromEntries(rfq.lines.map((l) => [l.id, String(existing?.lines.find((x) => x.rfqLineId === l.id)?.unitPrice ?? '')])))
  const save = useMutation({
    mutationFn: () => put<Rfq>(`/api/procurement/rfqs/${rfq.id}/quotes`, { supplierId: supplier, reference: ref || null, validUntil: valid || null, deliveryDays: Number(days) || 0, taxRate: Number(tax) || 0,
      notes: notes || null, lines: rfq.lines.map((l) => ({ rfqLineId: l.id, unitPrice: prices[l.id] === '' ? null : Number(prices[l.id]) })) }),
    onSuccess: () => { toast.success('Quote saved'); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={existing ? `${existing.supplierName}'s quote` : 'Enter a quote'} description="Leave a price blank if the supplier cannot supply that line.">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="Supplier"><SupplierSelect value={supplier} onChange={setSupplier} required /></Field>
          <div className="grid grid-cols-2 gap-3">
            <Field label="Their reference"><Input value={ref} onChange={(e) => setRef(e.target.value)} /></Field>
            <Field label="Valid until"><Input type="date" value={valid} onChange={(e) => setValid(e.target.value)} /></Field>
            <Field label="Delivery (days)"><Input type="number" min={0} value={days} onChange={(e) => setDays(e.target.value)} /></Field>
            <Field label="Tax %"><Input type="number" min={0} max={100} step="0.01" value={tax} onChange={(e) => setTax(e.target.value)} /></Field>
          </div>
          {rfq.lines.map((l) => (
            <div key={l.id} className="flex items-center gap-2"><div className="flex-1 text-sm">{l.description}<div className="text-xs text-muted-foreground">{qty(l.qty)} {l.unit}</div></div>
              <Input className="w-32" type="number" step="0.0001" min={0} placeholder="Unit price" value={prices[l.id]} onChange={(e) => setPrices({ ...prices, [l.id]: e.target.value })} /></div>
          ))}
          <Field label="Notes"><Textarea rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending} disabled={!supplier}>Save quote</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
