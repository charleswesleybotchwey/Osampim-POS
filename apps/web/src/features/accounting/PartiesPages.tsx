import { Fragment, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Trash2, Pencil } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { cn, uuid } from '@/lib/utils'
import type { ReportTable } from '@/lib/export'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { ExportButtons } from '@/features/reports/shared'
import { AccountSelect, money, todayIso } from './shared'
import type { AgingRow, Bill, BillStatus, Supplier } from './types'
import { MONEY_SUBTYPES } from './types'

const BILL_VARIANT: Record<BillStatus, 'warning' | 'accent' | 'success' | 'outline'> = { Open: 'warning', PartPaid: 'accent', Paid: 'success', Void: 'outline' }

function AgingTable({ rows, title }: { rows: AgingRow[]; title: string }) {
  const [open, setOpen] = useState<string | null>(null)
  const sum = (f: (r: AgingRow) => number) => rows.reduce((s, r) => s + f(r), 0)
  const table: ReportTable<AgingRow> = {
    name: title, rows, showTotals: true,
    columns: [{ header: 'Name', kind: 'text', value: (r) => r.partyName }, { header: 'Current', kind: 'money', value: (r) => r.current, total: sum((r) => r.current) },
      { header: '1–30', kind: 'money', value: (r) => r.d30, total: sum((r) => r.d30) }, { header: '31–60', kind: 'money', value: (r) => r.d60, total: sum((r) => r.d60) },
      { header: '61–90', kind: 'money', value: (r) => r.d90, total: sum((r) => r.d90) }, { header: '90+', kind: 'money', value: (r) => r.over90, total: sum((r) => r.over90) },
      { header: 'Total', kind: 'money', value: (r) => r.total, total: sum((r) => r.total) }],
  }
  return (
    <div>
      <div className="mb-2 flex items-center justify-between"><h3 className="text-sm font-semibold">{title}</h3><ExportButtons meta={{ title, subtitle: `As at ${todayIso()}` }} tables={[table]} csv={table} /></div>
      <div className="overflow-x-auto">
        <Table>
          <THead><TR><TH>Name</TH><TH className="text-right">Current</TH><TH className="text-right">1–30 days</TH><TH className="text-right">31–60</TH><TH className="text-right">61–90</TH><TH className="text-right">90+</TH><TH className="text-right">Total</TH></TR></THead>
          <TBody>
            {rows.length === 0 && <EmptyRow colSpan={7}>Nothing outstanding.</EmptyRow>}
            {rows.map((r) => (
              <Fragment key={r.partyId}>
                <TR className="cursor-pointer" onClick={() => setOpen(open === r.partyId ? null : r.partyId)}>
                  <TD className="font-medium">{r.partyName} <span className="text-xs text-muted-foreground">({r.documents.length})</span></TD>
                  <TD className="text-right tabular-nums">{money(r.current)}</TD><TD className="text-right tabular-nums">{money(r.d30)}</TD><TD className="text-right tabular-nums">{money(r.d60)}</TD>
                  <TD className="text-right tabular-nums">{money(r.d90)}</TD><TD className={cn('text-right tabular-nums', r.over90 > 0 && 'font-semibold text-destructive')}>{money(r.over90)}</TD><TD className="text-right font-semibold tabular-nums">{formatMoney(r.total)}</TD>
                </TR>
                {open === r.partyId && r.documents.map((d) => (
                  <TR key={d.id} className="bg-secondary/30 text-sm"><TD className="pl-8">{d.number} · {d.date} · due {d.due}</TD><TD colSpan={4} className="text-muted-foreground">{d.bucket} · total {formatMoney(d.total)} · paid {formatMoney(d.paid)}</TD><TD /><TD className="text-right tabular-nums">{formatMoney(d.balance)}</TD></TR>
                ))}
              </Fragment>
            ))}
            {rows.length > 0 && <TR className="font-semibold"><TD>Total</TD><TD className="text-right tabular-nums">{money(sum((r) => r.current))}</TD><TD className="text-right tabular-nums">{money(sum((r) => r.d30))}</TD><TD className="text-right tabular-nums">{money(sum((r) => r.d60))}</TD><TD className="text-right tabular-nums">{money(sum((r) => r.d90))}</TD><TD className="text-right tabular-nums">{money(sum((r) => r.over90))}</TD><TD className="text-right tabular-nums">{formatMoney(sum((r) => r.total))}</TD></TR>}
          </TBody>
        </Table>
      </div>
    </div>
  )
}

export function ReceivablesPage() {
  const q = useQuery({ queryKey: ['acc-ar'], queryFn: () => get<AgingRow[]>('/api/accounting/reports/receivables') })
  return (
    <>
      <PageHeader title="Receivables" description="Company accounts (city ledger): unpaid invoices by how long they are overdue. Invoices are raised and paid at Front desk → Company accounts." />
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : <AgingTable rows={q.data!} title="Receivables ageing" />}
    </>
  )
}

type SupForm = { code: string; name: string; tin: string; contactName: string; phone: string; email: string; address: string; momoNumber: string; bankDetails: string; paymentTermsDays: number; defaultExpenseAccountId: string; isActive: boolean; notes: string }

export function PayablesPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [tab, setTab] = useState<'bills' | 'suppliers' | 'ageing'>('bills')
  const [openOnly, setOpenOnly] = useState(true)
  const suppliers = useQuery({ queryKey: ['acc-suppliers'], queryFn: () => get<Supplier[]>('/api/accounting/suppliers') })
  const bills = useQuery({ queryKey: ['acc-bills', openOnly], queryFn: () => get<Bill[]>('/api/accounting/bills', { open: openOnly }) })
  const ageing = useQuery({ queryKey: ['acc-ap'], enabled: tab === 'ageing', queryFn: () => get<AgingRow[]>('/api/accounting/reports/payables') })
  const [supEdit, setSupEdit] = useState<{ id?: string; form: SupForm } | null>(null)
  const [newBill, setNewBill] = useState(false)
  const [pay, setPay] = useState<Bill | null>(null)
  const refresh = () => { qc.invalidateQueries({ queryKey: ['acc-bills'] }); qc.invalidateQueries({ queryKey: ['acc-suppliers'] }); qc.invalidateQueries({ queryKey: ['acc-ap'] }); qc.invalidateQueries({ queryKey: ['acc-accounts'] }) }
  const saveSup = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: SupForm }) => {
      const body = { ...form, defaultExpenseAccountId: form.defaultExpenseAccountId || null }
      return id ? put(`/api/accounting/suppliers/${id}`, body) : post('/api/accounting/suppliers', body)
    },
    onSuccess: () => { toast.success('Supplier saved'); refresh(); setSupEdit(null) },
    onError: (e) => toast.error(e.message),
  })
  const voidBill = useMutation({
    mutationFn: ({ id, reason }: { id: string; reason: string }) => post<Bill>(`/api/accounting/bills/${id}/void`, { reason }),
    onSuccess: (b) => { toast.success(`${b.number} voided`); refresh() },
    onError: (e) => toast.error(e.message),
  })
  const blank = (): SupForm => ({ code: '', name: '', tin: '', contactName: '', phone: '', email: '', address: '', momoNumber: '', bankDetails: '', paymentTermsDays: 30, defaultExpenseAccountId: '', isActive: true, notes: '' })
  const sf = <K extends keyof SupForm>(k: K, v: SupForm[K]) => supEdit && setSupEdit({ ...supEdit, form: { ...supEdit.form, [k]: v } })
  return (
    <>
      <PageHeader title="Payables" description="Supplier bills post the expense (and input tax) against accounts payable; payments come out of cash, bank or mobile money."
        actions={has('accounting.expense.create') && <div className="flex gap-2"><Button variant="outline" onClick={() => setSupEdit({ form: blank() })}><Plus /> Supplier</Button><Button onClick={() => setNewBill(true)} disabled={!suppliers.data?.length}><Plus /> Bill</Button></div>} />
      <div className="mb-3 flex gap-1.5">
        {(['bills', 'suppliers', 'ageing'] as const).map((t) => <button key={t} onClick={() => setTab(t)} className={cn('rounded-full border px-3 py-1 text-sm capitalize', tab === t ? 'border-primary bg-primary text-primary-foreground' : 'bg-card')}>{t}</button>)}
      </div>
      {tab === 'bills' && (bills.isLoading ? <Loading /> : bills.error ? <ErrorBox error={bills.error} /> : (
        <>
          <label className="mb-2 flex items-center gap-2 text-sm"><input type="checkbox" checked={openOnly} onChange={(e) => setOpenOnly(e.target.checked)} />Unpaid only</label>
          <div className="overflow-x-auto">
            <Table>
              <THead><TR><TH>Bill</TH><TH>Supplier</TH><TH>Date</TH><TH>Due</TH><TH>Status</TH><TH className="text-right">Total</TH><TH className="text-right">Balance</TH><TH /></TR></THead>
              <TBody>
                {bills.data!.length === 0 && <EmptyRow colSpan={8}>No bills.</EmptyRow>}
                {bills.data!.map((b) => (
                  <TR key={b.id}>
                    <TD className="font-mono text-xs">{b.number}{b.supplierRef && <div className="font-sans text-muted-foreground">{b.supplierRef}</div>}</TD>
                    <TD>{b.supplierName}<div className="max-w-xs truncate text-xs text-muted-foreground">{b.lines.map((l) => l.description).join(', ')}</div></TD>
                    <TD className="whitespace-nowrap">{b.billDate}</TD><TD className={cn('whitespace-nowrap', b.overdue && 'font-medium text-destructive')}>{b.dueDate}</TD>
                    <TD><Badge variant={BILL_VARIANT[b.status]}>{b.status === 'PartPaid' ? 'Part paid' : b.status}</Badge></TD>
                    <TD className="text-right tabular-nums">{formatMoney(b.total)}</TD><TD className="text-right tabular-nums">{b.status === 'Void' ? '—' : formatMoney(b.balance)}</TD>
                    <TD className="whitespace-nowrap text-right">
                      {has('accounting.expense.approve') && (b.status === 'Open' || b.status === 'PartPaid') && <Button size="sm" onClick={() => setPay(b)}>Pay</Button>}
                      {has('accounting.expense.approve') && b.status === 'Open' && <Button size="sm" variant="ghost" onClick={() => { const r = prompt(`Void ${b.number}? Reason:`); if (r?.trim()) voidBill.mutate({ id: b.id, reason: r.trim() }) }}>Void</Button>}
                    </TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          </div>
        </>
      ))}
      {tab === 'suppliers' && (suppliers.isLoading ? <Loading /> : suppliers.error ? <ErrorBox error={suppliers.error} /> : (
        <Table>
          <THead><TR><TH>Code</TH><TH>Name</TH><TH>Contact</TH><TH>Terms</TH><TH className="text-right">Owed</TH><TH /></TR></THead>
          <TBody>
            {suppliers.data!.length === 0 && <EmptyRow colSpan={6}>No suppliers yet.</EmptyRow>}
            {suppliers.data!.map((s) => (
              <TR key={s.id} className={cn(!s.isActive && 'opacity-50')}>
                <TD className="font-mono text-xs">{s.code}</TD><TD className="font-medium">{s.name}{s.tin && <div className="text-xs text-muted-foreground">TIN {s.tin}</div>}</TD>
                <TD className="text-sm">{[s.contactName, s.phone, s.momoNumber && `MoMo ${s.momoNumber}`].filter(Boolean).join(' · ')}</TD><TD>{s.paymentTermsDays} days</TD>
                <TD className="text-right tabular-nums">{money(s.balance)}</TD>
                <TD className="text-right">{has('accounting.expense.create') && <Button size="sm" variant="ghost" onClick={() => setSupEdit({ id: s.id, form: { code: s.code, name: s.name, tin: s.tin ?? '', contactName: s.contactName ?? '', phone: s.phone ?? '', email: s.email ?? '', address: s.address ?? '', momoNumber: s.momoNumber ?? '', bankDetails: s.bankDetails ?? '', paymentTermsDays: s.paymentTermsDays, defaultExpenseAccountId: s.defaultExpenseAccountId ?? '', isActive: s.isActive, notes: s.notes ?? '' } })}><Pencil /></Button>}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      ))}
      {tab === 'ageing' && (ageing.isLoading ? <Loading /> : ageing.error ? <ErrorBox error={ageing.error} /> : <AgingTable rows={ageing.data!} title="Payables ageing" />)}

      <Dialog open={!!supEdit} onOpenChange={(o) => !o && setSupEdit(null)}>
        {supEdit && (
          <DialogContent title={supEdit.id ? 'Edit supplier' : 'New supplier'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); saveSup.mutate(supEdit) }}>
              <div className="grid grid-cols-[8rem_1fr] gap-3"><Field label="Code"><Input placeholder="Automatic" value={supEdit.form.code} onChange={(e) => sf('code', e.target.value)} maxLength={16} /></Field><Field label="Name"><Input value={supEdit.form.name} onChange={(e) => sf('name', e.target.value)} required autoFocus /></Field></div>
              <div className="grid grid-cols-2 gap-3">
                <Field label="TIN"><Input value={supEdit.form.tin} onChange={(e) => sf('tin', e.target.value)} /></Field>
                <Field label="Payment terms (days)"><Input type="number" min={0} max={365} value={supEdit.form.paymentTermsDays} onChange={(e) => sf('paymentTermsDays', Number(e.target.value))} /></Field>
                <Field label="Contact person"><Input value={supEdit.form.contactName} onChange={(e) => sf('contactName', e.target.value)} /></Field>
                <Field label="Phone"><Input value={supEdit.form.phone} onChange={(e) => sf('phone', e.target.value)} inputMode="tel" /></Field>
                <Field label="Email"><Input type="email" value={supEdit.form.email} onChange={(e) => sf('email', e.target.value)} /></Field>
                <Field label="MoMo number"><Input value={supEdit.form.momoNumber} onChange={(e) => sf('momoNumber', e.target.value)} inputMode="tel" /></Field>
              </div>
              <Field label="Bank details"><Input value={supEdit.form.bankDetails} onChange={(e) => sf('bankDetails', e.target.value)} placeholder="GCB Ridge, 1021130012345" /></Field>
              <Field label="Address"><Input value={supEdit.form.address} onChange={(e) => sf('address', e.target.value)} /></Field>
              <Field label="Usual expense account"><AccountSelect value={supEdit.form.defaultExpenseAccountId} onChange={(v) => sf('defaultExpenseAccountId', v)} types={['Expense', 'Asset']} placeholder="None" /></Field>
              <SwitchField label="Active" checked={supEdit.form.isActive} onCheckedChange={(v) => sf('isActive', v)} />
              <DialogFooter><Button type="submit" loading={saveSup.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
      {newBill && suppliers.data && <BillDialog suppliers={suppliers.data.filter((s) => s.isActive)} onClose={() => setNewBill(false)} onDone={() => { setNewBill(false); refresh() }} />}
      {pay && <PayDialog bill={pay} onClose={() => setPay(null)} onDone={() => { setPay(null); refresh() }} />}
    </>
  )
}

type BLine = { key: number; accountId: string; description: string; amount: string; tax: string }

function BillDialog({ suppliers, onClose, onDone }: { suppliers: Supplier[]; onClose: () => void; onDone: () => void }) {
  const [supplierId, setSupplierId] = useState(''); const [ref, setRef] = useState(''); const [date, setDate] = useState(todayIso()); const [due, setDue] = useState(''); const [notes, setNotes] = useState('')
  const [lines, setLines] = useState<BLine[]>([{ key: 0, accountId: '', description: '', amount: '', tax: '' }]); const [id] = useState(uuid)
  const supplier = suppliers.find((s) => s.id === supplierId)
  const total = useMemo(() => lines.reduce((s, l) => s + (Number(l.amount) || 0) + (Number(l.tax) || 0), 0), [lines])
  const save = useMutation({
    mutationFn: () => post<Bill>('/api/accounting/bills', { id, supplierId, supplierRef: ref || null, billDate: date, dueDate: due || null, notes: notes || null,
      lines: lines.filter((l) => l.accountId && Number(l.amount) > 0).map((l) => ({ accountId: l.accountId, description: l.description || supplier?.name || 'Bill', amount: Number(l.amount), taxAmount: Number(l.tax) || 0 })) }),
    onSuccess: (b) => { toast.success(`${b.number} entered · ${formatMoney(b.total)} owed to ${b.supplierName}`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  const set = (key: number, patch: Partial<BLine>) => setLines(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)))
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Supplier bill" className="max-w-3xl">
        <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Supplier"><Select value={supplierId} required
              onChange={(e) => { setSupplierId(e.target.value); const s = suppliers.find((x) => x.id === e.target.value); if (s?.defaultExpenseAccountId) setLines(lines.map((l) => (l.accountId ? l : { ...l, accountId: s.defaultExpenseAccountId! }))) }}>
              <option value="">Choose…</option>{suppliers.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</Select></Field>
            <Field label="Their invoice number"><Input value={ref} onChange={(e) => setRef(e.target.value)} maxLength={64} /></Field>
            <Field label="Bill date"><Input type="date" value={date} onChange={(e) => setDate(e.target.value)} required /></Field>
            <Field label="Due date" hint={supplier ? `Default: ${supplier.paymentTermsDays} days after the bill` : undefined}><Input type="date" value={due} onChange={(e) => setDue(e.target.value)} /></Field>
          </div>
          <div className="space-y-1.5">
            <div className="hidden grid-cols-[1fr_1fr_7rem_6rem_2.25rem] gap-2 text-xs font-medium text-muted-foreground md:grid"><span>Expense account</span><span>Description</span><span className="text-right">Amount</span><span className="text-right">Input tax</span><span /></div>
            {lines.map((l) => (
              <div key={l.key} className="grid grid-cols-2 gap-2 md:grid-cols-[1fr_1fr_7rem_6rem_2.25rem]">
                <AccountSelect className="col-span-2 md:col-span-1" value={l.accountId} onChange={(v) => set(l.key, { accountId: v })} types={['Expense', 'Asset']} />
                <Input className="col-span-2 md:col-span-1" placeholder="What for" value={l.description} onChange={(e) => set(l.key, { description: e.target.value })} />
                <Input type="number" step="0.01" min={0} className="text-right" placeholder="Amount" value={l.amount} onChange={(e) => set(l.key, { amount: e.target.value })} />
                <Input type="number" step="0.01" min={0} className="text-right" placeholder="VAT" value={l.tax} onChange={(e) => set(l.key, { tax: e.target.value })} />
                <Button type="button" variant="ghost" size="icon" disabled={lines.length <= 1} onClick={() => setLines(lines.filter((x) => x.key !== l.key))}><Trash2 /></Button>
              </div>
            ))}
            <Button type="button" variant="outline" size="sm" onClick={() => setLines([...lines, { key: Math.max(...lines.map((x) => x.key)) + 1, accountId: supplier?.defaultExpenseAccountId ?? '', description: '', amount: '', tax: '' }])}><Plus /> Line</Button>
          </div>
          <Field label="Notes"><Textarea rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
          <DialogFooter className="items-center sm:justify-between"><span className="text-sm">Total <b className="tabular-nums">{formatMoney(total)}</b></span><Button type="submit" disabled={!supplierId || total <= 0} loading={save.isPending}>Enter bill</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function PayDialog({ bill, onClose, onDone }: { bill: Bill; onClose: () => void; onDone: () => void }) {
  const [amount, setAmount] = useState(String(bill.balance)); const [from, setFrom] = useState(''); const [date, setDate] = useState(todayIso()); const [ref, setRef] = useState(''); const [id] = useState(uuid)
  const save = useMutation({
    mutationFn: () => post<Bill>(`/api/accounting/bills/${bill.id}/pay`, { id, date, amount: Number(amount), paidFromAccountId: from, reference: ref || null }),
    onSuccess: (b) => { toast.success(b.status === 'Paid' ? `${b.number} paid in full` : `${formatMoney(Number(amount))} paid · ${formatMoney(b.balance)} left`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Pay ${bill.number} · ${bill.supplierName}`}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <p className="text-sm text-muted-foreground">{formatMoney(bill.balance)} due {bill.dueDate}{bill.supplierRef && ` · their ref ${bill.supplierRef}`}</p>
          <div className="grid grid-cols-2 gap-3">
            <Field label="Amount"><Input type="number" step="0.01" min={0.01} max={bill.balance} value={amount} onChange={(e) => setAmount(e.target.value)} required /></Field>
            <Field label="Date"><Input type="date" value={date} onChange={(e) => setDate(e.target.value)} required /></Field>
          </div>
          <Field label="Paid from"><AccountSelect value={from} onChange={setFrom} subTypes={MONEY_SUBTYPES} required /></Field>
          <Field label="Reference"><Input value={ref} onChange={(e) => setRef(e.target.value)} placeholder="Cheque no., transfer ref, MoMo ID" /></Field>
          <DialogFooter><Button type="submit" disabled={!from || Number(amount) <= 0} loading={save.isPending}>Record payment</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
