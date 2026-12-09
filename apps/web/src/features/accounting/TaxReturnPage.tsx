import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import type { ReportTable } from '@/lib/export'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card, CardContent } from '@/components/ui/card'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { ExportButtons } from '@/features/reports/shared'
import { money } from './shared'

interface TaxLine { accountId: string; code: string; name: string; input: boolean; opening: number; charged: number; cleared: number; closing: number }
interface TaxReturn { year: number; month: number; from: string; to: string; revenue: number; output: TaxLine[]; input: TaxLine[]; outputCharged: number; inputClaimable: number; netOwed: number }

const lastMonth = () => { const d = new Date(); d.setDate(1); d.setMonth(d.getMonth() - 1); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}` }

/** Sprint 5.6: the month's taxes from the books, laid out for the GRA VAT and levies return and the Tourism Authority levy. */
export function TaxReturnPage() {
  const [ym, setYm] = useState(lastMonth())
  const [year, month] = ym.split('-').map(Number)
  const q = useQuery({ queryKey: ['acc-tax-return', ym], enabled: !!year && !!month, queryFn: () => get<TaxReturn>('/api/accounting/reports/tax-return', { year, month }) })
  const label = year && month ? new Date(year, month - 1, 1).toLocaleDateString(undefined, { month: 'long', year: 'numeric' }) : ''
  const d = q.data
  const cols = (first: string, up: string, down: string): ReportTable<TaxLine>['columns'] => [
    { header: 'Code', kind: 'text', value: (r) => r.code }, { header: first, kind: 'text', value: (r) => r.name },
    { header: 'At start of month', kind: 'money', value: (r) => r.opening }, { header: up, kind: 'money', value: (r) => r.charged },
    { header: down, kind: 'money', value: (r) => r.cleared }, { header: 'At end of month', kind: 'money', value: (r) => r.closing }]
  const tables: ReportTable<TaxLine>[] = d ? [
    { name: 'Taxes charged', rows: d.output, columns: cols('Tax or levy', 'Charged in the month', 'Paid over or reversed') },
    { name: 'Taxes to claim', rows: d.input, columns: cols('Input tax', 'Paid on purchases', 'Claimed or reversed') }] : []
  const section = (title: string, rows: TaxLine[], up: string, down: string, empty: string) => (
    <div className="mb-6 overflow-x-auto">
      <h2 className="mb-2 text-lg font-semibold">{title}</h2>
      <Table>
        <THead><TR><TH>Code</TH><TH>Account</TH><TH className="text-right">At start of month</TH><TH className="text-right">{up}</TH><TH className="text-right">{down}</TH><TH className="text-right">At end of month</TH></TR></THead>
        <TBody>
          {rows.length === 0 && <EmptyRow colSpan={6}>{empty}</EmptyRow>}
          {rows.map((r) => (
            <TR key={r.accountId}><TD className="font-mono text-xs">{r.code}</TD><TD>{r.name}</TD><TD className="text-right tabular-nums">{money(r.opening)}</TD>
              <TD className="text-right font-medium tabular-nums">{money(r.charged)}</TD><TD className="text-right tabular-nums">{money(r.cleared)}</TD><TD className="text-right tabular-nums">{money(r.closing)}</TD></TR>
          ))}
        </TBody>
      </Table>
    </div>
  )
  return (
    <>
      <PageHeader title="Tax return" description="The month's VAT and levies as the books have them, to copy onto the GRA return and the Tourism Authority levy form. Payroll taxes (PAYE and SSNIT) are exported from People → Payroll." />
      <div className="mb-4 flex flex-wrap items-end gap-2">
        <Field label="Month"><Input type="month" value={ym} onChange={(e) => setYm(e.target.value)} /></Field>
        {d && <ExportButtons meta={{ title: 'Tax return worksheet', subtitle: label }} tables={tables} csv={tables[0]} />}
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : d && (
        <>
          <div className="mb-6 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            {([['Sales and other income', d.revenue, 'Before taxes, from the income accounts'], ['Taxes charged', d.outputCharged, 'VAT and levies on sales this month'],
              ['Taxes to claim', d.inputClaimable, 'Paid on purchases this month'], ['Owed at month end', d.netOwed, 'All tax accounts, less what can be claimed']] as const).map(([t, v, hint]) => (
              <Card key={t}><CardContent className="p-4"><div className="text-sm text-muted-foreground">{t}</div><div className="mt-1 text-2xl font-bold tabular-nums">{formatMoney(v)}</div><div className="mt-1 text-xs text-muted-foreground">{hint}</div></CardContent></Card>
            ))}
          </div>
          {section('Taxes charged to customers', d.output, 'Charged in the month', 'Paid over or reversed', 'No tax was charged or owed in this month.')}
          {section('Taxes paid on purchases', d.input, 'Paid on purchases', 'Claimed or reversed', 'No input tax in this month.')}
          <p className="max-w-3xl text-sm text-muted-foreground">Figures come from posted journals dated in {label}. Run the night audit and Accounts → Journals → Post from operations for the last days of the month first, so the whole month is in.</p>
        </>
      )}
    </>
  )
}
