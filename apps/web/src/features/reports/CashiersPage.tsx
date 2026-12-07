import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import type { ReportTable } from '@/lib/export'
import { Loading, ErrorBox, PageHeader } from '@/components/ui/page'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { cn } from '@/lib/utils'
import { ExportButtons, FilterBar, periodLabel, useReportFilters } from './shared'
import type { CashierReport, CashierRow } from './types'

export function CashiersReportPage() {
  const { from, to, outletId } = useReportFilters()
  const q = useQuery({ queryKey: ['report-cashiers', from, to, outletId], queryFn: () => get<CashierReport>('/api/reports/sales/cashiers', { from, to, outletId: outletId || undefined }) })
  const rows = q.data?.rows ?? []
  const sum = (f: (r: CashierRow) => number) => rows.reduce((a, r) => a + f(r), 0)
  const table: ReportTable<CashierRow> = {
    name: 'Cashiers', rows, showTotals: true,
    columns: [
      { header: 'Cashier', kind: 'text', value: (r) => r.name },
      { header: 'Bills', kind: 'int', value: (r) => r.bills, total: sum((r) => r.bills) },
      { header: 'Net sales', kind: 'money', value: (r) => r.netSales, total: sum((r) => r.netSales) },
      { header: 'Total billed', kind: 'money', value: (r) => r.total, total: sum((r) => r.total) },
      { header: 'Average bill', kind: 'money', value: (r) => r.averageBill },
      { header: 'Discounts given', kind: 'money', value: (r) => r.discounts, total: sum((r) => r.discounts) },
      { header: 'Voids', kind: 'int', value: (r) => r.voids, total: sum((r) => r.voids) },
      { header: 'Void value', kind: 'money', value: (r) => r.voidTotal, total: sum((r) => r.voidTotal) },
      { header: 'Refunds', kind: 'int', value: (r) => r.refunds, total: sum((r) => r.refunds) },
      { header: 'Refund value', kind: 'money', value: (r) => r.refundTotal, total: sum((r) => r.refundTotal) },
      { header: 'Complimentary', kind: 'money', value: (r) => r.complimentary, total: sum((r) => r.complimentary) },
      { header: 'Drawer sessions', kind: 'int', value: (r) => r.sessions, total: sum((r) => r.sessions) },
      { header: 'Cash variance', kind: 'money', value: (r) => r.cashVariance, total: sum((r) => r.cashVariance) },
    ],
  }
  return (
    <>
      <PageHeader title="Cashiers" description="Sales are credited to whoever took the final payment; voids and refunds to whoever made them; variance from drawer sessions closed in the period." />
      <FilterBar><ExportButtons meta={{ title: 'Cashier report', subtitle: periodLabel(from, to) }} tables={[table]} csv={table} /></FilterBar>
      {q.isLoading && <Loading />}
      {q.error && <ErrorBox error={q.error} />}
      {q.data && (
        <div className="mt-4 overflow-x-auto">
          <Table>
            <THead><TR>{table.columns.map((c, i) => <TH key={c.header} className={cn(i > 0 && 'text-right', 'whitespace-nowrap')}>{c.header}</TH>)}</TR></THead>
            <TBody>
              {rows.map((r) => (
                <TR key={r.userId}>
                  <TD className="font-medium">{r.name}</TD>
                  <TD className="text-right tabular-nums">{r.bills}</TD>
                  <TD className="text-right tabular-nums">{formatMoney(r.netSales)}</TD>
                  <TD className="text-right tabular-nums">{formatMoney(r.total)}</TD>
                  <TD className="text-right tabular-nums">{formatMoney(r.averageBill)}</TD>
                  <TD className="text-right tabular-nums">{r.discounts ? formatMoney(r.discounts) : '—'}</TD>
                  <TD className="text-right tabular-nums">{r.voids || '—'}</TD>
                  <TD className="text-right tabular-nums">{r.voidTotal ? formatMoney(r.voidTotal) : '—'}</TD>
                  <TD className="text-right tabular-nums">{r.refunds || '—'}</TD>
                  <TD className="text-right tabular-nums">{r.refundTotal ? formatMoney(r.refundTotal) : '—'}</TD>
                  <TD className="text-right tabular-nums">{r.complimentary ? formatMoney(r.complimentary) : '—'}</TD>
                  <TD className="text-right tabular-nums">{r.sessions || '—'}</TD>
                  <TD className={cn('text-right tabular-nums', Math.abs(r.cashVariance) > 0.004 && (r.cashVariance < 0 ? 'text-destructive' : 'text-warning'))}>{r.sessions ? `${r.cashVariance > 0 ? '+' : ''}${formatMoney(r.cashVariance)}` : '—'}</TD>
                </TR>
              ))}
              {rows.length === 0 && <EmptyRow colSpan={13}>No activity in this period.</EmptyRow>}
            </TBody>
          </Table>
        </div>
      )}
    </>
  )
}
