import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Plus, Search, X } from 'lucide-react'
import { get } from '@/lib/api'
import { Input, Select } from '@/components/ui/input'
import { Button } from '@/components/ui/button'
import { formatMoney } from '@/lib/money'
import type { Item, Location } from './types'

export function useLocations(includeInactive = false) {
  return useQuery({ queryKey: ['inv-locations', includeInactive], queryFn: () => get<Location[]>('/api/inventory/locations', { includeInactive }) })
}
export function useItems() {
  return useQuery({ queryKey: ['inv-items-all'], queryFn: async () => (await get<{ items: Item[] }>('/api/inventory/items', { pageSize: 500 })).items, staleTime: 60_000 })
}

export function LocationSelect({ value, onChange, locations, placeholder = 'Choose location', allowAll }: { value: string; onChange: (v: string) => void; locations: Location[] | undefined; placeholder?: string; allowAll?: boolean }) {
  return (
    <Select value={value} onChange={(e) => onChange(e.target.value)}>
      {allowAll ? <option value="">All locations</option> : <option value="" disabled>{placeholder}</option>}
      {locations?.map((l) => <option key={l.id} value={l.id}>{l.name}{l.isDefault ? ' (default)' : ''}</option>)}
    </Select>
  )
}

/** Search / scan box that adds an item. Enter on an exact SKU or barcode adds immediately. */
export function ItemSearch({ items, onPick, placeholder = 'Search or scan an item to add' }: { items: Item[]; onPick: (i: Item) => void; placeholder?: string }) {
  const [q, setQ] = useState('')
  const matches = useMemo(() => {
    const s = q.trim().toLowerCase()
    if (!s) return []
    return items.filter((i) => i.name.toLowerCase().includes(s) || i.sku.toLowerCase().includes(s) || i.barcode === q.trim()).slice(0, 8)
  }, [q, items])
  const pick = (i: Item) => { onPick(i); setQ('') }
  return (
    <div className="relative">
      <Search className="absolute left-3 top-3 h-4 w-4 text-muted-foreground" />
      <Input className="pl-9" placeholder={placeholder} value={q} onChange={(e) => setQ(e.target.value)}
        onKeyDown={(e) => {
          if (e.key !== 'Enter') return
          e.preventDefault()
          const s = q.trim().toLowerCase()
          const exact = items.find((i) => i.sku.toLowerCase() === s || i.barcode === q.trim())
          if (exact) pick(exact); else if (matches.length === 1) pick(matches[0])
        }} />
      {matches.length > 0 && (
        <div className="absolute z-20 mt-1 w-full overflow-hidden rounded-lg border bg-popover shadow-lg">
          {matches.map((i) => (
            <button key={i.id} type="button" onClick={() => pick(i)} className="flex w-full items-center justify-between px-3 py-2 text-left text-sm hover:bg-secondary">
              <span><span className="font-mono text-xs text-muted-foreground">{i.sku}</span> {i.name}</span>
              <span className="text-xs text-muted-foreground">{i.baseUnit}</span>
            </button>
          ))}
        </div>
      )}
    </div>
  )
}

export interface LineState { key: string; itemId: string; qty: string; unit: string; unitCost: string; lot: string; expiry: string; note?: string }

/** Editable stock lines (item, qty, unit; optionally cost, lot, expiry). */
export function LinesEditor({ lines, setLines, items, withCost, withBatch, signed }: { lines: LineState[]; setLines: (l: LineState[]) => void; items: Item[]; withCost?: boolean; withBatch?: boolean; signed?: boolean }) {
  const byId = useMemo(() => Object.fromEntries(items.map((i) => [i.id, i])), [items])
  const set = (key: string, patch: Partial<LineState>) => setLines(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)))
  const factor = (l: LineState) => (l.unit && l.unit !== byId[l.itemId]?.baseUnit ? byId[l.itemId]?.units.find((u) => u.name === l.unit)?.factor ?? 1 : 1)
  const total = lines.reduce((s, l) => s + (Number(l.qty) || 0) * (Number(l.unitCost) || 0), 0)
  return (
    <div className="space-y-2">
      <ItemSearch items={items} onPick={(i) => setLines([...lines, { key: crypto.randomUUID?.() ?? String(Math.random()), itemId: i.id, qty: '', unit: [...i.units].sort((a, b) => b.factor - a.factor)[0]?.name ?? i.baseUnit, unitCost: withCost ? String(round(i.lastCost * ([...i.units].sort((a, b) => b.factor - a.factor)[0]?.factor ?? 1))) : '', lot: '', expiry: '' }])} />
      <div className="overflow-x-auto rounded-xl border bg-card">
        <table className="w-full text-sm">
          <thead className="bg-muted/50 text-left text-muted-foreground">
            <tr>
              <th className="px-3 py-2 font-medium">Item</th>
              <th className="w-28 px-2 py-2 font-medium">Qty{signed ? ' (±)' : ''}</th>
              <th className="w-32 px-2 py-2 font-medium">Unit</th>
              {withCost && <th className="w-32 px-2 py-2 font-medium">Cost / unit</th>}
              {withBatch && <th className="w-28 px-2 py-2 font-medium">Lot</th>}
              {withBatch && <th className="w-40 px-2 py-2 font-medium">Expiry</th>}
              <th className="w-10" />
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => {
              const item = byId[l.itemId]
              return (
                <tr key={l.key} className="border-t">
                  <td className="px-3 py-2"><div className="font-medium">{item?.name}</div><div className="text-xs text-muted-foreground">{item?.sku}{factor(l) !== 1 && Number(l.qty) ? ` · = ${round(Number(l.qty) * factor(l))} ${item?.baseUnit}` : ''}</div></td>
                  <td className="px-2 py-2"><Input type="number" step="any" inputMode="decimal" value={l.qty} onChange={(e) => set(l.key, { qty: e.target.value })} required /></td>
                  <td className="px-2 py-2">
                    <Select value={l.unit} onChange={(e) => set(l.key, { unit: e.target.value })}>
                      <option value={item?.baseUnit}>{item?.baseUnit}</option>
                      {item?.units.map((u) => <option key={u.name} value={u.name}>{u.name} ({u.factor})</option>)}
                    </Select>
                  </td>
                  {withCost && <td className="px-2 py-2"><Input type="number" step="0.0001" min={0} value={l.unitCost} onChange={(e) => set(l.key, { unitCost: e.target.value })} /></td>}
                  {withBatch && <td className="px-2 py-2"><Input value={l.lot} onChange={(e) => set(l.key, { lot: e.target.value })} required={item?.trackBatches} /></td>}
                  {withBatch && <td className="px-2 py-2"><Input type="date" value={l.expiry} onChange={(e) => set(l.key, { expiry: e.target.value })} required={item?.trackExpiry} /></td>}
                  <td className="px-1"><Button type="button" variant="ghost" size="icon" onClick={() => setLines(lines.filter((x) => x.key !== l.key))}><X /></Button></td>
                </tr>
              )
            })}
            {lines.length === 0 && <tr><td colSpan={7} className="px-3 py-8 text-center text-muted-foreground"><Plus className="mx-auto mb-1 h-5 w-5 opacity-50" />Search above to add items.</td></tr>}
          </tbody>
        </table>
      </div>
      {withCost && lines.length > 0 && <div className="text-right text-sm">Total value <b className="tabular-nums">{formatMoney(total)}</b></div>}
    </div>
  )
}

export function toRequestLines(lines: LineState[]) {
  return lines.filter((l) => l.itemId && l.qty !== '').map((l) => ({
    itemId: l.itemId, qty: Number(l.qty), unit: l.unit || null, unitCost: l.unitCost === '' ? null : Number(l.unitCost), lot: l.lot || null, expiry: l.expiry || null,
  }))
}

export function round(v: number) { return Math.round(v * 10000) / 10000 }

export const STATUS_STYLE: Record<string, { label: string; variant: 'success' | 'warning' | 'destructive' | 'secondary' | 'accent' }> = {
  ok: { label: 'OK', variant: 'success' }, low: { label: 'Low', variant: 'warning' }, out: { label: 'Out', variant: 'destructive' }, negative: { label: 'Negative', variant: 'destructive' }, over: { label: 'Over max', variant: 'secondary' },
}
