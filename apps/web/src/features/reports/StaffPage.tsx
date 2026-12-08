import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import type { ReportTable } from '@/lib/export'
import { Loading, ErrorBox, PageHeader } from '@/components/ui/page'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { ExportButtons, FilterBar, Kpi, periodLabel, qty, useReportFilters } from './shared'

interface StaffRow { userId?: string | null; name: string; bills: number; items: number; netSales: number; averageBill: number; comps: number; compValue: number; voidedLines: number; voidedValue: number; tips: number; wastageEntries: number; wastageValue: number }
interface KitchenRow { station: string; tickets: number; items: number; avgStartMinutes: number; avgReadyMinutes: number; maxReadyMinutes: number; late: number }

const mins = (v: number) => (v > 0 ? `${v.toFixed(1)} min` : '—')

/** Sales, comps, voids, tips and wastage per member of staff — who sells, who gives away, who loses stock. */
export function StaffReportPage() {
  const { from, to, outletId } = useReportFilters()
  const q = useQuery({ queryKey: ['report-staff', from, to, outletId], queryFn: () => get<StaffRow[]>('/api/reports/sales/staff', { from, to, outletId: outletId || undefined }) })
  const rows = q.data ?? []
  const sum = (f: (r: StaffRow) => number) => rows.reduce((s, r) => s + f(r), 0)
  const table: ReportTable<StaffRow> = {
    name: 'Staff performance', rows, showTotals: true,
    columns: [
      { header: 'Staff', kind: 'text', value: (r) => r.name },
      { header: 'Bills', kind: 'int', value: (r) => r.bills, total: sum((r) => r.bills) },
      { header: 'Items', kind: 'qty', value: (r) => r.items, total: sum((r) => r.items) },
      { header: 'Net sales', kind: 'money', value: (r) => r.netSales, total: sum((r) => r.netSales) },
      { header: 'Average bill', kind: 'money', value: (r) => r.averageBill },
      { header: 'Comps', kind: 'int', value: (r) => r.comps, total: sum((r) => r.comps) },
      { header: 'Comp value', kind: 'money', value: (r) => r.compValue, total: sum((r) => r.compValue) },
      { header: 'Voided lines', kind: 'int', value: (r) => r.voidedLines, total: sum((r) => r.voidedLines) },
      { header: 'Voided value', kind: 'money', value: (r) => r.voidedValue, total: sum((r) => r.voidedValue) },
      { header: 'Tips', kind: 'money', value: (r) => r.tips, total: sum((r) => r.tips) },
      { header: 'Wastage entries', kind: 'int', value: (r) => r.wastageEntries, total: sum((r) => r.wastageEntries) },
      { header: 'Wastage value', kind: 'money', value: (r) => r.wastageValue, total: sum((r) => r.wastageValue) },
    ],
  }
  return (
    <>
      <PageHeader title="Staff performance" description="Bills are credited to the waiter on the bill, or the cashier when there is none. Comps count against whoever approved them." />
      <FilterBar><ExportButtons meta={{ title: 'Staff performance', subtitle: periodLabel(from, to) }} tables={[table]} csv={table} /></FilterBar>
      {q.isLoading && <Loading />}
      {q.error && <ErrorBox error={q.error} />}
      {q.data && (
        <>
          <div className="mt-4 grid grid-cols-2 gap-3 md:grid-cols-4">
            <Kpi label="Net sales" value={formatMoney(sum((r) => r.netSales))} hint={`${sum((r) => r.bills)} bills`} />
            <Kpi label="On the house" value={formatMoney(sum((r) => r.compValue))} hint={`${sum((r) => r.comps)} comp${sum((r) => r.comps) === 1 ? '' : 's'}`} tone={sum((r) => r.comps) > 0 ? 'bad' : undefined} />
            <Kpi label="Voided" value={formatMoney(sum((r) => r.voidedValue))} hint={`${sum((r) => r.voidedLines)} line${sum((r) => r.voidedLines) === 1 ? '' : 's'}`} tone={sum((r) => r.voidedLines) > 0 ? 'bad' : undefined} />
            <Kpi label="Wastage" value={formatMoney(sum((r) => r.wastageValue))} hint={`${sum((r) => r.wastageEntries)} entries`} />
          </div>
          <div className="mt-4 overflow-x-auto">
            <Table>
              <THead><TR><TH>Staff</TH><TH className="text-right">Bills</TH><TH className="text-right">Items</TH><TH className="text-right">Net sales</TH><TH className="text-right">Avg bill</TH><TH className="text-right">Comps</TH><TH className="text-right">Voids</TH><TH className="text-right">Tips</TH><TH className="text-right">Wastage</TH></TR></THead>
              <TBody>
                {rows.length === 0 && <EmptyRow colSpan={9}>No sales in this period.</EmptyRow>}
                {rows.map((r) => (
                  <TR key={r.userId ?? r.name}>
                    <TD className="font-medium">{r.name}</TD>
                    <TD className="text-right">{r.bills}</TD>
                    <TD className="text-right">{qty(r.items)}</TD>
                    <TD className="text-right tabular-nums">{formatMoney(r.netSales)}</TD>
                    <TD className="text-right tabular-nums">{formatMoney(r.averageBill)}</TD>
                    <TD className="text-right tabular-nums">{r.comps ? `${r.comps} · ${formatMoney(r.compValue)}` : '—'}</TD>
                    <TD className="text-right tabular-nums">{r.voidedLines ? `${r.voidedLines} · ${formatMoney(r.voidedValue)}` : '—'}</TD>
                    <TD className="text-right tabular-nums">{r.tips ? formatMoney(r.tips) : '—'}</TD>
                    <TD className="text-right tabular-nums">{r.wastageEntries ? `${r.wastageEntries} · ${formatMoney(r.wastageValue)}` : '—'}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          </div>
        </>
      )}
    </>
  )
}

/** Ticket times per station: how long until the cook starts, until it is ready, and how many ran late. */
export function KitchenReportPage() {
  const { from, to, outletId } = useReportFilters()
  const q = useQuery({ queryKey: ['report-kitchen', from, to, outletId], queryFn: () => get<KitchenRow[]>('/api/reports/sales/kitchen', { from, to, outletId: outletId || undefined }) })
  const rows = q.data ?? []
  const table: ReportTable<KitchenRow> = {
    name: 'Kitchen times', rows, showTotals: false,
    columns: [
      { header: 'Station', kind: 'text', value: (r) => r.station },
      { header: 'Tickets', kind: 'int', value: (r) => r.tickets },
      { header: 'Items', kind: 'int', value: (r) => r.items },
      { header: 'Avg to start (min)', kind: 'qty', value: (r) => r.avgStartMinutes },
      { header: 'Avg to ready (min)', kind: 'qty', value: (r) => r.avgReadyMinutes },
      { header: 'Slowest (min)', kind: 'qty', value: (r) => r.maxReadyMinutes },
      { header: 'Late', kind: 'int', value: (r) => r.late },
    ],
  }
  return (
    <>
      <PageHeader title="Kitchen times" description="Measured from the moment a ticket reaches the kitchen or bar screen. Late means over the kitchen.late_minutes setting (default 20)." />
      <FilterBar><ExportButtons meta={{ title: 'Kitchen times', subtitle: periodLabel(from, to) }} tables={[table]} csv={table} /></FilterBar>
      {q.isLoading && <Loading />}
      {q.error && <ErrorBox error={q.error} />}
      {q.data && (
        <div className="mt-4 overflow-x-auto">
          <Table>
            <THead><TR><TH>Station</TH><TH className="text-right">Tickets</TH><TH className="text-right">Items</TH><TH className="text-right">Avg to start</TH><TH className="text-right">Avg to ready</TH><TH className="text-right">Slowest</TH><TH className="text-right">Late</TH></TR></THead>
            <TBody>
              {rows.length === 0 && <EmptyRow colSpan={7}>No tickets in this period.</EmptyRow>}
              {rows.map((r) => (
                <TR key={r.station}>
                  <TD className="font-medium capitalize">{r.station}</TD>
                  <TD className="text-right">{r.tickets}</TD>
                  <TD className="text-right">{r.items}</TD>
                  <TD className="text-right tabular-nums">{mins(r.avgStartMinutes)}</TD>
                  <TD className="text-right tabular-nums">{mins(r.avgReadyMinutes)}</TD>
                  <TD className="text-right tabular-nums">{mins(r.maxReadyMinutes)}</TD>
                  <TD className={`text-right ${r.late > 0 ? 'font-semibold text-destructive' : ''}`}>{r.late}{r.tickets ? ` (${Math.round((r.late / r.tickets) * 100)}%)` : ''}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
    </>
  )
}
