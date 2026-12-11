import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { CheckCircle2, AlertTriangle, Lock, Plus, Sparkles, Undo2 } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { cn } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import type { ReportTable } from '@/lib/export'
import { useSession } from '@/stores/session'
import { ExportButtons, useOutlets } from '@/features/reports/shared'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { CostCentreSelect, signed, todayIso, useCostCentres } from './shared'
import type { BalanceSheet, Budget, CashFlow, CostCentre, Departments, IncomeStatement, StatementSection, YearStatus } from './types'

const yearStart = () => `${new Date().getFullYear()}-01-01`
const fmt = (iso: string) => new Date(iso + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })
const pct = (v: number | null) => (v === null ? '—' : `${v}%`)
const amt = (v: number | null | undefined) => (v === null || v === undefined ? '' : signed(Math.round(v * 100) / 100))

type Flat = { label: string; amount: number | null; compare: number | null; budget: number | null; bold?: boolean }
const flatten = (sections: (StatementSection | Flat)[]): Flat[] => sections.flatMap((s) => ('lines' in s
  ? [{ label: s.title, amount: null, compare: null, budget: null, bold: true }, ...s.lines.map((l) => ({ label: `${l.code ? l.code + ' ' : ''}${l.name}`, amount: l.amount, compare: l.compare, budget: l.budget })),
    { label: `Total ${s.title.toLowerCase()}`, amount: s.total, compare: s.compareTotal, budget: s.budgetTotal, bold: true }]
  : [s]))
const table = (name: string, rows: Flat[], compare: boolean, budget: boolean): ReportTable<Flat> => ({
  name, rows, columns: [{ header: 'Item', kind: 'text', value: (r) => r.label }, { header: 'Amount', kind: 'money', value: (r) => r.amount },
    ...(compare ? [{ header: 'Compared', kind: 'money' as const, value: (r: Flat) => r.compare }] : []), ...(budget ? [{ header: 'Budget', kind: 'money' as const, value: (r: Flat) => r.budget }] : [])],
})

function SectionRows({ s, compare, budget, to, from, negate }: { s: StatementSection; compare: boolean; budget: boolean; to?: string; from?: string; negate?: boolean }) {
  const n = (v: number | null) => (v === null ? null : negate ? -v : v)
  return (
    <>
      <TR className="bg-muted/30"><TD colSpan={2 + (compare ? 1 : 0) + (budget ? 2 : 0)} className="text-xs font-semibold uppercase tracking-wide text-muted-foreground">{s.title}</TD></TR>
      {s.lines.length === 0 && <TR><TD colSpan={5} className="text-sm text-muted-foreground">Nothing posted.</TD></TR>}
      {s.lines.map((l, i) => (
        <TR key={(l.accountId ?? '') + i}>
          <TD className="pl-6 text-sm">{l.accountId && to ? <Link className="hover:underline" to={`../ledger?account=${l.accountId}&to=${to}${from ? `&from=${from}` : ''}`}><span className="font-mono text-xs text-muted-foreground">{l.code}</span> {l.name}</Link> : l.name}</TD>
          <TD className="text-right tabular-nums">{amt(n(l.amount))}</TD>
          {compare && <TD className="text-right tabular-nums text-muted-foreground">{amt(n(l.compare))}</TD>}
          {budget && <><TD className="text-right tabular-nums text-muted-foreground">{amt(n(l.budget))}</TD><TD className="text-right tabular-nums text-muted-foreground">{l.budget ? amt(n(l.amount - l.budget)) : ''}</TD></>}
        </TR>
      ))}
      <TR className="font-medium"><TD>Total {s.title.toLowerCase()}</TD><TD className="text-right tabular-nums">{amt(n(s.total))}</TD>{compare && <TD className="text-right tabular-nums">{amt(n(s.compareTotal))}</TD>}
        {budget && <><TD className="text-right tabular-nums">{amt(n(s.budgetTotal))}</TD><TD className="text-right tabular-nums">{s.budgetTotal !== null ? amt(n(s.total - s.budgetTotal)) : ''}</TD></>}</TR>
    </>
  )
}

function TotalRow({ label, value, compare, budget, strong }: { label: string; value: number; compare?: number | null; budget?: number | null; strong?: boolean }) {
  return (
    <TR className={cn('font-semibold', strong && 'border-t-2 border-foreground/40 text-base')}>
      <TD>{label}</TD><TD className={cn('text-right tabular-nums', value < 0 && 'text-destructive')}>{amt(value)}</TD>
      {compare !== undefined && <TD className="text-right tabular-nums">{amt(compare)}</TD>}
      {budget !== undefined && <><TD className="text-right tabular-nums">{amt(budget)}</TD><TD className="text-right tabular-nums">{budget !== null ? amt(value - budget) : ''}</TD></>}
    </TR>
  )
}

export function StatementsPage() {
  const [tab, setTab] = useState<'income' | 'balance' | 'cash' | 'departments'>('income')
  return (
    <>
      <PageHeader title="Financial statements" description="Income statement with comparison and budget, balance sheet, cash flow and results by department — straight from the posted ledger." />
      <div className="mb-4 flex flex-wrap gap-1">
        {([['income', 'Income statement'], ['balance', 'Balance sheet'], ['cash', 'Cash flow'], ['departments', 'By department']] as const).map(([k, l]) => (
          <button key={k} onClick={() => setTab(k)} className={cn('rounded-md border px-3 py-1.5 text-sm', tab === k && 'border-primary bg-primary/10 font-medium')}>{l}</button>
        ))}
      </div>
      {tab === 'income' && <IncomeView />}
      {tab === 'balance' && <BalanceView />}
      {tab === 'cash' && <CashView />}
      {tab === 'departments' && <DepartmentsView />}
    </>
  )
}

function IncomeView() {
  const [from, setFrom] = useState(yearStart()); const [to, setTo] = useState(todayIso())
  const [compare, setCompare] = useState(''); const [centre, setCentre] = useState(''); const [budget, setBudget] = useState(false)
  const q = useQuery({ queryKey: ['acc-income', from, to, compare, centre, budget], queryFn: () => get<IncomeStatement>('/api/accounting/statements/income', { from, to, compare: compare || undefined, costCentreId: centre || undefined, budget }) })
  const d = q.data; const c = !!d?.compareFrom; const b = !!d?.hasBudget
  return (
    <>
      <div className="mb-4 flex flex-wrap items-end gap-2">
        <Field label="From"><Input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        <Field label="Compare with"><Select value={compare} onChange={(e) => setCompare(e.target.value)}><option value="">Nothing</option><option value="previous">Previous period</option><option value="year">Same period last year</option></Select></Field>
        <Field label="Cost centre"><CostCentreSelect value={centre} onChange={setCentre} all="Whole business" /></Field>
        <label className="flex items-center gap-2 pb-2 text-sm"><input type="checkbox" checked={budget} onChange={(e) => setBudget(e.target.checked)} /> Budget</label>
        {d && <ExportButtons meta={{ title: 'Income statement', subtitle: `${fmt(from)} to ${fmt(to)}${d.costCentre ? ` · ${d.costCentre}` : ''}` }}
          tables={[table('Income statement', flatten([d.revenue, d.costOfSales, { label: 'Gross profit', amount: d.grossProfit, compare: d.grossProfitCompare, budget: d.grossProfitBudget, bold: true }, d.expenses,
            { label: 'Net profit', amount: d.netProfit, compare: d.netProfitCompare, budget: d.netProfitBudget, bold: true }]), c, b)]} />}
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : d && (
        <>
          <div className="mb-4 grid grid-cols-2 gap-3 md:grid-cols-4">
            <Card className="p-4"><div className="text-xs text-muted-foreground">Revenue</div><div className="text-xl font-semibold tabular-nums">{formatMoney(d.revenue.total)}</div></Card>
            <Card className="p-4"><div className="text-xs text-muted-foreground">Gross profit</div><div className="text-xl font-semibold tabular-nums">{formatMoney(d.grossProfit)}</div><div className="text-xs text-muted-foreground">margin {pct(d.grossMarginPercent)}</div></Card>
            <Card className="p-4"><div className="text-xs text-muted-foreground">Operating expenses</div><div className="text-xl font-semibold tabular-nums">{formatMoney(d.expenses.total)}</div></Card>
            <Card className="p-4"><div className="text-xs text-muted-foreground">Net profit</div><div className={cn('text-xl font-semibold tabular-nums', d.netProfit < 0 && 'text-destructive')}>{signed(d.netProfit)}</div><div className="text-xs text-muted-foreground">margin {pct(d.netMarginPercent)}</div></Card>
          </div>
          <div className="overflow-x-auto">
            <Table>
              <THead><TR><TH>{fmt(d.from)} – {fmt(d.to)}{d.costCentre && ` · ${d.costCentre}`}</TH><TH className="text-right">Amount</TH>{c && <TH className="text-right">{fmt(d.compareFrom!)} – {fmt(d.compareTo!)}</TH>}{b && <><TH className="text-right">Budget</TH><TH className="text-right">Variance</TH></>}</TR></THead>
              <TBody>
                <SectionRows s={d.revenue} compare={c} budget={b} from={from} to={to} />
                <SectionRows s={d.costOfSales} compare={c} budget={b} from={from} to={to} />
                <TotalRow label="Gross profit" value={d.grossProfit} compare={c ? d.grossProfitCompare : undefined} budget={b ? d.grossProfitBudget : undefined} />
                <SectionRows s={d.expenses} compare={c} budget={b} from={from} to={to} />
                <TotalRow label="Net profit" value={d.netProfit} compare={c ? d.netProfitCompare : undefined} budget={b ? d.netProfitBudget : undefined} strong />
              </TBody>
            </Table>
          </div>
        </>
      )}
    </>
  )
}

function BalanceView() {
  const [asOf, setAsOf] = useState(todayIso()); const [cmp, setCmp] = useState('')
  const q = useQuery({ queryKey: ['acc-bs', asOf, cmp], queryFn: () => get<BalanceSheet>('/api/accounting/statements/balance-sheet', { asOf, compareAsOf: cmp || undefined }) })
  const d = q.data; const c = !!d?.compareAsOf
  return (
    <>
      <div className="mb-4 flex flex-wrap items-end gap-2">
        <Field label="As at"><Input type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>
        <Field label="Compare with (as at)"><Input type="date" value={cmp} onChange={(e) => setCmp(e.target.value)} /></Field>
        {d && <ExportButtons meta={{ title: 'Balance sheet', subtitle: `as at ${fmt(asOf)}` }} tables={[table('Balance sheet', flatten([d.nonCurrentAssets, d.currentAssets,
          { label: 'Total assets', amount: d.totalAssets, compare: d.totalAssetsCompare, budget: null, bold: true }, d.liabilities, d.equity,
          { label: 'Total liabilities and equity', amount: d.totalLiabilitiesAndEquity, compare: d.totalLiabilitiesAndEquityCompare, budget: null, bold: true }]), c, false)]} />}
        {d && <span className={cn('ml-auto flex items-center gap-1 pb-2 text-sm', d.balanced ? 'text-success' : 'text-destructive')}>{d.balanced ? <CheckCircle2 className="h-4 w-4" /> : <AlertTriangle className="h-4 w-4" />}{d.balanced ? 'Balances' : 'Does not balance — check suspense and mappings'}</span>}
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : d && (
        <div className="grid gap-5 xl:grid-cols-2">
          <div className="min-w-0 overflow-x-auto">
            <Table>
              <THead><TR><TH>Assets · {fmt(d.asOf)}</TH><TH className="text-right">Amount</TH>{c && <TH className="text-right">{fmt(d.compareAsOf!)}</TH>}</TR></THead>
              <TBody>
                <SectionRows s={d.nonCurrentAssets} compare={c} budget={false} to={asOf} />
                <SectionRows s={d.currentAssets} compare={c} budget={false} to={asOf} />
                <TotalRow label="Total assets" value={d.totalAssets} compare={c ? d.totalAssetsCompare : undefined} strong />
              </TBody>
            </Table>
          </div>
          <div className="min-w-0 overflow-x-auto">
            <Table>
              <THead><TR><TH>Liabilities and equity</TH><TH className="text-right">Amount</TH>{c && <TH className="text-right">{fmt(d.compareAsOf!)}</TH>}</TR></THead>
              <TBody>
                <SectionRows s={d.liabilities} compare={c} budget={false} to={asOf} />
                <SectionRows s={d.equity} compare={c} budget={false} to={asOf} />
                <TotalRow label="Total liabilities and equity" value={d.totalLiabilitiesAndEquity} compare={c ? d.totalLiabilitiesAndEquityCompare : undefined} strong />
              </TBody>
            </Table>
          </div>
        </div>
      )}
    </>
  )
}

function CashView() {
  const [from, setFrom] = useState(yearStart()); const [to, setTo] = useState(todayIso())
  const q = useQuery({ queryKey: ['acc-cf', from, to], queryFn: () => get<CashFlow>('/api/accounting/statements/cash-flow', { from, to }) })
  const d = q.data
  return (
    <>
      <div className="mb-4 flex flex-wrap items-end gap-2">
        <Field label="From"><Input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        {d && <ExportButtons meta={{ title: 'Cash flow statement', subtitle: `${fmt(from)} to ${fmt(to)}` }} tables={[table('Cash flow', flatten([d.operating, d.investing, d.financing,
          { label: 'Net change in cash', amount: d.netChange, compare: null, budget: null, bold: true }, { label: 'Cash at the start', amount: d.openingCash, compare: null, budget: null },
          { label: 'Cash at the end', amount: d.closingCash, compare: null, budget: null, bold: true }]), false, false)]} />}
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : d && (
        <div className="grid gap-5 xl:grid-cols-3">
          <div className="min-w-0 overflow-x-auto xl:col-span-2">
            <Table>
              <THead><TR><TH>Cash flows · {fmt(d.from)} – {fmt(d.to)}</TH><TH className="text-right">Amount</TH></TR></THead>
              <TBody>
                <SectionRows s={d.operating} compare={false} budget={false} />
                <SectionRows s={d.investing} compare={false} budget={false} />
                <SectionRows s={d.financing} compare={false} budget={false} />
                <TotalRow label="Net change in cash" value={d.netChange} />
                <TR><TD>Cash at the start</TD><TD className="text-right tabular-nums">{amt(d.openingCash)}</TD></TR>
                <TotalRow label="Cash at the end" value={d.closingCash} strong />
              </TBody>
            </Table>
          </div>
          <Card className="min-w-0 space-y-2 p-4">
            <h3 className="font-semibold">Cash and bank accounts</h3>
            <Table><THead><TR><TH>Account</TH><TH className="text-right">Start</TH><TH className="text-right">End</TH></TR></THead>
              <TBody>{d.cashAccounts.map((a) => <TR key={a.accountId}><TD className="text-sm">{a.code} {a.name}</TD><TD className="text-right tabular-nums">{amt(a.compare)}</TD><TD className="text-right tabular-nums">{amt(a.amount)}</TD></TR>)}</TBody></Table>
            <p className="text-xs text-muted-foreground">Direct method: each journal's net cash under the heading of where it came from. Net profit for the period was {signed(d.netProfit)}; the difference to cash is credit given and taken, stock, deposits, depreciation and asset purchases.</p>
          </Card>
        </div>
      )}
    </>
  )
}

function DepartmentsView() {
  const [from, setFrom] = useState(yearStart()); const [to, setTo] = useState(todayIso())
  const q = useQuery({ queryKey: ['acc-depts', from, to], queryFn: () => get<Departments>('/api/accounting/statements/departments', { from, to }) })
  const d = q.data
  const t: ReportTable<Departments['rows'][number]> | null = d ? { name: 'By department', rows: d.rows, showTotals: true, columns: [
    { header: 'Cost centre', kind: 'text', value: (r) => `${r.code} ${r.name}` }, { header: 'Revenue', kind: 'money', value: (r) => r.revenue, total: d.revenue },
    { header: 'Cost of sales', kind: 'money', value: (r) => r.costOfSales }, { header: 'Expenses', kind: 'money', value: (r) => r.expenses },
    { header: 'Profit', kind: 'money', value: (r) => r.profit, total: d.profit }, { header: 'Budget', kind: 'money', value: (r) => r.budget }] } : null
  return (
    <>
      <div className="mb-4 flex flex-wrap items-end gap-2">
        <Field label="From"><Input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        {t && <ExportButtons meta={{ title: 'Results by department', subtitle: `${fmt(from)} to ${fmt(to)}` }} tables={[t]} csv={t} />}
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : d && (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Cost centre</TH><TH className="text-right">Revenue</TH><TH className="text-right">Cost of sales</TH><TH className="text-right">Expenses</TH><TH className="text-right">Profit</TH><TH className="text-right">Margin</TH><TH className="text-right">Budget</TH></TR></THead>
            <TBody>
              {d.rows.length === 0 && <EmptyRow colSpan={7}>Nothing posted.</EmptyRow>}
              {d.rows.map((r) => (
                <TR key={r.costCentreId ?? 'none'} className={cn(!r.costCentreId && 'text-muted-foreground')}>
                  <TD><span className="font-mono text-xs">{r.code}</span> {r.name}</TD>
                  <TD className="text-right tabular-nums">{amt(r.revenue)}</TD><TD className="text-right tabular-nums">{amt(r.costOfSales)}</TD><TD className="text-right tabular-nums">{amt(r.expenses)}</TD>
                  <TD className={cn('text-right font-medium tabular-nums', r.profit < 0 && 'text-destructive')}>{amt(r.profit)}</TD><TD className="text-right">{pct(r.marginPercent)}</TD>
                  <TD className="text-right tabular-nums text-muted-foreground">{amt(r.budget)}</TD>
                </TR>
              ))}
              <TotalRow label="Whole business" value={d.profit} strong />
            </TBody>
          </Table>
          <p className="mt-2 text-xs text-muted-foreground">Lines go to the cost centre named on them, else to their outlet's, else to the centre their journal source belongs to (Accounts → Cost centres).</p>
        </div>
      )}
    </>
  )
}

// ================= budgets =================

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']

export function BudgetsPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has)('accounting.budgets.manage')
  const [year, setYear] = useState(new Date().getFullYear()); const [centre, setCentre] = useState('')
  const q = useQuery({ queryKey: ['acc-budget', year, centre], queryFn: () => get<Budget>('/api/accounting/budgets', { year, costCentreId: centre || undefined }) })
  const [edits, setEdits] = useState<Record<string, string[]>>({})
  const [onlyUsed, setOnlyUsed] = useState(true)
  const value = (id: string, m: number, fallback: number) => edits[id]?.[m] ?? (fallback ? String(fallback) : '')
  const setCell = (id: string, m: number, v: string, row: number[]) => setEdits({ ...edits, [id]: (edits[id] ?? row.map((x) => (x ? String(x) : ''))).map((x, i) => (i === m ? v : x)) })
  const save = useMutation({
    mutationFn: () => put<Budget>('/api/accounting/budgets', { year, costCentreId: centre || null, lines: Object.entries(edits).map(([accountId, months]) => ({ accountId, months: months.map((m) => Number(m) || 0) })) }),
    onSuccess: (b) => { qc.setQueryData(['acc-budget', year, centre], b); setEdits({}); toast.success('Budget saved') },
    onError: (e) => toast.error(e.message),
  })
  const seed = useMutation({
    mutationFn: (uplift: number) => post<Budget>('/api/accounting/budgets/seed', { year, costCentreId: centre || null, fromYear: year - 1, upliftPercent: uplift }),
    onSuccess: (b) => { qc.setQueryData(['acc-budget', year, centre], b); setEdits({}); toast.success(`Started from ${year - 1}'s results`) },
    onError: (e) => toast.error(e.message),
  })
  const rows = (q.data?.rows ?? []).filter((r) => !onlyUsed || r.total || r.lastYearActual || edits[r.accountId])
  const total = (type: string) => (q.data?.rows ?? []).filter((r) => r.type === type).reduce((s, r) => s + (edits[r.accountId] ? edits[r.accountId].reduce((a, x) => a + (Number(x) || 0), 0) : r.total), 0)
  return (
    <>
      <PageHeader title="Budgets" description="Monthly budgets for income and expense accounts, for the whole business or a cost centre. They appear as a column on the income statement and the departmental report."
        actions={can && <><Button variant="outline" onClick={() => { const u = prompt(`Start ${year} from ${year - 1}'s actual results, with an uplift of (%)`, '10'); if (u !== null) seed.mutate(Number(u) || 0) }} loading={seed.isPending}><Sparkles /> From last year</Button>
          <Button onClick={() => save.mutate()} disabled={Object.keys(edits).length === 0} loading={save.isPending}>Save</Button></>} />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <Input className="h-9 w-28" type="number" value={year} onChange={(e) => { setYear(Number(e.target.value)); setEdits({}) }} />
        <CostCentreSelect className="h-9 w-64" value={centre} onChange={(v) => { setCentre(v); setEdits({}) }} all="Whole business" />
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={onlyUsed} onChange={(e) => setOnlyUsed(e.target.checked)} /> Only accounts with a budget or last year's activity</label>
        <span className="ml-auto text-sm">Income <b className="tabular-nums">{formatMoney(total('Revenue'))}</b> · costs <b className="tabular-nums">{formatMoney(total('Expense'))}</b> · profit <b className="tabular-nums">{signed(total('Revenue') - total('Expense'))}</b></span>
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <div className="overflow-x-auto rounded-lg border">
          <table className="w-full min-w-[1200px] text-sm">
            <thead className="bg-muted/40 text-xs text-muted-foreground"><tr><th className="p-2 text-left">Account</th>{MONTHS.map((m) => <th key={m} className="p-1 text-right">{m}</th>)}<th className="p-2 text-right">Year</th><th className="p-2 text-right">{year - 1} actual</th></tr></thead>
            <tbody>
              {rows.length === 0 && <tr><td colSpan={15} className="p-4 text-muted-foreground">No accounts to show — untick the filter to budget a new account.</td></tr>}
              {rows.map((r) => {
                const months = edits[r.accountId]?.map((x) => Number(x) || 0) ?? r.months
                return (
                  <tr key={r.accountId} className="border-t">
                    <td className="whitespace-nowrap p-2"><span className="font-mono text-xs text-muted-foreground">{r.code}</span> {r.name}{r.type === 'Revenue' && <Badge variant="success" className="ml-1">income</Badge>}</td>
                    {MONTHS.map((_, m) => <td key={m} className="p-0.5"><input disabled={!can} className="h-8 w-full min-w-[4.5rem] rounded border bg-background px-1 text-right tabular-nums" inputMode="decimal"
                      value={value(r.accountId, m, r.months[m])} onChange={(e) => setCell(r.accountId, m, e.target.value, r.months)} /></td>)}
                    <td className="p-2 text-right font-medium tabular-nums">{formatMoney(months.reduce((a, x) => a + x, 0))}</td>
                    <td className="p-2 text-right tabular-nums text-muted-foreground">{amt(r.lastYearActual)}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </>
  )
}

// ================= cost centres =================

const SOURCES = ['FrontOffice', 'Sales', 'Refund', 'CashSession', 'Stock', 'GRN', 'Bill', 'BillPayment', 'BillVoid', 'DebitNote', 'EventInvoice', 'EventPayment', 'EventExpense', 'EventCancellation',
  'MaintenanceCost', 'Fuel', 'Depreciation', 'AssetAcquisition', 'AssetDisposal', 'VendorStatement', 'VendorSettlement', 'Payroll', 'PayrollPayment', 'StaffLoan', 'PettyCash', 'PettyCashTopUp', 'Bank', 'Loyalty', 'Voucher']

export function CostCentresPage() {
  const can = useSession((s) => s.has)('accounting.chart.manage')
  const q = useCostCentres(); const outlets = useOutlets()
  const [edit, setEdit] = useState<CostCentre | 'new' | null>(null)
  return (
    <>
      <PageHeader title="Cost centres" description="Departments for management accounts. A journal line belongs to the cost centre named on it, else to its outlet's, else to the centre of its journal source."
        actions={can && <Button onClick={() => setEdit('new')}><Plus /> Cost centre</Button>} />
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>Cost centre</TH><TH>Outlet</TH><TH>Journal sources</TH><TH /></TR></THead>
          <TBody>
            {(q.data ?? []).length === 0 && <EmptyRow colSpan={4}>None yet.</EmptyRow>}
            {(q.data ?? []).map((c) => (
              <TR key={c.id} className={cn(!c.isActive && 'opacity-50')}>
                <TD><span className="font-mono text-xs">{c.code}</span> <span className="font-medium">{c.name}</span>{c.notes && <div className="text-xs text-muted-foreground">{c.notes}</div>}</TD>
                <TD className="text-sm">{outlets.data?.find((o) => o.id === c.outletId)?.name ?? '—'}</TD>
                <TD><div className="flex flex-wrap gap-1">{c.sources.map((s) => <Badge key={s} variant="outline">{s}</Badge>)}</div></TD>
                <TD className="text-right">{can && <Button size="sm" variant="ghost" onClick={() => setEdit(c)}>Edit</Button>}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {edit && <CentreDialog c={edit === 'new' ? null : edit} taken={(q.data ?? []).filter((x) => x.id !== (edit === 'new' ? '' : edit.id)).flatMap((x) => x.sources)} onClose={() => setEdit(null)} />}
    </>
  )
}

function CentreDialog({ c, taken, onClose }: { c: CostCentre | null; taken: string[]; onClose: () => void }) {
  const qc = useQueryClient(); const outlets = useOutlets()
  const [f, setF] = useState({ code: c?.code ?? '', name: c?.name ?? '', outletId: c?.outletId ?? '', sources: c?.sources ?? [] as string[], active: c?.isActive ?? true, notes: c?.notes ?? '' })
  const save = useMutation({
    mutationFn: () => { const body = { code: f.code, name: f.name, outletId: f.outletId || null, sources: f.sources, isActive: f.active, notes: f.notes || null }; return c ? put(`/api/accounting/cost-centres/${c.id}`, body) : post('/api/accounting/cost-centres', body) },
    onSuccess: () => { toast.success('Cost centre saved'); qc.invalidateQueries({ queryKey: ['acc-centres'] }); onClose() }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={c ? `${c.code} · ${c.name}` : 'New cost centre'}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Code"><Input placeholder="Automatic" value={f.code} onChange={(e) => setF({ ...f, code: e.target.value.toUpperCase() })} maxLength={16} /></Field>
            <Field label="Name" className="sm:col-span-2"><Input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} required /></Field>
          </div>
          <Field label="Outlet (its sales and stock lines)"><Select value={f.outletId} onChange={(e) => setF({ ...f, outletId: e.target.value })}><option value="">None</option>{(outlets.data ?? []).map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}</Select></Field>
          <Field label="Journal sources">
            <div className="flex flex-wrap gap-1">{SOURCES.map((s) => {
              const on = f.sources.includes(s); const busy = !on && taken.includes(s)
              return <button type="button" key={s} disabled={busy} title={busy ? 'Used by another cost centre' : ''} onClick={() => setF({ ...f, sources: on ? f.sources.filter((x) => x !== s) : [...f.sources, s] })}
                className={cn('rounded-full border px-2 py-0.5 text-xs', on && 'border-primary bg-primary/10 font-medium', busy && 'opacity-30')}>{s}</button>
            })}</div>
          </Field>
          <Field label="Notes"><Textarea rows={2} value={f.notes} onChange={(e) => setF({ ...f, notes: e.target.value })} /></Field>
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.active} onChange={(e) => setF({ ...f, active: e.target.checked })} /> Active</label>
          <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ================= year end =================

export function YearEndPage() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['acc-years'], queryFn: () => get<YearStatus[]>('/api/accounting/year-end') })
  const done = () => { ['acc-years', 'acc-periods', 'acc-tb', 'acc-bs', 'acc-income'].forEach((k) => qc.invalidateQueries({ queryKey: [k] })) }
  const close = useMutation({ mutationFn: (y: number) => post<YearStatus>(`/api/accounting/year-end/${y}/close`), onSuccess: (y) => { toast.success(`${y.year} closed: ${signed(y.netProfit)} to retained earnings`); done() }, onError: (e) => toast.error(e.message) })
  const reopen = useMutation({ mutationFn: ({ y, reason }: { y: number; reason: string }) => post<YearStatus>(`/api/accounting/year-end/${y}/reopen`, { reason }), onSuccess: (y) => { toast.success(`${y.year} reopened (December unlocked)`); done() }, onError: (e) => toast.error(e.message) })
  return (
    <>
      <PageHeader title="Year end" description="Closing a year moves its income and expenses into retained earnings (a closing journal dated 31 December, per branch) and locks its twelve months. Reopening reverses the closing journal and unlocks December." />
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>Year</TH><TH className="text-right">Revenue</TH><TH className="text-right">Expenses</TH><TH className="text-right">Net profit</TH><TH>Months locked</TH><TH>Status</TH><TH /></TR></THead>
          <TBody>
            {q.data!.map((y) => (
              <TR key={y.year}>
                <TD className="font-medium">{y.year}</TD>
                <TD className="text-right tabular-nums">{formatMoney(y.revenue)}</TD><TD className="text-right tabular-nums">{formatMoney(y.expenses)}</TD>
                <TD className={cn('text-right font-medium tabular-nums', y.netProfit < 0 && 'text-destructive')}>{signed(y.netProfit)}</TD>
                <TD>{y.lockedMonths}/12{y.drafts > 0 && <span className="ml-2 text-xs text-destructive">{y.drafts} drafts</span>}</TD>
                <TD>{y.closed ? <Badge variant="success"><Lock className="mr-1 h-3 w-3" />Closed {y.closedByName && `by ${y.closedByName}`}</Badge> : <span className="text-sm text-muted-foreground">{y.blocker ?? 'Open — ready to close'}</span>}
                  {y.history.filter((h) => h.status === 'Reopened').slice(0, 1).map((h) => <div key={h.id} className="text-xs text-muted-foreground">Reopened by {h.reopenedByName}: {h.reopenReason}</div>)}</TD>
                <TD className="whitespace-nowrap text-right">
                  {y.canClose && <Button size="sm" onClick={() => { if (confirm(`Close ${y.year}? Its months will be locked and ${signed(y.netProfit)} moved to retained earnings.`)) close.mutate(y.year) }} loading={close.isPending}><Lock /> Close year</Button>}
                  {y.closed && <Button size="sm" variant="ghost" onClick={() => { const reason = prompt(`Why reopen ${y.year}?`); if (reason?.trim()) reopen.mutate({ y: y.year, reason: reason.trim() }) }}><Undo2 /> Reopen</Button>}
                </TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      <p className="mt-3 text-sm text-muted-foreground">Before closing: run the automatic journals, reconcile the bank, post depreciation for December and lock the months. Years close in order.</p>
    </>
  )
}
