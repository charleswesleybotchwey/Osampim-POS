import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { AlertTriangle, CalendarClock, Search } from 'lucide-react'
import { get } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { formatDateTime } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Input } from '@/components/ui/input'
import { Badge } from '@/components/ui/badge'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Dialog, DialogContent } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { LocationSelect, STATUS_STYLE, useLocations } from './shared'
import { formatQty, type Alerts, type Movement, type StockRow } from './types'

export function StockPage() {
  const has = useSession((s) => s.has)
  const locations = useLocations()
  const [locationId, setLocationId] = useState('')
  const [search, setSearch] = useState('')
  const [lowOnly, setLowOnly] = useState(false)
  const [drill, setDrill] = useState<StockRow | null>(null)
  const stock = useQuery({ queryKey: ['inv-stock', locationId, search, lowOnly], queryFn: () => get<StockRow[]>('/api/inventory/stock', { locationId, search, lowOnly, includeZero: !!locationId }) })
  const alerts = useQuery({ queryKey: ['inv-alerts'], queryFn: () => get<Alerts>('/api/inventory/alerts') })
  const total = stock.data?.reduce((s, r) => s + r.value, 0) ?? 0

  return (
    <>
      <PageHeader title="Stock on hand" description="Live quantities per location. Tap a row for its movement history." />
      {alerts.data && (alerts.data.lowStock.length > 0 || alerts.data.expiring.length > 0 || alerts.data.negativeCount > 0) && (
        <div className="mb-5 grid gap-4 md:grid-cols-2">
          <Card>
            <CardHeader className="pb-2"><CardTitle className="flex items-center gap-2 text-base"><AlertTriangle className="h-4 w-4 text-warning" /> Reorder ({alerts.data.lowStock.length}){alerts.data.negativeCount > 0 && <Badge variant="destructive">{alerts.data.negativeCount} negative</Badge>}</CardTitle></CardHeader>
            <CardContent className="max-h-40 space-y-1 overflow-y-auto text-sm">
              {alerts.data.lowStock.slice(0, 20).map((r) => <div key={r.itemId + r.locationId} className="flex justify-between"><span>{r.name} <span className="text-muted-foreground">· {r.locationName}</span></span><span className="tabular-nums">{formatQty(r.qty, r.baseUnit, r.units)} / {r.reorder}</span></div>)}
              {alerts.data.lowStock.length === 0 && <div className="text-muted-foreground">Nothing below reorder level.</div>}
            </CardContent>
          </Card>
          <Card>
            <CardHeader className="pb-2"><CardTitle className="flex items-center gap-2 text-base"><CalendarClock className="h-4 w-4 text-destructive" /> Expiring within 30 days ({alerts.data.expiring.length})</CardTitle></CardHeader>
            <CardContent className="max-h-40 space-y-1 overflow-y-auto text-sm">
              {alerts.data.expiring.slice(0, 20).map((e, i) => <div key={i} className="flex justify-between"><span>{e.name}{e.lot ? ` · lot ${e.lot}` : ''} <span className="text-muted-foreground">· {e.locationName}</span></span><span className="tabular-nums">{e.qty} {e.baseUnit} · {e.expiry}</span></div>)}
              {alerts.data.expiring.length === 0 && <div className="text-muted-foreground">No batches expiring soon.</div>}
            </CardContent>
          </Card>
        </div>
      )}
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <div className="w-full sm:w-56"><LocationSelect value={locationId} onChange={setLocationId} locations={locations.data} allowAll /></div>
        <div className="relative w-full sm:w-72"><Search className="absolute left-3 top-3 h-4 w-4 text-muted-foreground" /><Input className="pl-9" placeholder="Search item, SKU or barcode" value={search} onChange={(e) => setSearch(e.target.value)} /></div>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={lowOnly} onChange={(e) => setLowOnly(e.target.checked)} /> Reorder only</label>
        {has('inventory.valuation') && <div className="ml-auto text-sm">Value <b className="tabular-nums">{formatMoney(total)}</b></div>}
      </div>
      {stock.isLoading ? <Loading /> : stock.error ? <ErrorBox error={stock.error} /> : (
        <Table>
          <THead><TR><TH>Item</TH><TH>Location</TH><TH className="text-right">On hand</TH><TH className="text-right">Reorder at</TH>{has('inventory.valuation') && <><TH className="text-right">Avg cost</TH><TH className="text-right">Value</TH></>}<TH>Expiry</TH><TH>Status</TH></TR></THead>
          <TBody>
            {stock.data?.map((r) => (
              <TR key={r.itemId + r.locationId} className="cursor-pointer" onClick={() => setDrill(r)}>
                <TD><div className="font-medium">{r.name}</div><div className="text-xs text-muted-foreground">{r.sku}{r.group ? ` · ${r.group}` : ''}</div></TD>
                <TD>{r.locationName}</TD>
                <TD className="text-right tabular-nums">{formatQty(r.qty, r.baseUnit, r.units)}</TD>
                <TD className="text-right tabular-nums text-muted-foreground">{r.reorder ?? '—'}</TD>
                {has('inventory.valuation') && <><TD className="text-right tabular-nums">{formatMoney(r.avgCost)}</TD><TD className="text-right tabular-nums">{formatMoney(r.value)}</TD></>}
                <TD className="text-muted-foreground">{r.nearestExpiry ?? '—'}</TD>
                <TD><Badge variant={STATUS_STYLE[r.status].variant}>{STATUS_STYLE[r.status].label}</Badge></TD>
              </TR>
            ))}
            {stock.data?.length === 0 && <EmptyRow colSpan={8}>No stock yet. Receive goods or post opening balances under “Adjust”.</EmptyRow>}
          </TBody>
        </Table>
      )}
      <MovementsDialog row={drill} onClose={() => setDrill(null)} />
    </>
  )
}

const KIND_LABEL: Record<string, string> = { TransferOut: 'Transfer out', TransferIn: 'Transfer in', SaleReturn: 'Refund return', CountVariance: 'Count variance', BranchOut: 'To another branch', BranchIn: 'From another branch' }

function MovementsDialog({ row, onClose }: { row: StockRow | null; onClose: () => void }) {
  const q = useQuery({ queryKey: ['inv-moves', row?.itemId, row?.locationId], enabled: !!row, queryFn: () => get<{ items: Movement[] }>('/api/inventory/movements', { itemId: row!.itemId, locationId: row!.locationId, pageSize: 100 }) })
  if (!row) return null
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`${row.name} · ${row.locationName}`} description={`On hand ${formatQty(row.qty, row.baseUnit, row.units)} · avg ${formatMoney(row.avgCost)} per ${row.baseUnit}`} className="max-w-3xl">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
          <div className="max-h-[60dvh] overflow-y-auto">
            <Table>
              <THead><TR><TH>When</TH><TH>Movement</TH><TH>Ref</TH><TH className="text-right">Qty</TH><TH className="text-right">Cost</TH><TH className="text-right">Balance</TH></TR></THead>
              <TBody>
                {q.data?.items.map((m) => (
                  <TR key={m.id}>
                    <TD className="whitespace-nowrap text-xs text-muted-foreground">{formatDateTime(m.at)}</TD>
                    <TD>{KIND_LABEL[m.kind] ?? m.kind}{m.reason ? <div className="text-xs text-muted-foreground">{m.reason}</div> : null}{m.lot ? <div className="text-xs text-muted-foreground">lot {m.lot}{m.expiry ? ` · exp ${m.expiry}` : ''}</div> : null}</TD>
                    <TD className="font-mono text-xs">{m.refNumber}</TD>
                    <TD className={`text-right tabular-nums ${m.qty < 0 ? 'text-destructive' : 'text-success'}`}>{m.qty > 0 ? '+' : ''}{m.qty}</TD>
                    <TD className="text-right tabular-nums">{formatMoney(Math.abs(m.value))}</TD>
                    <TD className="text-right tabular-nums">{m.balanceAfter}</TD>
                  </TR>
                ))}
                {q.data?.items.length === 0 && <EmptyRow colSpan={6}>No movements.</EmptyRow>}
              </TBody>
            </Table>
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}
