import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import type { ReportColumn, ReportTable } from '@/lib/export'
import { useSession } from '@/stores/session'
import { Loading, ErrorBox, PageHeader } from '@/components/ui/page'
import { Input, Select } from '@/components/ui/input'
import { Badge } from '@/components/ui/badge'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { cn } from '@/lib/utils'
import { ExportButtons, FilterBar, Kpi, pct, periodLabel, qty, useReportFilters } from './shared'
import type { CostOfSales, ProductSales, ProductSalesRow } from './types'

type View = 'revenue' | 'qty' | 'slow' | 'margin'
type Row = ProductSalesRow & { cost: number | null; margin: number | null; marginPct: number | null; share: number }

export function ProductsReportPage() {
  const { from, to, outletId } = useReportFilters()
  const financial = useSession((s) => s.has('reports.financial'))
  const [view, setView] = useState<View>('revenue')
  const [category, setCategory] = useState('')
  const [search, setSearch] = useState('')

  const sales = useQuery({ queryKey: ['report-products', from, to, outletId], queryFn: () => get<ProductSales>('/api/reports/sales/products', { from, to, outletId: outletId || undefined }) })
  const costs = useQuery({ queryKey: ['report-cos', from, to, outletId], enabled: financial, queryFn: () => get<CostOfSales>('/api/reports/stock/cost-of-sales', { from, to, outletId: outletId || undefined }) })

  const all = useMemo<Row[]>(() => {
    const rows = sales.data?.rows ?? []
    const net = rows.reduce((a, r) => a + r.netSales, 0)
    const cost = new Map((costs.data?.products ?? []).map((c) => [c.productId, c.cost]))
    return rows.map((r) => {
      const c = cost.has(r.productId) ? cost.get(r.productId)! : null
      const margin = c === null ? null : r.netSales - c
      return { ...r, cost: c, margin, marginPct: margin === null || r.netSales === 0 ? null : margin / r.netSales, share: net ? r.netSales / net : 0 }
    })
  }, [sales.data, costs.data])

  const categories = useMemo(() => [...new Map(all.map((r) => [r.categoryId, r.categoryName])).entries()].sort((a, b) => a[1].localeCompare(b[1])), [all])
  const rows = useMemo(() => {
    const s = search.trim().toLowerCase()
    let r = all.filter((x) => (!category || x.categoryId === category) && (!s || x.name.toLowerCase().includes(s) || x.sku.toLowerCase().includes(s)))
    if (view === 'revenue') r = r.filter((x) => x.qty > 0).sort((a, b) => b.netSales - a.netSales)
    if (view === 'qty') r = r.filter((x) => x.qty > 0).sort((a, b) => b.qty - a.qty)
    if (view === 'slow') r = r.filter((x) => x.isActive).sort((a, b) => a.qty - b.qty || a.netSales - b.netSales)
    if (view === 'margin') r = r.filter((x) => x.qty > 0).sort((a, b) => (a.marginPct ?? 9) - (b.marginPct ?? 9))
    return r
  }, [all, view, category, search])

  const sold = all.filter((r) => r.qty > 0)
  const totalNet = sold.reduce((a, r) => a + r.netSales, 0)
  const costed = sold.filter((r) => r.cost !== null)
  const costedNet = costed.reduce((a, r) => a + r.netSales, 0)
  const totalCost = costs.data?.totalCost ?? 0
  const unsold = all.filter((r) => r.isActive && r.qty === 0).length

  const sum = (f: (r: Row) => number) => rows.reduce((a, r) => a + f(r), 0)
  const columns: ReportColumn<Row>[] = [
    { header: 'Product', kind: 'text', value: (r) => r.name },
    { header: 'SKU', kind: 'text', value: (r) => r.sku },
    { header: 'Category', kind: 'text', value: (r) => r.categoryName },
    { header: 'Qty sold', kind: 'qty', value: (r) => r.qty, total: sum((r) => r.qty) },
    { header: 'Bills', kind: 'int', value: (r) => r.bills },
    { header: 'Gross', kind: 'money', value: (r) => r.grossSales, total: sum((r) => r.grossSales) },
    { header: 'Discounts', kind: 'money', value: (r) => r.discounts, total: sum((r) => r.discounts) },
    { header: 'Net sales', kind: 'money', value: (r) => r.netSales, total: sum((r) => r.netSales) },
    { header: 'Share', kind: 'pct', value: (r) => r.share },
    ...(financial ? [
      { header: 'Cost', kind: 'money', value: (r) => r.cost, total: sum((r) => r.cost ?? 0) } as ReportColumn<Row>,
      { header: 'Margin', kind: 'money', value: (r) => r.margin, total: sum((r) => r.margin ?? 0) } as ReportColumn<Row>,
      { header: 'Margin %', kind: 'pct', value: (r) => r.marginPct } as ReportColumn<Row>,
    ] : []),
    { header: 'Refunded qty', kind: 'qty', value: (r) => r.refundedQty || null, total: sum((r) => r.refundedQty) },
  ]
  const VIEW_LABEL: Record<View, string> = { revenue: 'Best sellers by net sales', qty: 'Best sellers by quantity', slow: 'Slow sellers', margin: 'Lowest margins' }
  const table: ReportTable<Row> = { name: VIEW_LABEL[view], rows, columns, showTotals: true }

  return (
    <>
      <PageHeader title="Products & margins" description="Net sales share out each bill's discount and tax. Cost is what stock issues took out for each product (recipes and linked items)." />
      <FilterBar><ExportButtons meta={{ title: 'Product sales', subtitle: periodLabel(from, to) }} tables={[table]} csv={table} /></FilterBar>
      {(sales.isLoading || (financial && costs.isLoading)) && <Loading />}
      {sales.error && <ErrorBox error={sales.error} />}
      {costs.error && <ErrorBox error={costs.error} />}
      {sales.data && (
        <div className="mt-4 space-y-4">
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Kpi label="Products sold" value={String(sold.length)} hint={`${unsold} active product${unsold === 1 ? '' : 's'} did not sell`} />
            <Kpi label="Net sales" value={formatMoney(totalNet)} hint={`${qty(sold.reduce((a, r) => a + r.qty, 0))} items`} />
            {financial && <Kpi label="Cost of sales" value={formatMoney(totalCost)} hint={costs.data && Math.abs(costs.data.stockIssued - totalCost) > 0.01 ? `Stock issued ${formatMoney(costs.data.stockIssued)}` : `${costed.length} of ${sold.length} products costed`} />}
            {financial && <Kpi label="Gross profit (costed products)" value={formatMoney(costedNet - totalCost)} hint={costedNet ? `${pct((costedNet - totalCost) / costedNet)} of ${formatMoney(costedNet)}` : 'No costed sales'} tone={costedNet - totalCost < 0 ? 'bad' : 'good'} />}
          </div>

          <div className="flex flex-wrap gap-2">
            <Select className="h-9 w-56" value={view} onChange={(e) => setView(e.target.value as View)} aria-label="View">
              {(Object.keys(VIEW_LABEL) as View[]).filter((v) => v !== 'margin' || financial).map((v) => <option key={v} value={v}>{VIEW_LABEL[v]}</option>)}
            </Select>
            <Select className="h-9 w-48" value={category} onChange={(e) => setCategory(e.target.value)} aria-label="Category">
              <option value="">All categories</option>
              {categories.map(([id, name]) => <option key={id} value={id}>{name}</option>)}
            </Select>
            <Input className="h-9 w-56" placeholder="Search product or SKU" value={search} onChange={(e) => setSearch(e.target.value)} />
          </div>

          <div className="overflow-x-auto">
            <Table>
              <THead><TR>
                <TH>#</TH><TH>Product</TH><TH>Category</TH><TH className="text-right">Qty</TH><TH className="text-right">Bills</TH><TH className="text-right">Net sales</TH><TH className="text-right">Share</TH>
                {financial && <><TH className="text-right">Cost</TH><TH className="text-right">Margin</TH><TH className="text-right">Margin %</TH></>}
                <TH className="text-right">Refunded</TH>
              </TR></THead>
              <TBody>
                {rows.slice(0, 500).map((r, i) => (
                  <TR key={r.productId}>
                    <TD className="text-muted-foreground tabular-nums">{i + 1}</TD>
                    <TD><span className="font-medium">{r.name}</span> <span className="text-xs text-muted-foreground">{r.sku}</span>{!r.isActive && <Badge variant="secondary" className="ml-1">inactive</Badge>}</TD>
                    <TD>{r.categoryName}</TD>
                    <TD className="text-right tabular-nums">{qty(r.qty)}</TD>
                    <TD className="text-right tabular-nums">{r.bills || '—'}</TD>
                    <TD className="text-right tabular-nums">{formatMoney(r.netSales)}{r.discounts > 0 && <div className="text-xs text-muted-foreground">−{formatMoney(r.discounts)} disc.</div>}</TD>
                    <TD className="text-right tabular-nums">{r.share ? pct(r.share) : '—'}</TD>
                    {financial && <>
                      <TD className="text-right tabular-nums">{r.cost === null ? <span className="text-muted-foreground" title="No recipe or linked stock item, or not sold">—</span> : formatMoney(r.cost)}</TD>
                      <TD className="text-right tabular-nums">{r.margin === null ? '—' : formatMoney(r.margin)}</TD>
                      <TD className={cn('text-right tabular-nums', r.marginPct !== null && r.marginPct < 0.3 && 'text-destructive')}>{r.marginPct === null ? '—' : pct(r.marginPct)}</TD>
                    </>}
                    <TD className="text-right tabular-nums">{r.refundedQty ? qty(r.refundedQty) : '—'}</TD>
                  </TR>
                ))}
                {rows.length === 0 && <EmptyRow colSpan={financial ? 11 : 8}>Nothing to show for this period and filter.</EmptyRow>}
              </TBody>
            </Table>
            {rows.length > 500 && <p className="mt-2 text-sm text-muted-foreground">Showing the first 500 of {rows.length}; the export contains all rows.</p>}
          </div>
          {financial && <p className="text-sm text-muted-foreground">Margins below 30% are highlighted. Products without a recipe or linked stock item have no cost and are left out of gross profit.</p>}
        </div>
      )}
    </>
  )
}
