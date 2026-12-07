import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import type { ReportColumn, ReportTable } from '@/lib/export'
import { useSession } from '@/stores/session'
import { Loading, ErrorBox, PageHeader } from '@/components/ui/page'
import { Input, Select } from '@/components/ui/input'
import { Switch } from '@/components/ui/switch'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { cn } from '@/lib/utils'
import type { Location } from '@/features/inventory/types'
import { ExportButtons, FilterBar, Kpi, Panel, ShareBars, periodLabel, qty, useReportFilters } from './shared'
import type { QtyValue, StockMovementRow, StockMovementSummary, Valuation, ValuationItem } from './types'

function useLocations() {
  const can = useSession((s) => s.has('inventory.view'))
  return useQuery({ queryKey: ['locations'], enabled: can, queryFn: () => get<Location[]>('/api/inventory/locations'), staleTime: 5 * 60_000 })
}

export function StockValueReportPage() {
  const { locationId, set } = useReportFilters()
  const locations = useLocations()
  const [group, setGroup] = useState('')
  const [search, setSearch] = useState('')
  const q = useQuery({ queryKey: ['valuation', locationId], queryFn: () => get<Valuation>('/api/inventory/valuation', { locationId: locationId || undefined }) })
  const groups = useMemo(() => [...new Set((q.data?.items ?? []).map((i) => i.group ?? 'Ungrouped'))].sort(), [q.data])
  const rows = useMemo(() => {
    const s = search.trim().toLowerCase()
    return (q.data?.items ?? []).filter((i) => (!group || (i.group ?? 'Ungrouped') === group) && (!s || i.name.toLowerCase().includes(s) || i.sku.toLowerCase().includes(s)))
      .sort((a, b) => b.value - a.value)
  }, [q.data, group, search])
  const byGroup = useMemo(() => {
    const m = new Map<string, number>()
    for (const i of q.data?.items ?? []) m.set(i.group ?? 'Ungrouped', (m.get(i.group ?? 'Ungrouped') ?? 0) + i.value)
    return [...m.entries()].map(([label, value]) => ({ label, value })).sort((a, b) => b.value - a.value)
  }, [q.data])
  const negative = rows.filter((r) => r.qty < 0).length

  const table: ReportTable<ValuationItem> = {
    name: 'Stock value', rows, showTotals: true,
    columns: [
      { header: 'Item', kind: 'text', value: (r) => r.name }, { header: 'SKU', kind: 'text', value: (r) => r.sku }, { header: 'Group', kind: 'text', value: (r) => r.group ?? '' },
      { header: 'Location', kind: 'text', value: (r) => r.locationName }, { header: 'Qty', kind: 'qty', value: (r) => r.qty }, { header: 'Unit', kind: 'text', value: (r) => r.baseUnit },
      { header: 'Avg cost', kind: 'money', value: (r) => r.avgCost }, { header: 'Value', kind: 'money', value: (r) => r.value, total: rows.reduce((a, r) => a + r.value, 0) },
    ],
  }
  const today = new Date().toLocaleDateString('en-GH', { day: 'numeric', month: 'short', year: 'numeric' })
  return (
    <>
      <PageHeader title="Stock value" description="Stock on hand now, at weighted average cost (FIFO items at their remaining layer costs)." />
      <div className="flex flex-wrap items-end gap-2 rounded-xl border bg-card p-3">
        <Select className="h-9 w-56" value={locationId} onChange={(e) => set({ location: e.target.value })} aria-label="Location">
          <option value="">All locations</option>
          {locations.data?.map((l) => <option key={l.id} value={l.id}>{l.name}</option>)}
        </Select>
        <Select className="h-9 w-48" value={group} onChange={(e) => setGroup(e.target.value)} aria-label="Group">
          <option value="">All groups</option>
          {groups.map((g) => <option key={g}>{g}</option>)}
        </Select>
        <Input className="h-9 w-56" placeholder="Search item or SKU" value={search} onChange={(e) => setSearch(e.target.value)} />
        <div className="ml-auto flex gap-2"><ExportButtons meta={{ title: 'Stock valuation', subtitle: `as at ${today}` }} tables={[table]} csv={table} /></div>
      </div>
      {q.isLoading && <Loading />}
      {q.error && <ErrorBox error={q.error} />}
      {q.data && (
        <div className="mt-4 space-y-4">
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Kpi label="Total stock value" value={formatMoney(q.data.total)} hint={`${q.data.items.length} item-location lines`} />
            {q.data.byLocation.slice(0, 2).map((l) => <Kpi key={l.locationId} label={l.locationName} value={formatMoney(l.value)} hint={`${l.items} items`} />)}
            <Kpi label="Negative stock lines" value={String(negative)} tone={negative > 0 ? 'bad' : undefined} hint={negative > 0 ? 'Count or receive these items' : 'None'} />
          </div>
          <div className="grid gap-4 lg:grid-cols-2">
            <Panel title="By location"><ShareBars rows={q.data.byLocation.map((l) => ({ label: l.locationName, value: l.value }))} /></Panel>
            <Panel title="By group"><ShareBars rows={byGroup.slice(0, 10)} /></Panel>
          </div>
          <div className="overflow-x-auto">
            <Table>
              <THead><TR><TH>Item</TH><TH>Group</TH><TH>Location</TH><TH className="text-right">Qty</TH><TH className="text-right">Avg cost</TH><TH className="text-right">Value</TH></TR></THead>
              <TBody>
                {rows.slice(0, 500).map((r) => (
                  <TR key={`${r.itemId}-${r.locationId}`}>
                    <TD><span className="font-medium">{r.name}</span> <span className="text-xs text-muted-foreground">{r.sku}</span></TD>
                    <TD>{r.group ?? '—'}</TD><TD>{r.locationName}</TD>
                    <TD className={cn('text-right tabular-nums', r.qty < 0 && 'text-destructive')}>{qty(r.qty)} {r.baseUnit}</TD>
                    <TD className="text-right tabular-nums">{formatMoney(r.avgCost)}</TD>
                    <TD className="text-right font-medium tabular-nums">{formatMoney(r.value)}</TD>
                  </TR>
                ))}
                {rows.length === 0 && <EmptyRow colSpan={6}>No stock on hand.</EmptyRow>}
              </TBody>
            </Table>
          </div>
        </div>
      )}
    </>
  )
}

const BUCKETS: { key: keyof StockMovementRow; label: string }[] = [
  { key: 'opening', label: 'Opening' }, { key: 'received', label: 'Received' }, { key: 'transferIn', label: 'Transfer in' }, { key: 'transferOut', label: 'Transfer out' },
  { key: 'sold', label: 'Sold' }, { key: 'returned', label: 'Returned' }, { key: 'adjusted', label: 'Adjusted' }, { key: 'wasted', label: 'Wasted' }, { key: 'closing', label: 'Closing' },
]

export function StockMovementReportPage() {
  const { from, to, locationId } = useReportFilters()
  const locations = useLocations()
  const [values, setValues] = useState(false)
  const [search, setSearch] = useState('')
  const q = useQuery({ queryKey: ['report-stock-movement', from, to, locationId], queryFn: () => get<StockMovementSummary>('/api/reports/stock/movements', { from, to, locationId: locationId || undefined }) })
  const rows = useMemo(() => {
    const s = search.trim().toLowerCase()
    return (q.data?.rows ?? []).filter((r) => !s || r.name.toLowerCase().includes(s) || r.sku.toLowerCase().includes(s) || (r.group ?? '').toLowerCase().includes(s))
  }, [q.data, search])
  const total = (k: keyof StockMovementRow) => rows.reduce((a, r) => a + (r[k] as QtyValue).value, 0)

  const columns: ReportColumn<StockMovementRow>[] = [
    { header: 'Item', kind: 'text', value: (r) => r.name }, { header: 'SKU', kind: 'text', value: (r) => r.sku }, { header: 'Group', kind: 'text', value: (r) => r.group ?? '' }, { header: 'Unit', kind: 'text', value: (r) => r.baseUnit },
    ...BUCKETS.flatMap((b) => [
      { header: `${b.label} qty`, kind: 'qty', value: (r: StockMovementRow) => (r[b.key] as QtyValue).qty } as ReportColumn<StockMovementRow>,
      { header: `${b.label} value`, kind: 'money', value: (r: StockMovementRow) => (r[b.key] as QtyValue).value, total: total(b.key) } as ReportColumn<StockMovementRow>,
    ]),
  ]
  const table: ReportTable<StockMovementRow> = { name: 'Stock movement', rows, columns, showTotals: true }
  const cell = (v: QtyValue) => values ? formatMoney(v.value) : v.qty === 0 ? '—' : qty(v.qty)

  return (
    <>
      <PageHeader title="Stock movement" description="Opening + received + transfers + sales, returns, adjustments and waste = closing, for each item in the period." />
      <FilterBar outlet={false} location={locations.data?.map((l) => ({ id: l.id, name: l.name }))}>
        <ExportButtons meta={{ title: 'Stock movement', subtitle: periodLabel(from, to) }} tables={[table]} csv={table} />
      </FilterBar>
      <div className="mt-3 flex flex-wrap items-center gap-3">
        <Input className="h-9 w-64" placeholder="Search item, SKU or group" value={search} onChange={(e) => setSearch(e.target.value)} />
        <label className="flex items-center gap-2 text-sm"><Switch checked={values} onCheckedChange={setValues} /> Show values (GH₵) instead of quantities</label>
      </div>
      {q.isLoading && <Loading />}
      {q.error && <ErrorBox error={q.error} />}
      {q.data && (
        <div className="mt-4 space-y-4">
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Kpi label="Opening value" value={formatMoney(total('opening'))} />
            <Kpi label="Received + transfers in" value={formatMoney(total('received') + total('transferIn'))} />
            <Kpi label="Cost of sales" value={formatMoney(-(total('sold') + total('returned')))} hint={`Waste ${formatMoney(-total('wasted'))} · adjustments ${formatMoney(total('adjusted'))}`} />
            <Kpi label="Closing value" value={formatMoney(total('closing'))} />
          </div>
          <div className="overflow-x-auto">
            <Table>
              <THead><TR><TH>Item</TH>{BUCKETS.map((b) => <TH key={b.key} className={cn('whitespace-nowrap text-right', (b.key === 'opening' || b.key === 'closing') && 'font-semibold')}>{b.label}</TH>)}</TR></THead>
              <TBody>
                {rows.slice(0, 500).map((r) => (
                  <TR key={r.itemId}>
                    <TD className="whitespace-nowrap"><span className="font-medium">{r.name}</span> <span className="text-xs text-muted-foreground">{r.baseUnit}</span></TD>
                    {BUCKETS.map((b) => {
                      const v = r[b.key] as QtyValue
                      return <TD key={b.key} className={cn('text-right tabular-nums', (b.key === 'opening' || b.key === 'closing') && 'font-medium', v.qty < 0 && b.key === 'closing' && 'text-destructive')}>{cell(v)}</TD>
                    })}
                  </TR>
                ))}
                {values && rows.length > 0 && (
                  <TR><TD className="font-semibold">Total</TD>{BUCKETS.map((b) => <TD key={b.key} className="text-right font-semibold tabular-nums">{formatMoney(total(b.key))}</TD>)}</TR>
                )}
                {rows.length === 0 && <EmptyRow colSpan={10}>No stock movement in this period.</EmptyRow>}
              </TBody>
            </Table>
          </div>
        </div>
      )}
    </>
  )
}
