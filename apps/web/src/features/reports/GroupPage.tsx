import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import type { ReportTable } from '@/lib/export'
import { Loading, ErrorBox, PageHeader } from '@/components/ui/page'
import { Table, THead, TBody, TR, TH, TD } from '@/components/ui/table'
import { Columns, ExportButtons, FilterBar, Kpi, Panel, periodLabel, useReportFilters } from './shared'

type M = Record<string, number>
interface GroupReport {
  from: string; to: string; currencies: string[]
  branches: { branchId: string; code: string; name: string; currency: string; metrics: M }[]
  totals: M
  days: { date: string; totals: M; takingsByBranch: Record<string, number> }[]
  breakdowns: { key: string; branch: string; label: string; value: number }[]
}
const v = (m: M, k: string) => m[k] ?? 0
const shortDay = (s: string) => new Date(`${s}T00:00:00`).toLocaleDateString('en-GH', { day: 'numeric', month: 'short' })
type Row = GroupReport['branches'][number]

/** Sprint 5.1 — every branch on this server side by side, with group totals. */
export function GroupReportPage() {
  const { from, to } = useReportFilters()
  const q = useQuery({ queryKey: ['report-group', from, to], queryFn: () => get<GroupReport>('/api/reports/group', { from, to }) })
  const r = q.data
  const t = r?.totals ?? {}
  const rooms = (r?.branches ?? []).some((b) => v(b.metrics, 'rooms.available') > 0)
  const cols: ReportTable<Row>['columns'] = [
    { header: 'Branch', kind: 'text', value: (b) => b.name, total: 'All branches' },
    { header: 'Takings', kind: 'money', value: (b) => v(b.metrics, 'revenue.total'), total: v(t, 'revenue.total') },
    { header: 'Outlet sales', kind: 'money', value: (b) => v(b.metrics, 'sales.total'), total: v(t, 'sales.total') },
    { header: 'Bills', kind: 'int', value: (b) => v(b.metrics, 'sales.bills'), total: v(t, 'sales.bills') },
    { header: 'Average bill', kind: 'money', value: (b) => v(b.metrics, 'sales.average_bill'), total: v(t, 'sales.average_bill') },
    ...(rooms ? [
      { header: 'Room revenue', kind: 'money' as const, value: (b: Row) => v(b.metrics, 'rooms.revenue'), total: v(t, 'rooms.revenue') },
      { header: 'Occupancy', kind: 'pct' as const, value: (b: Row) => v(b.metrics, 'rooms.occupancy') / 100, total: v(t, 'rooms.occupancy') / 100 },
      { header: 'ADR', kind: 'money' as const, value: (b: Row) => v(b.metrics, 'rooms.adr'), total: v(t, 'rooms.adr') },
      { header: 'RevPAR', kind: 'money' as const, value: (b: Row) => v(b.metrics, 'rooms.revpar'), total: v(t, 'rooms.revpar') },
    ] : []),
    ...(v(t, 'events.received') ? [{ header: 'Events', kind: 'money' as const, value: (b: Row) => v(b.metrics, 'events.received'), total: v(t, 'events.received') }] : []),
    ...(v(t, 'memberships.received') ? [{ header: 'Memberships', kind: 'money' as const, value: (b: Row) => v(b.metrics, 'memberships.received'), total: v(t, 'memberships.received') }] : []),
    { header: 'Refunds', kind: 'money', value: (b) => v(b.metrics, 'sales.refunds'), total: v(t, 'sales.refunds') },
    { header: 'Voids', kind: 'money', value: (b) => v(b.metrics, 'sales.void_total'), total: v(t, 'sales.void_total') },
    { header: 'Till variance', kind: 'money', value: (b) => v(b.metrics, 'cash.variance'), total: v(t, 'cash.variance') },
  ]
  const table: ReportTable<Row> = { name: 'By branch', rows: r?.branches ?? [], showTotals: true, columns: cols }
  const outlets = (r?.breakdowns ?? []).filter((b) => b.key === 'sales.outlet')
  const outletTable: ReportTable<GroupReport['breakdowns'][number]> = {
    name: 'By outlet', rows: outlets, showTotals: true,
    columns: [{ header: 'Branch', kind: 'text', value: (x) => x.branch }, { header: 'Outlet', kind: 'text', value: (x) => x.label }, { header: 'Sales', kind: 'money', value: (x) => x.value, total: outlets.reduce((a, x) => a + x.value, 0) }],
  }
  return (
    <>
      <PageHeader title="All branches" description="Each branch side by side for the period, with group totals. The same figures the owners' cloud hub receives." />
      <FilterBar outlet={false}>
        <ExportButtons meta={{ title: 'Group report', subtitle: periodLabel(from, to) }} tables={[table, outletTable]} csv={table} />
      </FilterBar>
      {q.isLoading ? <div className="mt-4"><Loading /></div> : q.error ? <div className="mt-4"><ErrorBox error={q.error} /></div> : r && (
        <div className="mt-4 space-y-4">
          {r.currencies.length > 1 && <p className="text-sm text-destructive">Branches use different currencies ({r.currencies.join(', ')}); totals add them as they are.</p>}
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Kpi label="Takings" value={formatMoney(v(t, 'revenue.total'))} hint={`${r.branches.length} branch${r.branches.length === 1 ? '' : 'es'}`} />
            <Kpi label="Outlet sales" value={formatMoney(v(t, 'sales.total'))} hint={`${v(t, 'sales.bills')} bills`} />
            {rooms ? <Kpi label="Occupancy" value={`${v(t, 'rooms.occupancy').toFixed(1)}%`} hint={`ADR ${formatMoney(v(t, 'rooms.adr'))}, RevPAR ${formatMoney(v(t, 'rooms.revpar'))}`} />
              : <Kpi label="Refunds" value={formatMoney(v(t, 'sales.refunds'))} />}
            <Kpi label="Till variance" value={formatMoney(v(t, 'cash.variance'))} tone={v(t, 'cash.variance') < 0 ? 'bad' : undefined} />
          </div>
          <Panel title="Takings by day, all branches">
            <Columns points={r.days.map((d) => ({ label: shortDay(d.date), value: v(d.totals, 'revenue.total'), title: r.branches.map((b) => `${b.name}: ${formatMoney(d.takingsByBranch[b.branchId] ?? 0)}`).join('\n') }))} />
          </Panel>
          <div className="overflow-x-auto">
            <Table>
              <THead><TR>{cols.map((c) => <TH key={c.header} className={c.kind === 'text' ? undefined : 'text-right'}>{c.header}</TH>)}</TR></THead>
              <TBody>
                {r.branches.map((b) => (
                  <TR key={b.branchId}>{cols.map((c) => <TD key={c.header} className={c.kind === 'text' ? 'font-medium' : 'text-right tabular-nums'}>{fmt(c.value(b), c.kind)}</TD>)}</TR>
                ))}
                <TR className="font-semibold">{cols.map((c) => <TD key={c.header} className={c.kind === 'text' ? undefined : 'text-right tabular-nums'}>{typeof c.total === 'number' ? fmt(c.total, c.kind) : c.total}</TD>)}</TR>
              </TBody>
            </Table>
          </div>
          {outlets.length > 0 && (
            <Panel title="Outlet sales by branch">
              <Table><TBody>{outlets.map((x, i) => <TR key={i}><TD className="text-muted-foreground">{x.branch}</TD><TD>{x.label}</TD><TD className="text-right tabular-nums">{formatMoney(x.value)}</TD></TR>)}</TBody></Table>
            </Panel>
          )}
        </div>
      )}
    </>
  )
}

function fmt(x: string | number | null, kind: string) {
  if (x === null) return ''
  if (typeof x === 'string') return x
  return kind === 'money' ? formatMoney(x) : kind === 'pct' ? `${(x * 100).toFixed(1)}%` : x.toLocaleString('en-GH')
}
