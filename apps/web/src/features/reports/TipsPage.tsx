import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import type { ReportTable } from '@/lib/export'
import { Loading, ErrorBox, PageHeader } from '@/components/ui/page'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { ExportButtons, FilterBar, periodLabel, useReportFilters } from './shared'

interface TipLine { waiterId?: string | null; waiter: string; method: string; count: number; amount: number }
interface TipsReport { from: string; to: string; lines: TipLine[]; total: number }
const METHOD: Record<string, string> = { Cash: 'Cash', MobileMoney: 'Mobile money', Card: 'Card', BankTransfer: 'Transfer', RoomCharge: 'Room charge' }

/** Tips by waiter (the bill's waiter) and payment method. Cash tips are in the drawer; the others are paid out from the bank or MoMo float. */
export function TipsReportPage() {
  const { from, to, outletId } = useReportFilters()
  const q = useQuery({ queryKey: ['report-tips', from, to, outletId], queryFn: () => get<TipsReport>('/api/reports/sales/tips', { from, to, outletId: outletId || undefined }) })
  const rows = q.data?.lines ?? []
  const byWaiter = Object.values(rows.reduce<Record<string, { waiter: string; count: number; amount: number }>>((a, r) => {
    const k = r.waiterId ?? r.waiter; a[k] ??= { waiter: r.waiter, count: 0, amount: 0 }; a[k].count += r.count; a[k].amount += r.amount; return a
  }, {}))
  const table: ReportTable<TipLine> = {
    name: 'Tips', rows, showTotals: true,
    columns: [
      { header: 'Waiter', kind: 'text', value: (r) => r.waiter },
      { header: 'Method', kind: 'text', value: (r) => METHOD[r.method] ?? r.method },
      { header: 'Payments', kind: 'int', value: (r) => r.count, total: rows.reduce((s, r) => s + r.count, 0) },
      { header: 'Tips', kind: 'money', value: (r) => r.amount, total: q.data?.total ?? 0 },
    ],
  }
  return (
    <>
      <PageHeader title="Tips" description="Gratuities received with payments, credited to the waiter on the bill. They are not sales; cash tips are counted in the drawer." />
      <FilterBar><ExportButtons meta={{ title: 'Tips', subtitle: periodLabel(from, to) }} tables={[table]} csv={table} /></FilterBar>
      {q.isLoading && <Loading />}
      {q.error && <ErrorBox error={q.error} />}
      {q.data && (
        <div className="mt-4 grid gap-4 lg:grid-cols-[1fr_2fr]">
          <div className="space-y-2">
            <div className="rounded-xl border bg-card p-4"><div className="text-xs text-muted-foreground">Total tips</div><div className="text-2xl font-semibold tabular-nums">{formatMoney(q.data.total)}</div></div>
            {byWaiter.sort((a, b) => b.amount - a.amount).map((w) => (
              <div key={w.waiter} className="flex justify-between rounded-lg border px-3 py-2 text-sm"><span>{w.waiter}</span><span className="tabular-nums">{formatMoney(w.amount)} · {w.count}</span></div>
            ))}
          </div>
          <div className="overflow-x-auto">
            <Table>
              <THead><TR><TH>Waiter</TH><TH>Method</TH><TH className="text-right">Payments</TH><TH className="text-right">Tips</TH></TR></THead>
              <TBody>
                {rows.length === 0 && <EmptyRow colSpan={4}>No tips in this period.</EmptyRow>}
                {rows.map((r, i) => <TR key={i}><TD>{r.waiter}</TD><TD>{METHOD[r.method] ?? r.method}</TD><TD className="text-right">{r.count}</TD><TD className="text-right tabular-nums">{formatMoney(r.amount)}</TD></TR>)}
              </TBody>
            </Table>
          </div>
        </div>
      )}
    </>
  )
}
