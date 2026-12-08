import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Printer, CheckCircle2, Banknote, Trash2, RefreshCw } from 'lucide-react'
import { get, post, del } from '@/lib/api'
import { cn, uuid } from '@/lib/utils'
import { exportXlsx } from '@/lib/export'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { PayFromSelect } from '@/features/procurement/shared'
import { EmployeeSelect, StatusBadge, money, monthName, printPayslips, useHrSettings } from './shared'
import type { Loan, LoanStatus, PayrollRun, Payslip } from './types'

// ================= payroll =================

export function PayrollPage() {
  const has = useSession((s) => s.has)
  const qc = useQueryClient()
  const now = new Date()
  const [year, setYear] = useState(now.getFullYear()); const [month, setMonth] = useState(now.getMonth() + 1)
  const runs = useQuery({ queryKey: ['hr-runs'], queryFn: () => get<PayrollRun[]>('/api/hr/payroll') })
  const [open, setOpen] = useState<string | null>(null)
  const prepare = useMutation({
    mutationFn: () => post<PayrollRun>('/api/hr/payroll', { year, month }),
    onSuccess: (r) => { toast.success(`${monthName(r.year, r.month)} prepared: ${r.headcount} people, net ${money(r.net)}`); qc.invalidateQueries({ queryKey: ['hr-runs'] }); setOpen(r.id) },
    onError: (e) => toast.error(e.message),
  })
  return (
    <>
      <PageHeader title="Payroll" description="Prepare the month from salaries, allowances, attendance, unpaid leave, overtime, loans and staff meals. Someone else approves it (which posts it to the ledger), then it is paid." />
      {has('payroll.run') && <div className="mb-4 flex flex-wrap items-end gap-2">
        <Field label="Month"><Select className="w-40" value={month} onChange={(e) => setMonth(Number(e.target.value))}>{Array.from({ length: 12 }, (_, i) => <option key={i} value={i + 1}>{new Date(2026, i, 1).toLocaleString('en-GB', { month: 'long' })}</option>)}</Select></Field>
        <Field label="Year"><Input className="w-24" type="number" value={year} onChange={(e) => setYear(Number(e.target.value))} /></Field>
        <Button onClick={() => prepare.mutate()} loading={prepare.isPending}><RefreshCw /> Prepare</Button>
      </div>}
      {runs.isLoading ? <Loading /> : runs.error ? <ErrorBox error={runs.error} /> : (
        <Table>
          <THead><TR><TH>Month</TH><TH className="text-right">People</TH><TH className="text-right">Gross</TH><TH className="text-right">SSNIT (both)</TH><TH className="text-right">PAYE</TH><TH className="text-right">Net</TH><TH>Status</TH></TR></THead>
          <TBody>
            {runs.data!.length === 0 && <EmptyRow colSpan={7}>No payroll yet.</EmptyRow>}
            {runs.data!.map((r) => (
              <TR key={r.id} className="cursor-pointer" onClick={() => setOpen(r.id)}>
                <TD className="font-medium">{monthName(r.year, r.month)}<div className="text-xs font-normal text-muted-foreground">prepared by {r.preparedByName}</div></TD>
                <TD className="text-right">{r.headcount}</TD><TD className="text-right tabular-nums">{money(r.gross)}</TD><TD className="text-right tabular-nums">{money(r.ssnitEmployee + r.ssnitEmployer)}</TD>
                <TD className="text-right tabular-nums">{money(r.paye)}</TD><TD className="text-right tabular-nums font-medium">{money(r.net)}</TD>
                <TD><StatusBadge status={r.status} />{r.approvedByName && <div className="text-xs text-muted-foreground">{r.approvedByName}</div>}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {open && <RunDialog id={open} onClose={() => setOpen(null)} />}
    </>
  )
}

function exports(r: PayrollRun, kind: 'register' | 'ssnit' | 'paye' | 'bank', tier1: number, tier2: number) {
  const meta = { title: `${{ register: 'Payroll register', ssnit: 'SSNIT contribution schedule', paye: 'PAYE schedule', bank: 'Salary payment list' }[kind]} ${monthName(r.year, r.month)}`, subtitle: `${r.headcount} employees` }
  const P = r.payslips
  const col = <T,>(header: string, kindC: 'text' | 'money' | 'qty', value: (p: T) => string | number | null, total?: number) => ({ header, kind: kindC, value, total })
  if (kind === 'register') exportXlsx(meta, [{ name: 'Register', showTotals: true, rows: P, columns: [
    col<Payslip>('No.', 'text', (p) => p.employeeNumber), col<Payslip>('Name', 'text', (p) => p.employeeName), col<Payslip>('Department', 'text', (p) => p.department),
    col<Payslip>('Basic', 'money', (p) => p.basic, P.reduce((s, p) => s + p.basic, 0)), col<Payslip>('Allowances', 'money', (p) => p.allowances, P.reduce((s, p) => s + p.allowances, 0)),
    col<Payslip>('Overtime', 'money', (p) => p.overtime, P.reduce((s, p) => s + p.overtime, 0)), col<Payslip>('Gross', 'money', (p) => p.gross, r.gross),
    col<Payslip>('SSNIT 5.5%', 'money', (p) => p.ssnitEmployee, r.ssnitEmployee), col<Payslip>('Taxable', 'money', (p) => p.taxableIncome, P.reduce((s, p) => s + p.taxableIncome, 0)),
    col<Payslip>('PAYE', 'money', (p) => p.paye, r.paye), col<Payslip>('Loans', 'money', (p) => p.loanDeductions, r.loanDeductions), col<Payslip>('Other', 'money', (p) => p.otherDeductions, r.otherDeductions),
    col<Payslip>('Net', 'money', (p) => p.net, r.net), col<Payslip>('Employer SSNIT', 'money', (p) => p.ssnitEmployer, r.ssnitEmployer)] }])
  if (kind === 'ssnit') {
    const rows = P.filter((p) => p.ssnitBase > 0)
    const t = (p: Payslip) => p.ssnitEmployee + p.ssnitEmployer
    exportXlsx(meta, [{ name: 'SSNIT', showTotals: true, rows, columns: [
      col<Payslip>('SSNIT number', 'text', (p) => p.ssnitNumber ?? ''), col<Payslip>('Ghana Card', 'text', (p) => p.ghanaCard ?? ''), col<Payslip>('Name', 'text', (p) => p.employeeName),
      col<Payslip>('Basic salary', 'money', (p) => p.ssnitBase, rows.reduce((s, p) => s + p.ssnitBase, 0)), col<Payslip>('Employee', 'money', (p) => p.ssnitEmployee, rows.reduce((s, p) => s + p.ssnitEmployee, 0)),
      col<Payslip>('Employer', 'money', (p) => p.ssnitEmployer, rows.reduce((s, p) => s + p.ssnitEmployer, 0)), col<Payslip>('Total', 'money', t, rows.reduce((s, p) => s + t(p), 0)),
      col<Payslip>(`Tier 1 (${tier1}%)`, 'money', (p) => Math.round(p.ssnitBase * tier1) / 100), col<Payslip>(`Tier 2 (${tier2}%)`, 'money', (p) => Math.round(p.ssnitBase * tier2) / 100)] }])
  }
  if (kind === 'paye') exportXlsx(meta, [{ name: 'PAYE', showTotals: true, rows: P, columns: [
    col<Payslip>('TIN / Ghana Card', 'text', (p) => p.ghanaCard ?? ''), col<Payslip>('Name', 'text', (p) => p.employeeName), col<Payslip>('Position', 'text', (p) => p.position),
    col<Payslip>('Basic', 'money', (p) => p.basic), col<Payslip>('Allowances + overtime', 'money', (p) => p.allowances + p.overtime), col<Payslip>('SSNIT relief', 'money', (p) => p.ssnitEmployee),
    col<Payslip>('Chargeable income', 'money', (p) => p.taxableIncome, P.reduce((s, p) => s + p.taxableIncome, 0)), col<Payslip>('Tax deducted', 'money', (p) => p.paye, r.paye)] }])
  if (kind === 'bank') exportXlsx(meta, [{ name: 'Payments', showTotals: true, rows: P.filter((p) => p.net > 0), columns: [
    col<Payslip>('Name', 'text', (p) => p.employeeName), col<Payslip>('Method', 'text', (p) => p.payMethod), col<Payslip>('Account / number', 'text', (p) => p.payTo ?? ''),
    col<Payslip>('Amount', 'money', (p) => p.net, r.net), col<Payslip>('Reference', 'text', () => `Salary ${monthName(r.year, r.month)}`)] }])
}

function RunDialog({ id, onClose }: { id: string; onClose: () => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has); const me = useSession((s) => s.user?.id)
  const q = useQuery({ queryKey: ['hr-run', id], queryFn: () => get<PayrollRun>(`/api/hr/payroll/${id}`) })
  const [slip, setSlip] = useState<Payslip | null>(null); const [paying, setPaying] = useState(false)
  const refresh = () => { qc.invalidateQueries({ queryKey: ['hr-runs'] }); qc.invalidateQueries({ queryKey: ['hr-run', id] }); qc.invalidateQueries({ queryKey: ['hr-loans'] }) }
  const act = useMutation({
    mutationFn: ({ path, body }: { path: string; body?: unknown }) => path === 'delete' ? del(`/api/hr/payroll/${id}`) : path === 'prepare' ? post('/api/hr/payroll', body) : post(`/api/hr/payroll/${id}/${path}`, body ?? {}),
    onSuccess: (_, v) => { toast.success({ approve: 'Approved and posted to the ledger', delete: 'Draft deleted', prepare: 'Recalculated' }[v.path] ?? 'Done'); refresh(); if (v.path === 'delete') onClose() },
    onError: (e) => toast.error(e.message),
  })
  const r = q.data
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={r ? `Payroll ${monthName(r.year, r.month)}` : 'Payroll'} className="max-w-6xl">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : r && (
          <div className="min-w-0 space-y-3">
            <div className="grid grid-cols-2 gap-2 sm:grid-cols-3 lg:grid-cols-6">{[['People', String(r.headcount)], ['Gross', money(r.gross)], ['SSNIT employee', money(r.ssnitEmployee)], ['SSNIT employer', money(r.ssnitEmployer)], ['PAYE', money(r.paye)], ['Net pay', money(r.net)]].map(([l, v]) => (
              <div key={l} className="rounded-lg border p-2"><div className="text-xs text-muted-foreground">{l}</div><div className="font-semibold tabular-nums">{v}</div></div>))}</div>
            <div className="text-xs text-muted-foreground"><StatusBadge status={r.status} /> Prepared by {r.preparedByName}{r.approvedByName && ` · approved by ${r.approvedByName}`}{r.paidByName && ` · paid by ${r.paidByName}`}</div>
            <div className="max-h-[50dvh] overflow-auto">
              <Table>
                <THead><TR><TH>Employee</TH><TH className="text-right">Basic</TH><TH className="text-right">Allow.</TH><TH className="text-right">OT</TH><TH className="text-right">Gross</TH><TH className="text-right">SSNIT</TH><TH className="text-right">PAYE</TH><TH className="text-right">Loans</TH><TH className="text-right">Other</TH><TH className="text-right">Net</TH></TR></THead>
                <TBody>{r.payslips.map((p) => (
                  <TR key={p.id} className="cursor-pointer" onClick={() => setSlip(p)}>
                    <TD className="whitespace-nowrap">{p.employeeName}<div className="text-xs text-muted-foreground">{p.employeeNumber} · {p.department}{p.unpaidLeaveDays ? ` · ${p.unpaidLeaveDays} unpaid day(s)` : ''}</div></TD>
                    {[p.basic, p.allowances, p.overtime, p.gross, p.ssnitEmployee, p.paye, p.loanDeductions, p.otherDeductions].map((v, i) => <TD key={i} className="text-right tabular-nums">{v ? money(v) : '—'}</TD>)}
                    <TD className={cn('text-right font-medium tabular-nums', p.net === 0 && 'text-destructive')}>{money(p.net)}</TD>
                  </TR>))}</TBody>
              </Table>
            </div>
            <DialogFooter className="flex-wrap gap-2">
              <ExportMenu run={r} />
              <Button variant="outline" onClick={() => printPayslips(r.payslips)}><Printer /> Payslips</Button>
              {r.status === 'Draft' && has('payroll.run') && <>
                <Button variant="ghost" onClick={() => confirm('Delete this draft?') && act.mutate({ path: 'delete' })}><Trash2 /> Delete</Button>
                <Button variant="outline" onClick={() => act.mutate({ path: 'prepare', body: { year: r.year, month: r.month } })}><RefreshCw /> Recalculate</Button></>}
              {r.status === 'Draft' && has('payroll.approve') && r.preparedBy !== me && <Button onClick={() => confirm(`Approve ${monthName(r.year, r.month)} payroll? Attendance and leave for the month are then locked.`) && act.mutate({ path: 'approve' })} loading={act.isPending}><CheckCircle2 /> Approve</Button>}
              {r.status === 'Approved' && has('payroll.pay') && <Button onClick={() => setPaying(true)}><Banknote /> Record payment</Button>}
            </DialogFooter>
          </div>
        )}
        {slip && <Dialog open onOpenChange={(o) => !o && setSlip(null)}><DialogContent title={`${slip.employeeName} · ${monthName(slip.year, slip.month)}`}>
          <Table><TBody>{slip.lines.map((l, i) => <TR key={i}><TD className={cn(l.kind === 'Employer' && 'text-muted-foreground')}>{l.name}<span className="ml-1 text-xs text-muted-foreground">{l.kind === 'Employer' ? '(employer cost)' : l.kind !== 'Earning' ? '(deducted)' : ''}</span></TD><TD className="text-right tabular-nums">{money(l.amount)}</TD></TR>)}
            <TR><TD className="font-semibold">Net pay</TD><TD className="text-right font-semibold tabular-nums">{money(slip.net)}</TD></TR></TBody></Table>
          <p className="text-xs text-muted-foreground">Taxable income {money(slip.taxableIncome)} · paid to {slip.payTo ?? slip.payMethod}</p>
          <DialogFooter><Button variant="outline" onClick={() => printPayslips([slip])}><Printer /> Print</Button></DialogFooter>
        </DialogContent></Dialog>}
        {paying && r && <PayDialog run={r} onClose={() => setPaying(false)} onDone={() => { setPaying(false); refresh() }} />}
      </DialogContent>
    </Dialog>
  )
}

function ExportMenu({ run }: { run: PayrollRun }) {
  const s = useHrSettings()
  const tier1 = 13.5; const tier2 = Math.max(0, (s.data?.ssnitEmployeePercent ?? 5.5) + (s.data?.ssnitEmployerPercent ?? 13) - tier1)
  return (
    <Select className="h-10 w-52" value="" onChange={(e) => { if (e.target.value) exports(run, e.target.value as 'register', tier1, tier2) }}>
      <option value="">Export to Excel…</option><option value="register">Payroll register</option><option value="ssnit">SSNIT schedule</option><option value="paye">PAYE schedule (GRA)</option><option value="bank">Bank / MoMo payment list</option>
    </Select>
  )
}

function PayDialog({ run, onClose, onDone }: { run: PayrollRun; onClose: () => void; onDone: () => void }) {
  const [from, setFrom] = useState(''); const [date, setDate] = useState('')
  const save = useMutation({
    mutationFn: () => post<PayrollRun>(`/api/hr/payroll/${run.id}/pay`, { paidFromAccountId: from, date: date || null }),
    onSuccess: () => { toast.success('Salaries recorded as paid'); onDone() }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Pay ${money(run.net)}`} description="Export the payment list for the bank or MoMo bulk payment, then record it here.">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="Paid from"><PayFromSelect value={from} onChange={setFrom} /></Field>
          <Field label="Date"><Input type="date" value={date} onChange={(e) => setDate(e.target.value)} /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending} disabled={!from}>Record payment</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ================= loans =================

export function LoansPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [status, setStatus] = useState<LoanStatus | ''>('')
  const q = useQuery({ queryKey: ['hr-loans', status], queryFn: () => get<Loan[]>('/api/hr/loans', { status: status || undefined }) })
  const [create, setCreate] = useState(false); const [deciding, setDeciding] = useState<Loan | null>(null)
  return (
    <>
      <PageHeader title="Loans & advances" description="Paid out when approved by someone other than the requester; recovered from pay each month until settled."
        actions={has('payroll.run') && <Button onClick={() => setCreate(true)}><Plus /> Loan or advance</Button>} />
      <Select className="mb-3 h-9 w-36" value={status} onChange={(e) => setStatus(e.target.value as LoanStatus | '')}><option value="">All</option>{['Pending', 'Active', 'Settled', 'Rejected'].map((s) => <option key={s}>{s}</option>)}</Select>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>Loan</TH><TH>Employee</TH><TH className="text-right">Amount</TH><TH className="text-right">Monthly</TH><TH className="text-right">Balance</TH><TH>Status</TH><TH /></TR></THead>
          <TBody>
            {q.data!.length === 0 && <EmptyRow colSpan={7}>No loans.</EmptyRow>}
            {q.data!.map((l) => (
              <TR key={l.id}>
                <TD className="font-mono text-xs">{l.number}<div className="font-sans text-muted-foreground">{l.kind} · from {String(l.startPeriod).slice(0, 4)}-{String(l.startPeriod).slice(4)}</div></TD>
                <TD>{l.employeeName}<div className="text-xs text-muted-foreground">{l.reason}</div></TD>
                <TD className="text-right tabular-nums">{money(l.amount)}</TD><TD className="text-right tabular-nums">{money(l.instalment)}</TD><TD className="text-right tabular-nums">{money(l.balance)}</TD>
                <TD><StatusBadge status={l.status} />{l.decidedByName && <div className="text-xs text-muted-foreground">{l.decidedByName}{l.decisionNote && `: ${l.decisionNote}`}</div>}</TD>
                <TD className="text-right">{l.status === 'Pending' && has('payroll.approve') && <Button size="sm" onClick={() => setDeciding(l)}>Decide</Button>}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {create && <LoanDialog onClose={() => setCreate(false)} onDone={() => { setCreate(false); qc.invalidateQueries({ queryKey: ['hr-loans'] }) }} />}
      {deciding && <DecideLoan loan={deciding} onClose={() => setDeciding(null)} onDone={() => { setDeciding(null); qc.invalidateQueries({ queryKey: ['hr-loans'] }) }} />}
    </>
  )
}

export function LoanDialog({ self, onClose, onDone }: { self?: boolean; onClose: () => void; onDone: () => void }) {
  const [id] = useState(uuid)
  const [emp, setEmp] = useState(''); const [kind, setKind] = useState<'Loan' | 'Advance'>('Advance'); const [amount, setAmount] = useState(''); const [inst, setInst] = useState(''); const [reason, setReason] = useState('')
  const save = useMutation({
    mutationFn: () => post<Loan>(self ? '/api/hr/me/loans' : '/api/hr/loans', { id, employeeId: self ? null : emp, kind, amount: Number(amount), instalment: Number(kind === 'Advance' ? amount : inst), startPeriod: null, reason }),
    onSuccess: (l) => { toast.success(`${l.number} waiting for approval`); onDone() }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={self ? 'Ask for a loan or advance' : 'Loan or advance'}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          {!self && <Field label="Employee"><EmployeeSelect value={emp} onChange={setEmp} required /></Field>}
          <div className="grid grid-cols-3 gap-3">
            <Field label="Kind"><Select value={kind} onChange={(e) => setKind(e.target.value as 'Loan')}><option value="Advance">Salary advance</option><option value="Loan">Loan</option></Select></Field>
            <Field label="Amount"><Input type="number" step="0.01" min={1} value={amount} onChange={(e) => setAmount(e.target.value)} required /></Field>
            {kind === 'Loan' && <Field label="Per month"><Input type="number" step="0.01" min={1} value={inst} onChange={(e) => setInst(e.target.value)} required /></Field>}
          </div>
          <Field label="What for"><Input value={reason} onChange={(e) => setReason(e.target.value)} required /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending} disabled={!self && !emp}>Send for approval</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function DecideLoan({ loan, onClose, onDone }: { loan: Loan; onClose: () => void; onDone: () => void }) {
  const [from, setFrom] = useState(''); const [note, setNote] = useState('')
  const decide = useMutation({
    mutationFn: (approve: boolean) => post<Loan>(`/api/hr/loans/${loan.id}/decide`, { approve, note: note || null, paidFromAccountId: approve ? from : null }),
    onSuccess: (l) => { toast.success(`${l.number} ${l.status === 'Active' ? 'approved and paid out' : 'refused'}`); onDone() }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`${loan.number} · ${loan.employeeName}`} description={`${money(loan.amount)} ${loan.kind.toLowerCase()}, ${money(loan.instalment)} a month — ${loan.reason}`}>
        <Field label="Pay out from"><PayFromSelect value={from} onChange={setFrom} /></Field>
        <Field label="Note"><Input value={note} onChange={(e) => setNote(e.target.value)} placeholder="Required to refuse" /></Field>
        <DialogFooter><Button variant="outline" onClick={() => decide.mutate(false)} disabled={!note.trim()}>Refuse</Button><Button onClick={() => decide.mutate(true)} disabled={!from} loading={decide.isPending}>Approve &amp; pay out</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
