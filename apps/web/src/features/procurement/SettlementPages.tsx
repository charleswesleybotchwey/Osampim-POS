import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { PackageCheck, Send, Scissors } from 'lucide-react'
import { get, post } from '@/lib/api'
import { cn, formatDateTime, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { PayFromSelect, StatusBadge, money, qty, useMe } from './shared'
import { ReceiveDialog } from './OrdersPage'
import type { Invoice, InvoiceStatus, Order, OrderSummary, Payable, PaymentRequest, PaymentStatus, Receipt, SupplierReturn } from './types'

// ================= receiving =================

export function ReceivingPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const approved = useQuery({ queryKey: ['proc-orders', 'Approved', ''], queryFn: () => get<OrderSummary[]>('/api/procurement/orders', { status: 'Approved' }) })
  const part = useQuery({ queryKey: ['proc-orders', 'PartReceived', ''], queryFn: () => get<OrderSummary[]>('/api/procurement/orders', { status: 'PartReceived' }) })
  const receipts = useQuery({ queryKey: ['proc-receipts'], queryFn: () => get<Receipt[]>('/api/procurement/receipts') })
  const returns = useQuery({ queryKey: ['proc-returns'], queryFn: () => get<SupplierReturn[]>('/api/procurement/returns') })
  const [receiving, setReceiving] = useState<Order | null>(null)
  const expected = [...(approved.data ?? []), ...(part.data ?? [])].sort((a, b) => (a.expectedDate ?? '9').localeCompare(b.expectedDate ?? '9'))
  const openOrder = async (id: string) => setReceiving(await get<Order>(`/api/procurement/orders/${id}`))
  return (
    <>
      <PageHeader title="Receiving" description="Deliveries against approved orders. Stock goes into the store at the order price; returns send it back and raise a debit note when already invoiced." />
      <h3 className="mb-2 text-sm font-semibold">Expected deliveries</h3>
      <Table>
        <THead><TR><TH>Order</TH><TH>Supplier</TH><TH>Expected</TH><TH>Status</TH><TH /></TR></THead>
        <TBody>
          {expected.length === 0 && <EmptyRow colSpan={5}>Nothing is expected.</EmptyRow>}
          {expected.map((o) => (
            <TR key={o.id}>
              <TD className="font-mono text-xs">{o.number}</TD><TD>{o.supplierName}<div className="text-xs text-muted-foreground">{o.department}</div></TD>
              <TD className={cn(o.late && 'font-medium text-destructive')}>{o.expectedDate ?? '—'}{o.late && ' · late'}</TD><TD><StatusBadge status={o.status} /></TD>
              <TD className="text-right">{has('procurement.grn') && <Button size="sm" onClick={() => openOrder(o.id)}><PackageCheck /> Receive</Button>}</TD>
            </TR>
          ))}
        </TBody>
      </Table>
      <h3 className="mb-2 mt-6 text-sm font-semibold">Goods received notes</h3>
      {receipts.isLoading ? <Loading /> : receipts.error ? <ErrorBox error={receipts.error} /> : (
        <Table>
          <THead><TR><TH>GRN</TH><TH>Order</TH><TH>Items</TH><TH className="text-right">Value</TH></TR></THead>
          <TBody>
            {receipts.data!.length === 0 && <EmptyRow colSpan={4}>No deliveries yet.</EmptyRow>}
            {receipts.data!.map((r) => (
              <TR key={r.id}>
                <TD className="whitespace-nowrap font-mono text-xs">{r.number}<div className="font-sans text-muted-foreground">{formatDateTime(r.receivedAt)} · {r.receivedByName}</div></TD>
                <TD>{r.orderNumber}<div className="text-xs text-muted-foreground">{r.supplierName}{r.deliveryNote && ` · DN ${r.deliveryNote}`}</div></TD>
                <TD className="text-sm">{r.lines.map((l) => <div key={l.id}>{qty(l.qtyAccepted)} {l.unit} {l.description}{l.qtyRejected > 0 && <span className="text-destructive"> · {qty(l.qtyRejected)} rejected ({l.rejectReason})</span>}{l.qtyReturned > 0 && <span className="text-muted-foreground"> · {qty(l.qtyReturned)} returned</span>}</div>)}</TD>
                <TD className="text-right tabular-nums">{money(r.value)}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      <h3 className="mb-2 mt-6 text-sm font-semibold">Returns to suppliers</h3>
      <Table>
        <THead><TR><TH>Return</TH><TH>From</TH><TH>Why</TH><TH className="text-right">Value</TH><TH className="text-right">Debit note</TH></TR></THead>
        <TBody>
          {(returns.data ?? []).length === 0 && <EmptyRow colSpan={5}>No returns.</EmptyRow>}
          {(returns.data ?? []).map((r) => (
            <TR key={r.id}>
              <TD className="whitespace-nowrap font-mono text-xs">{r.number}<div className="font-sans text-muted-foreground">{formatDateTime(r.returnedAt)} · {r.returnedByName}</div></TD>
              <TD>{r.supplierName}<div className="text-xs text-muted-foreground">{r.receiptNumber} · {r.orderNumber}</div></TD>
              <TD className="text-sm">{r.reason}<div className="text-xs text-muted-foreground">{r.lines.map((l) => `${qty(l.qty)} ${l.unit} ${l.description}`).join(', ')}</div></TD>
              <TD className="text-right tabular-nums">{money(r.value)}</TD><TD className="text-right tabular-nums">{r.debitNoteAmount ? money(r.debitNoteAmount) : '—'}</TD>
            </TR>
          ))}
        </TBody>
      </Table>
      {receiving && <ReceiveDialog order={receiving} onClose={() => setReceiving(null)} onDone={() => {
        setReceiving(null); for (const k of ['proc-orders', 'proc-receipts', 'proc-dash', 'proc-order']) qc.invalidateQueries({ queryKey: [k] })
      }} />}
    </>
  )
}

// ================= invoices =================

export function InvoicesPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has); const me = useMe()
  const [status, setStatus] = useState<InvoiceStatus | ''>('')
  const list = useQuery({ queryKey: ['proc-invoices', status], queryFn: () => get<Invoice[]>('/api/procurement/invoices', { status: status || undefined }) })
  const act = useMutation({
    mutationFn: ({ i, path, body }: { i: Invoice; path: string; body: unknown }) => post<Invoice>(`/api/procurement/invoices/${i.id}/${path}`, body),
    onSuccess: (i) => { toast.success(i.status === 'Posted' ? `${i.number} released — bill ${i.billNumber}` : `${i.number} rejected`); for (const k of ['proc-invoices', 'proc-dash', 'proc-payables', 'proc-orders']) qc.invalidateQueries({ queryKey: [k] }) },
    onError: (e) => toast.error(e.message),
  })
  return (
    <>
      <PageHeader title="Supplier invoices" description="Enter invoices from a purchase order (Enter invoice). Matched ones become bills in payables; held ones wait for someone else to accept or reject the difference." />
      <Select className="mb-3 h-9 w-40" value={status} onChange={(e) => setStatus(e.target.value as InvoiceStatus | '')}>
        <option value="">All</option><option value="OnHold">On hold</option><option value="Posted">Posted</option><option value="Rejected">Rejected</option>
      </Select>
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Invoice</TH><TH>Supplier</TH><TH className="text-right">Total</TH><TH className="text-right">Price difference</TH><TH>Status</TH><TH /></TR></THead>
            <TBody>
              {list.data!.length === 0 && <EmptyRow colSpan={6}>No invoices.</EmptyRow>}
              {list.data!.map((i) => (
                <TR key={i.id}>
                  <TD className="whitespace-nowrap font-mono text-xs">{i.number}<div className="font-sans text-muted-foreground">{i.invoiceDate} · {i.orderNumber}</div></TD>
                  <TD>{i.supplierName}<div className="text-xs text-muted-foreground">Their no. {i.supplierRef} · entered by {i.verifiedByName}</div>
                    {i.holdReasons.length > 0 && <ul className="mt-1 list-disc pl-4 text-xs text-muted-foreground">{i.holdReasons.map((r) => <li key={r}>{r}</li>)}</ul>}</TD>
                  <TD className="text-right tabular-nums">{money(i.total)}<div className="text-xs text-muted-foreground">tax {money(i.taxTotal)}</div></TD>
                  <TD className={cn('text-right tabular-nums', i.variance > 0 && 'text-destructive')}>{i.variance === 0 ? '—' : money(i.variance)}</TD>
                  <TD><StatusBadge status={i.status} />{i.billNumber && <div className="text-xs text-muted-foreground">{i.billNumber}</div>}{i.releaseNote && <div className="text-xs text-muted-foreground">{i.releasedByName}: {i.releaseNote}</div>}</TD>
                  <TD className="whitespace-nowrap text-right">{i.status === 'OnHold' && has('procurement.payment.approve') && i.verifiedBy !== me && <>
                    <Button size="sm" onClick={() => { const n = prompt('Why is the difference accepted?'); if (n?.trim()) act.mutate({ i, path: 'release', body: { note: n.trim() } }) }}>Release</Button>
                    <Button size="sm" variant="ghost" onClick={() => { const n = prompt('Why is the invoice rejected?'); if (n?.trim()) act.mutate({ i, path: 'reject', body: { reason: n.trim() } }) }}>Reject</Button>
                  </>}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
    </>
  )
}

// ================= payments =================

const PAY_STATUSES: PaymentStatus[] = ['Pending', 'Paid', 'Rejected']

export function PaymentsPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has); const me = useMe()
  const payables = useQuery({ queryKey: ['proc-payables'], queryFn: () => get<Payable[]>('/api/procurement/payables') })
  const [status, setStatus] = useState<PaymentStatus | ''>('Pending')
  const requests = useQuery({ queryKey: ['proc-payments', status], queryFn: () => get<PaymentRequest[]>('/api/procurement/payments', { status: status || undefined }) })
  const [paying, setPaying] = useState<Payable | null>(null)
  const [setOff, setSetOff] = useState<Payable | null>(null)
  const refresh = () => { for (const k of ['proc-payables', 'proc-payments', 'proc-dash', 'proc-suppliers']) qc.invalidateQueries({ queryKey: [k] }) }
  const decide = useMutation({
    mutationFn: ({ p, approve, note }: { p: PaymentRequest; approve: boolean; note: string | null }) => post<PaymentRequest>(`/api/procurement/payments/${p.id}/decide`, { approve, note }),
    onSuccess: (p) => { toast.success(`${p.number} ${p.status.toLowerCase()}`); refresh() },
    onError: (e) => toast.error(e.message),
  })
  const pending = (billId: string) => (requests.data ?? []).filter((r) => r.billId === billId && r.status === 'Pending').reduce((s, r) => s + r.amount, 0)
  return (
    <>
      <PageHeader title="Payments" description="Request payment of a supplier bill; someone other than the requester approves it, which pays it from the chosen account. Debit notes are set off against bills." />
      <h3 className="mb-2 text-sm font-semibold">Open supplier bills</h3>
      {payables.isLoading ? <Loading /> : payables.error ? <ErrorBox error={payables.error} /> : (
        <div className="mb-6 overflow-x-auto">
          <Table>
            <THead><TR><TH>Bill</TH><TH>Supplier</TH><TH>Due</TH><TH className="text-right">Total</TH><TH className="text-right">Balance</TH><TH /></TR></THead>
            <TBody>
              {payables.data!.length === 0 && <EmptyRow colSpan={6}>Nothing is owed.</EmptyRow>}
              {payables.data!.map((b) => (
                <TR key={b.id}>
                  <TD className="font-mono text-xs">{b.number}<div className="font-sans text-muted-foreground">{b.isDebitNote ? 'Debit note' : b.supplierRef ?? ''}</div></TD>
                  <TD>{b.supplierName}</TD>
                  <TD className={cn(!b.isDebitNote && b.dueDate < new Date().toLocaleDateString('en-CA') && 'font-medium text-destructive')}>{b.isDebitNote ? '—' : b.dueDate}</TD>
                  <TD className="text-right tabular-nums">{b.isDebitNote ? `${money(-b.total)} credit` : money(b.total)}</TD><TD className="text-right tabular-nums">{b.isDebitNote ? `${money(-b.balance)} credit` : money(b.balance)}{pending(b.id) > 0 && <div className="text-xs text-muted-foreground">{money(pending(b.id))} requested</div>}</TD>
                  <TD className="whitespace-nowrap text-right">
                    {!b.isDebitNote && has('procurement.invoice.verify') && b.balance - pending(b.id) > 0.004 && <Button size="sm" onClick={() => setPaying(b)}><Send /> Request payment</Button>}
                    {b.isDebitNote && has('procurement.payment.approve') && <Button size="sm" variant="outline" onClick={() => setSetOff(b)}><Scissors /> Set off</Button>}
                  </TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      <div className="mb-2 flex items-center gap-2"><h3 className="text-sm font-semibold">Payment requests</h3>
        <Select className="h-9 w-36" value={status} onChange={(e) => setStatus(e.target.value as PaymentStatus | '')}>{PAY_STATUSES.map((s) => <option key={s} value={s}>{s}</option>)}<option value="">All</option></Select></div>
      {requests.isLoading ? <Loading /> : requests.error ? <ErrorBox error={requests.error} /> : (
        <Table>
          <THead><TR><TH>Request</TH><TH>Bill</TH><TH className="text-right">Amount</TH><TH>Status</TH><TH /></TR></THead>
          <TBody>
            {requests.data!.length === 0 && <EmptyRow colSpan={5}>No requests.</EmptyRow>}
            {requests.data!.map((p) => (
              <TR key={p.id}>
                <TD className="whitespace-nowrap font-mono text-xs">{p.number}<div className="font-sans text-muted-foreground">{formatDateTime(p.requestedAt)} · {p.requestedByName}</div></TD>
                <TD>{p.supplierName}<div className="text-xs text-muted-foreground">{p.billNumber}{p.reference && ` · ${p.reference}`}{p.note && ` · ${p.note}`}</div></TD>
                <TD className="text-right tabular-nums">{money(p.amount)}</TD>
                <TD><StatusBadge status={p.status} />{p.decidedByName && <div className="text-xs text-muted-foreground">{p.decidedByName}{p.rejectReason && `: ${p.rejectReason}`}</div>}</TD>
                <TD className="whitespace-nowrap text-right">{p.status === 'Pending' && has('procurement.payment.approve') && p.requestedBy !== me && <>
                  <Button size="sm" onClick={() => decide.mutate({ p, approve: true, note: null })} loading={decide.isPending}>Approve &amp; pay</Button>
                  <Button size="sm" variant="ghost" onClick={() => { const n = prompt('Why reject the payment?'); if (n?.trim()) decide.mutate({ p, approve: false, note: n.trim() }) }}>Reject</Button>
                </>}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {paying && <PaymentDialog bill={paying} max={paying.balance - pending(paying.id)} onClose={() => setPaying(null)} onDone={() => { setPaying(null); refresh() }} />}
      {setOff && <SetOffDialog note={setOff} bills={(payables.data ?? []).filter((b) => !b.isDebitNote && b.supplierId === setOff.supplierId)} onClose={() => setSetOff(null)} onDone={() => { setSetOff(null); refresh() }} />}
    </>
  )
}

function PaymentDialog({ bill, max, onClose, onDone }: { bill: Payable; max: number; onClose: () => void; onDone: () => void }) {
  const [id] = useState(uuid)
  const [amount, setAmount] = useState(max.toFixed(2)); const [from, setFrom] = useState(''); const [ref, setRef] = useState(''); const [note, setNote] = useState('')
  const save = useMutation({
    mutationFn: () => post<PaymentRequest>('/api/procurement/payments', { id, billId: bill.id, amount: Number(amount), paidFromAccountId: from, reference: ref || null, note: note || null }),
    onSuccess: (p) => { toast.success(`${p.number} waiting for approval`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Pay ${bill.supplierName}`} description={`${bill.number} · ${money(max)} can be requested`}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid grid-cols-2 gap-3">
            <Field label="Amount"><Input type="number" step="0.01" min={0.01} max={max} value={amount} onChange={(e) => setAmount(e.target.value)} required /></Field>
            <Field label="Pay from"><PayFromSelect value={from} onChange={setFrom} /></Field>
          </div>
          <Field label="Reference (cheque, transfer, MoMo ID)"><Input value={ref} onChange={(e) => setRef(e.target.value)} /></Field>
          <Field label="Note"><Input value={note} onChange={(e) => setNote(e.target.value)} /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending} disabled={!from}>Request approval</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function SetOffDialog({ note, bills, onClose, onDone }: { note: Payable; bills: Payable[]; onClose: () => void; onDone: () => void }) {
  const [bill, setBill] = useState(bills[0]?.id ?? '')
  const target = bills.find((b) => b.id === bill)
  const credit = -note.balance
  const [amount, setAmount] = useState('')
  const save = useMutation({
    mutationFn: () => post('/api/procurement/debit-notes/apply', { debitNoteId: note.id, billId: bill, amount: Number(amount || Math.min(credit, target?.balance ?? 0)) }),
    onSuccess: () => { toast.success(`${note.number} set off`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Set off ${note.number}`} description={`${money(credit)} credit from ${note.supplierName}`}>
        {bills.length === 0 ? <p className="text-sm text-muted-foreground">No open bill from this supplier to set it against yet.</p> : (
          <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
            <Field label="Against bill"><Select value={bill} onChange={(e) => setBill(e.target.value)}>{bills.map((b) => <option key={b.id} value={b.id}>{b.number} · {money(b.balance)} due</option>)}</Select></Field>
            <Field label="Amount"><Input type="number" step="0.01" min={0.01} placeholder={Math.min(credit, target?.balance ?? 0).toFixed(2)} value={amount} onChange={(e) => setAmount(e.target.value)} /></Field>
            <DialogFooter><Button type="submit" loading={save.isPending}>Set off</Button></DialogFooter>
          </form>
        )}
      </DialogContent>
    </Dialog>
  )
}
