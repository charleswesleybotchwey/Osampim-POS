import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Printer, Wallet, XCircle } from 'lucide-react'
import { get, post } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { formatDateTime, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { DEPOSIT_LABEL, fmtDay, type DepositMethod } from './types'
import { INVOICE_LABEL, INVOICE_VARIANT, printInvoice, type CorporateBalance, type Invoice } from './office'
import { GatewayPrompt, MoMoModeSwitch, useGateway } from '@/features/payments/gateway'
import type { Charge } from '@/features/payments/types'

/** City ledger: invoices raised to companies at check-out, payments against them, and what each company owes. */
export function InvoicesPage() {
  const [corp, setCorp] = useState('')
  const [openOnly, setOpenOnly] = useState(true)
  const [sel, setSel] = useState<string | null>(null)
  const balances = useQuery({ queryKey: ['fd-corp-balances'], queryFn: () => get<CorporateBalance[]>('/api/frontdesk/corporate-balances') })
  const q = useQuery({ queryKey: ['fd-invoices', corp, openOnly], queryFn: () => get<Invoice[]>('/api/frontdesk/invoices', { corporateAccountId: corp || undefined, open: openOnly }) })
  return (
    <>
      <PageHeader title="Company accounts" description="Invoices for stays billed to companies, and each company's balance against its credit limit." />
      <div className="mb-4 overflow-x-auto">
        <Table>
          <THead><TR><TH>Company</TH><TH className="text-right">Credit limit</TH><TH className="text-right">Outstanding</TH><TH className="text-right">Overdue</TH><TH className="text-right">Open invoices</TH></TR></THead>
          <TBody>
            {(balances.data ?? []).length === 0 && <EmptyRow colSpan={5}>No company balances.</EmptyRow>}
            {balances.data?.map((b) => (
              <TR key={b.corporateAccountId} className="cursor-pointer" onClick={() => setCorp(b.corporateAccountId)}>
                <TD className="font-medium">{b.name}</TD><TD className="text-right tabular-nums">{formatMoney(b.creditLimit)}</TD>
                <TD className={`text-right tabular-nums ${b.outstanding > b.creditLimit ? 'text-destructive' : ''}`}>{formatMoney(b.outstanding)}</TD>
                <TD className={`text-right tabular-nums ${b.overdue > 0 ? 'text-destructive' : ''}`}>{formatMoney(b.overdue)}</TD><TD className="text-right">{b.openInvoices}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      </div>
      <div className="mb-3 flex flex-wrap gap-2">
        <Select className="h-9 w-56" value={corp} onChange={(e) => setCorp(e.target.value)}><option value="">All companies</option>{balances.data?.map((b) => <option key={b.corporateAccountId} value={b.corporateAccountId}>{b.name}</option>)}</Select>
        <Button size="sm" variant={openOnly ? 'default' : 'secondary'} onClick={() => setOpenOnly(true)}>Unpaid</Button>
        <Button size="sm" variant={!openOnly ? 'default' : 'secondary'} onClick={() => setOpenOnly(false)}>All</Button>
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Invoice</TH><TH>Company</TH><TH>Issued</TH><TH>Due</TH><TH>Status</TH><TH className="text-right">Total</TH><TH className="text-right">Balance</TH></TR></THead>
            <TBody>
              {(q.data ?? []).length === 0 && <EmptyRow colSpan={7}>No invoices.</EmptyRow>}
              {q.data?.map((i) => (
                <TR key={i.id} className="cursor-pointer" onClick={() => setSel(i.id)}>
                  <TD className="font-medium">{i.number}</TD><TD>{i.corporateName}</TD><TD>{fmtDay(i.issueDate)}</TD>
                  <TD className={i.isOverdue ? 'text-destructive' : ''}>{fmtDay(i.dueDate)}{i.isOverdue && ' · overdue'}</TD>
                  <TD><Badge variant={INVOICE_VARIANT[i.status]}>{INVOICE_LABEL[i.status]}</Badge></TD>
                  <TD className="text-right tabular-nums">{formatMoney(i.total)}</TD><TD className="text-right tabular-nums">{formatMoney(i.balance)}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      <InvoiceDialog id={sel} onClose={() => setSel(null)} />
    </>
  )
}

function InvoiceDialog({ id, onClose }: { id: string | null; onClose: () => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const q = useQuery({ queryKey: ['fd-invoice', id], enabled: !!id, queryFn: () => get<Invoice>(`/api/frontdesk/invoices/${id}`) })
  const [action, setAction] = useState<'pay' | 'void' | null>(null)
  const [f, setF] = useState({ amount: '', method: 'BankTransfer' as DepositMethod, reference: '', reason: '' })
  const gw = useGateway()
  const [manual, setManual] = useState(false)
  const act = useMutation({
    mutationFn: (charge?: Charge) => action === 'pay' && charge
      ? post<Invoice>(`/api/frontdesk/invoices/${id}/payments`, { id: uuid(), amount: charge.amount, method: charge.channel === 'MobileMoney' ? 'MobileMoney' : 'Card', reference: null, gatewayChargeId: charge.id })
      : action === 'pay'
      ? post<Invoice>(`/api/frontdesk/invoices/${id}/payments`, { id: uuid(), amount: Number(f.amount), method: f.method, reference: f.reference || null })
      : post<Invoice>(`/api/frontdesk/invoices/${id}/void`, { reason: f.reason }),
    onSuccess: (i) => {
      qc.setQueryData(['fd-invoice', id], i); ['fd-invoices', 'fd-corp-balances', 'fd-open-folios'].forEach((k) => qc.invalidateQueries({ queryKey: [k] }))
      toast.success(action === 'pay' ? 'Payment recorded' : 'Invoice voided; the amounts are back on the guest folios'); setAction(null); setManual(false); setF({ amount: '', method: 'BankTransfer', reference: '', reason: '' })
    },
  })
  if (!id) return null
  const i = q.data
  const live = i && (i.status === 'Open' || i.status === 'PartPaid')
  const viaGateway = action === 'pay' && !!gw.data?.enabled && !manual && ((f.method === 'MobileMoney' && gw.data.mobileMoney) || (f.method === 'Card' && gw.data.paymentLinks))
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={i ? `Invoice ${i.number}` : 'Invoice'} className="max-w-3xl">
        {q.isLoading && <Loading />}
        {i && (
          <div className="space-y-4">
            <div className="flex flex-wrap items-center gap-2 text-sm"><b className="text-base">{i.corporateName}</b><Badge variant={INVOICE_VARIANT[i.status]}>{INVOICE_LABEL[i.status]}</Badge>
              <span className="text-muted-foreground">Issued {fmtDay(i.issueDate)} · due {fmtDay(i.dueDate, { day: 'numeric', month: 'short', year: 'numeric' })}</span></div>
            <Table><THead><TR><TH>Description</TH><TH className="text-right">Amount</TH></TR></THead>
              <TBody>{i.lines.map((l) => <TR key={l.id}><TD>{l.description}</TD><TD className="text-right tabular-nums">{formatMoney(l.amount)}</TD></TR>)}
                <TR><TD className="font-medium">Paid</TD><TD className="text-right tabular-nums">{formatMoney(i.amountPaid)}</TD></TR>
                <TR><TD className="font-semibold">Balance</TD><TD className="text-right font-semibold tabular-nums">{formatMoney(i.balance)}</TD></TR></TBody></Table>
            {i.payments.length > 0 && <Table><THead><TR><TH>Received</TH><TH>Method</TH><TH>Reference</TH><TH className="text-right">Amount</TH></TR></THead>
              <TBody>{i.payments.map((p) => <TR key={p.id}><TD>{formatDateTime(p.receivedAt)}</TD><TD>{DEPOSIT_LABEL[p.method]}</TD><TD>{p.reference ?? '—'}{p.gatewayChargeId && <span className="text-xs text-muted-foreground"> · verified</span>}</TD><TD className="text-right tabular-nums">{formatMoney(p.amount)}</TD></TR>)}</TBody></Table>}
            {i.notes && <div className="whitespace-pre-line text-sm text-muted-foreground">{i.notes}</div>}
            {action && (
              <form className="space-y-3 rounded-xl border p-3" onSubmit={(e) => { e.preventDefault(); if (!viaGateway) act.mutate(undefined) }}>
                {action === 'pay' ? (
                  <div className="grid gap-2 sm:grid-cols-3">
                    <Field label={`Amount (due ${formatMoney(i.balance)})`}><Input type="number" min={0.01} step="0.01" max={i.balance} required autoFocus value={f.amount} onChange={(e) => setF({ ...f, amount: e.target.value })} /></Field>
                    <Field label="Method"><Select value={f.method} onChange={(e) => setF({ ...f, method: e.target.value as DepositMethod })}>{(Object.keys(DEPOSIT_LABEL) as DepositMethod[]).map((x) => <option key={x} value={x}>{DEPOSIT_LABEL[x]}</option>)}</Select></Field>
                    {!viaGateway && <Field label="Reference"><Input required={f.method !== 'Cash'} value={f.reference} placeholder="Cheque, transfer or MoMo id" onChange={(e) => setF({ ...f, reference: e.target.value })} /></Field>}
                    {f.method === 'MobileMoney' && <div className="sm:col-span-3"><MoMoModeSwitch manual={manual} onChange={setManual} /></div>}
                    {viaGateway && <div className="sm:col-span-3"><GatewayPrompt purpose="Invoice" purposeId={i.id} purposeRef={i.number} channel={f.method === 'MobileMoney' ? 'MobileMoney' : 'Link'}
                      amount={Math.min(Number(f.amount) || 0, i.balance)} busy={act.isPending} onPaid={(c) => act.mutate(c)} /></div>}
                  </div>
                ) : <Field label="Reason for voiding"><Input required autoFocus value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} /></Field>}
                {act.error && <ErrorBox error={act.error} />}
                <div className="flex justify-end gap-2"><Button type="button" variant="ghost" onClick={() => setAction(null)}>Back</Button><Button type="submit" className={viaGateway ? 'hidden' : undefined} variant={action === 'void' ? 'destructive' : 'default'} loading={act.isPending}>{action === 'pay' ? 'Record payment' : 'Void invoice'}</Button></div>
              </form>
            )}
            <DialogFooter>
              <Button variant="outline" onClick={() => printInvoice(i)}><Printer /> Print</Button>
              {live && has('frontdesk.folio.post') && <Button variant="outline" onClick={() => setAction('pay')}><Wallet /> Payment</Button>}
              {live && i.amountPaid === 0 && has('frontdesk.folio.adjust') && <Button variant="destructive" onClick={() => setAction('void')}><XCircle /> Void</Button>}
            </DialogFooter>
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}
