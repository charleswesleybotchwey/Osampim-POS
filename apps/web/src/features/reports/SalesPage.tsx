import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import type { ReportTable } from '@/lib/export'
import { Loading, ErrorBox, PageHeader } from '@/components/ui/page'
import { Table, THead, TBody, TR, TH, TD } from '@/components/ui/table'
import { Columns, ExportButtons, FilterBar, Kpi, Panel, ShareBars, periodLabel, useReportFilters } from './shared'
import { METHOD_LABEL, type SalesGroupRow, type SalesSummary } from './types'

const shortDay = (s: string) => new Date(`${s}T00:00:00`).toLocaleDateString('en-GH', { day: 'numeric', month: 'short' })

export function SalesReportPage() {
  const { from, to, outletId } = useReportFilters()
  const q = useQuery({ queryKey: ['report-sales', from, to, outletId], queryFn: () => get<SalesSummary>('/api/reports/sales/summary', { from, to, outletId: outletId || undefined }) })
  const s = q.data
  const meta = { title: 'Sales summary', subtitle: periodLabel(from, to) }

  const summaryRows: { label: string; value: number; kind: 'money' | 'int' }[] = s ? [
    { label: 'Gross sales', value: s.grossSales, kind: 'money' }, { label: 'Discounts', value: s.discounts, kind: 'money' }, { label: 'Net sales (excl. tax & service)', value: s.netSales, kind: 'money' },
    { label: 'Service charge', value: s.serviceCharge, kind: 'money' }, { label: 'Tax', value: s.tax, kind: 'money' }, { label: 'Total billed', value: s.total, kind: 'money' },
    { label: 'Bills', value: s.bills, kind: 'int' }, { label: 'Average bill', value: s.averageBill, kind: 'money' }, { label: 'Covers', value: s.covers, kind: 'int' },
    { label: 'Refunds', value: s.refundTotal, kind: 'money' }, { label: 'Voided bills', value: s.voidTotal, kind: 'money' }, { label: 'Complimentary', value: s.complimentary, kind: 'money' },
    { label: 'Bills captured offline', value: s.offlineBills, kind: 'int' },
  ] : []
  const group = (name: string, rows: SalesGroupRow[]): ReportTable<SalesGroupRow> => ({
    name, rows, showTotals: true,
    columns: [
      { header: name.replace(/^By /, ''), kind: 'text', value: (r) => r.label },
      { header: 'Bills', kind: 'int', value: (r) => r.bills, total: rows.reduce((a, r) => a + r.bills, 0) },
      { header: 'Net sales', kind: 'money', value: (r) => r.netSales, total: rows.reduce((a, r) => a + r.netSales, 0) },
      { header: 'Total', kind: 'money', value: (r) => r.total, total: rows.reduce((a, r) => a + r.total, 0) },
    ],
  })
  const tables: ReportTable<any>[] = s ? [ // eslint-disable-line @typescript-eslint/no-explicit-any
    { name: 'Summary', rows: summaryRows, columns: [{ header: 'Measure', kind: 'text', value: (r: typeof summaryRows[number]) => r.label }, { header: 'Value', kind: 'money', value: (r: typeof summaryRows[number]) => r.value }] },
    { name: 'By day', rows: s.days, showTotals: true, columns: [
      { header: 'Day', kind: 'date', value: (r: SalesSummary['days'][number]) => r.day },
      { header: 'Bills', kind: 'int', value: (r: SalesSummary['days'][number]) => r.bills, total: s.bills },
      { header: 'Net sales', kind: 'money', value: (r: SalesSummary['days'][number]) => r.netSales, total: s.netSales },
      { header: 'Total', kind: 'money', value: (r: SalesSummary['days'][number]) => r.total, total: s.total }] },
    { name: 'Payments', rows: s.payments, showTotals: true, columns: [
      { header: 'Method', kind: 'text', value: (r: SalesSummary['payments'][number]) => METHOD_LABEL[r.method] },
      { header: 'Payments', kind: 'int', value: (r: SalesSummary['payments'][number]) => r.count, total: s.payments.reduce((a, r) => a + r.count, 0) },
      { header: 'Received', kind: 'money', value: (r: SalesSummary['payments'][number]) => r.received, total: s.payments.reduce((a, r) => a + r.received, 0) },
      { header: 'Refunded / reversed', kind: 'money', value: (r: SalesSummary['payments'][number]) => r.returned, total: s.payments.reduce((a, r) => a + r.returned, 0) },
      { header: 'Net', kind: 'money', value: (r: SalesSummary['payments'][number]) => r.net, total: s.payments.reduce((a, r) => a + r.net, 0) }] },
    { name: 'Taxes', rows: s.taxLines, showTotals: true, columns: [
      { header: 'Tax', kind: 'text', value: (r: SalesSummary['taxLines'][number]) => `${r.name} (${r.code})` },
      { header: 'Amount', kind: 'money', value: (r: SalesSummary['taxLines'][number]) => r.amount, total: s.tax }] },
    group('By outlet', s.outlets), group('By order type', s.orderTypes), group('By category', s.categories),
  ] : []

  return (
    <>
      <PageHeader title="Sales" description="Bills count on the day they were paid. Net sales exclude tax and service charge." />
      <FilterBar><ExportButtons meta={meta} tables={tables} csv={tables[1]} summary={s ? [
        { label: 'Net sales', value: formatMoney(s.netSales) }, { label: 'Total billed', value: formatMoney(s.total) }, { label: 'Bills', value: String(s.bills) }, { label: 'Average bill', value: formatMoney(s.averageBill) },
      ] : undefined} /></FilterBar>
      {q.isLoading && <Loading />}
      {q.error && <ErrorBox error={q.error} />}
      {s && (
        <div className="mt-4 space-y-4">
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Kpi label="Net sales" value={formatMoney(s.netSales)} hint={`Gross ${formatMoney(s.grossSales)} · discounts ${formatMoney(s.discounts)}`} />
            <Kpi label="Total billed" value={formatMoney(s.total)} hint={`Tax ${formatMoney(s.tax)} · service ${formatMoney(s.serviceCharge)}`} />
            <Kpi label="Bills" value={String(s.bills)} hint={`Average ${formatMoney(s.averageBill)}${s.covers ? ` · ${s.covers} covers` : ''}`} />
            <Kpi label="Refunds, voids & comps" value={formatMoney(s.refundTotal + s.voidTotal + s.complimentary)} tone={s.refundTotal + s.voidTotal > 0 ? 'bad' : undefined}
              hint={`${s.refunds} refund${s.refunds === 1 ? '' : 's'} ${formatMoney(s.refundTotal)} · ${s.voids} void${s.voids === 1 ? '' : 's'} ${formatMoney(s.voidTotal)} · comp ${formatMoney(s.complimentary)}`} />
          </div>
          {s.offlineBills > 0 && <p className="text-sm text-muted-foreground">{s.offlineBills} bill{s.offlineBills === 1 ? ' was' : 's were'} captured offline and dated when they were paid.</p>}

          <div className="grid gap-4 lg:grid-cols-2">
            <Panel title={s.days.length > 1 ? 'Net sales by day' : 'Bills by hour'}>
              {s.days.length > 1
                ? <Columns points={s.days.map((d) => ({ label: shortDay(d.day), value: d.netSales, title: `${shortDay(d.day)} · ${d.bills} bills` }))} />
                : <Columns points={s.hours.map((h) => ({ label: `${h.hour}`, value: h.total, title: `${h.hour}:00–${h.hour}:59 · ${h.bills} bills` }))} />}
            </Panel>
            <Panel title="Busy hours"><Columns points={s.hours.map((h) => ({ label: `${h.hour}`, value: h.bills, title: `${h.hour}:00–${h.hour}:59 · ${formatMoney(h.total)}` }))} format={(v) => `${v} bills`} /></Panel>
          </div>

          <div className="grid gap-4 lg:grid-cols-3">
            <Panel title="By outlet"><ShareBars rows={s.outlets.map((o) => ({ label: o.label, value: o.netSales, extra: `${o.bills} bills` }))} /></Panel>
            <Panel title="By category"><ShareBars rows={s.categories.slice(0, 10).map((o) => ({ label: o.label, value: o.netSales }))} /></Panel>
            <Panel title="By order type"><ShareBars rows={s.orderTypes.map((o) => ({ label: o.label, value: o.netSales, extra: `${o.bills} bills` }))} /></Panel>
          </div>

          <div className="grid gap-4 lg:grid-cols-3">
            <Panel title="Takings by payment method" className="lg:col-span-2">
              <Table>
                <THead><TR><TH>Method</TH><TH className="text-right">Count</TH><TH className="text-right">Received</TH><TH className="text-right">Refunded / reversed</TH><TH className="text-right">Net</TH></TR></THead>
                <TBody>
                  {s.payments.map((p) => <TR key={p.method}><TD>{METHOD_LABEL[p.method]}</TD><TD className="text-right tabular-nums">{p.count}</TD><TD className="text-right tabular-nums">{formatMoney(p.received)}</TD><TD className="text-right tabular-nums">{p.returned ? formatMoney(p.returned) : '—'}</TD><TD className="text-right font-medium tabular-nums">{formatMoney(p.net)}</TD></TR>)}
                  {s.payments.length === 0 && <TR><TD colSpan={5} className="text-muted-foreground">No payments in this period.</TD></TR>}
                </TBody>
              </Table>
            </Panel>
            <Panel title="Taxes collected">
              <Table>
                <THead><TR><TH>Tax</TH><TH className="text-right">Amount</TH></TR></THead>
                <TBody>
                  {s.taxLines.map((t) => <TR key={t.code}><TD>{t.name} <span className="text-muted-foreground">({t.code})</span></TD><TD className="text-right tabular-nums">{formatMoney(t.amount)}</TD></TR>)}
                  <TR><TD className="font-medium">Total</TD><TD className="text-right font-medium tabular-nums">{formatMoney(s.tax)}</TD></TR>
                </TBody>
              </Table>
            </Panel>
          </div>
        </div>
      )}
    </>
  )
}
