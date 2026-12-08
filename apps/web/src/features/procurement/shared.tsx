import { NavLink, Outlet } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { Trash2, Plus } from 'lucide-react'
import { get } from '@/lib/api'
import { cn } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import type { Account, BudgetCheck, Item, Location, OrderStatus, ProcSettings, SupplierProfile } from './types'

const TABS = [
  { to: 'overview', label: 'Overview' },
  { to: 'requisitions', label: 'Requisitions' },
  { to: 'quotations', label: 'Quotations' },
  { to: 'orders', label: 'Purchase orders' },
  { to: 'receiving', label: 'Receiving' },
  { to: 'invoices', label: 'Invoices' },
  { to: 'payments', label: 'Payments' },
  { to: 'suppliers', label: 'Suppliers' },
  { to: 'budgets', label: 'Budgets' },
]

export function ProcurementLayout() {
  return (
    <div className="space-y-5">
      <nav className="-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0">
        {TABS.map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>
            {t.label}
          </NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

export const useProcSettings = () => useQuery({ queryKey: ['proc-settings'], queryFn: () => get<ProcSettings>('/api/procurement/settings'), staleTime: 60_000 })
export const useItems = () => useQuery({ queryKey: ['proc-items'], queryFn: () => get<Item[]>('/api/procurement/items'), staleTime: 60_000 })
export const useProcAccounts = () => useQuery({ queryKey: ['proc-accounts'], queryFn: () => get<Account[]>('/api/procurement/accounts'), staleTime: 60_000 })
export const useSuppliers = () => useQuery({ queryKey: ['proc-suppliers'], queryFn: () => get<SupplierProfile[]>('/api/procurement/suppliers') })
export const useLocations = () => useQuery({ queryKey: ['proc-locations'], queryFn: () => get<Location[]>('/api/inventory/locations').catch(() => [] as Location[]), staleTime: 60_000 })
export const useMe = () => useSession((s) => s.user?.id)

export const money = (v: number) => formatMoney(v)
export const qty = (v: number) => (Math.round(v * 1000) / 1000).toLocaleString()
export const todayIso = () => new Date().toLocaleDateString('en-CA')

export const ORDER_LABEL: Record<OrderStatus, string> = {
  Draft: 'Draft', PendingApproval: 'Awaiting approval', Approved: 'Approved', PartReceived: 'Part received', Received: 'Received', Closed: 'Closed', Cancelled: 'Cancelled', Rejected: 'Rejected',
}
const VARIANT: Record<string, 'warning' | 'success' | 'outline' | 'secondary' | 'destructive' | 'accent'> = {
  Draft: 'outline', Submitted: 'warning', PendingApproval: 'warning', OnHold: 'warning', Pending: 'warning', Open: 'warning',
  Approved: 'accent', PartReceived: 'accent', Awarded: 'success', Ordered: 'success', Received: 'success', Posted: 'success', Paid: 'success', Closed: 'secondary',
  Rejected: 'destructive', Cancelled: 'outline',
}
export function StatusBadge({ status }: { status: string }) {
  return <Badge variant={VARIANT[status] ?? 'outline'}>{(ORDER_LABEL as Record<string, string>)[status] ?? (status === 'OnHold' ? 'On hold' : status)}</Badge>
}

export function SupplierSelect({ value, onChange, required, className }: { value: string; onChange: (id: string) => void; required?: boolean; className?: string }) {
  const suppliers = useSuppliers()
  return (
    <Select className={className} value={value} onChange={(e) => onChange(e.target.value)} required={required}>
      <option value="">Choose a supplier…</option>
      {(suppliers.data ?? []).filter((s) => s.isActive).map((s) => <option key={s.supplierId} value={s.supplierId} disabled={s.isBlocked}>{s.name}{s.isPreferred ? ' ★' : ''}{s.isBlocked ? ' (blocked)' : ''}</option>)}
    </Select>
  )
}

export function DepartmentSelect({ value, onChange, className }: { value: string; onChange: (d: string) => void; className?: string }) {
  const s = useProcSettings()
  return (
    <Select className={className} value={value} onChange={(e) => onChange(e.target.value)} required>
      <option value="">Department…</option>
      {(s.data?.departments ?? []).map((d) => <option key={d} value={d}>{d}</option>)}
    </Select>
  )
}

export function LocationSelect({ value, onChange, className }: { value: string; onChange: (id: string) => void; className?: string }) {
  const l = useLocations()
  return (
    <Select className={className} value={value} onChange={(e) => onChange(e.target.value)}>
      <option value="">Store…</option>
      {(l.data ?? []).filter((x) => x.isActive).map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
    </Select>
  )
}

export function ExpenseAccountSelect({ value, onChange }: { value: string; onChange: (id: string) => void }) {
  const accounts = useProcAccounts()
  const list = (accounts.data ?? []).filter((a) => a.type === 'Expense' || a.type === 'Asset')
  return (
    <Select value={value} onChange={(e) => onChange(e.target.value)} required>
      <option value="">Charge to…</option>
      {list.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
    </Select>
  )
}

export function PayFromSelect({ value, onChange }: { value: string; onChange: (id: string) => void }) {
  const accounts = useProcAccounts()
  const list = (accounts.data ?? []).filter((a) => ['Cash', 'Bank', 'MobileMoney', 'PettyCash'].includes(a.subType))
  return (
    <Select value={value} onChange={(e) => onChange(e.target.value)} required>
      <option value="">Pay from…</option>
      {list.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}
    </Select>
  )
}

/** A purchase line: a stock item (unit and last cost from the item) or a described service charged to an expense account. */
export interface EditLine { key: string; itemId: string; description: string; unit: string; qty: string; price: string; taxRate: string; accountId: string; requisitionLineId?: string | null }
export const blankLine = (taxRate = ''): EditLine => ({ key: Math.random().toString(36).slice(2), itemId: '', description: '', unit: '', qty: '', price: '', taxRate, accountId: '' })

export function LineEditor({ lines, setLines, withTax, priceLabel = 'Price' }: { lines: EditLine[]; setLines: (l: EditLine[]) => void; withTax?: boolean; priceLabel?: string }) {
  const items = useItems()
  const set = (i: number, patch: Partial<EditLine>) => setLines(lines.map((l, j) => (j === i ? { ...l, ...patch } : l)))
  return (
    <div className="space-y-2">
      {lines.map((l, i) => {
        const item = (items.data ?? []).find((x) => x.id === l.itemId)
        return (
          <div key={l.key} className="grid grid-cols-12 items-start gap-2 rounded-lg border p-2">
            <div className="col-span-12 space-y-2 sm:col-span-5">
              <Select value={l.itemId} onChange={(e) => {
                const it = (items.data ?? []).find((x) => x.id === e.target.value)
                set(i, { itemId: e.target.value, unit: it?.baseUnit ?? l.unit, price: it && !l.price ? String(it.lastCost || '') : l.price })
              }}>
                <option value="">Service / non-stock item</option>
                {(items.data ?? []).map((x) => <option key={x.id} value={x.id}>{x.name} ({x.baseUnit})</option>)}
              </Select>
              {!l.itemId && <>
                <Input placeholder="Describe it (e.g. Gas refill 14.5kg)" value={l.description} onChange={(e) => set(i, { description: e.target.value })} required />
                <ExpenseAccountSelect value={l.accountId} onChange={(v) => set(i, { accountId: v })} />
              </>}
            </div>
            <Input className="col-span-3 sm:col-span-2" type="number" step="0.001" min={0.001} placeholder="Qty" value={l.qty} onChange={(e) => set(i, { qty: e.target.value })} required />
            <Input className="col-span-3 sm:col-span-1" placeholder="Unit" value={item?.baseUnit ?? l.unit} disabled={!!item} onChange={(e) => set(i, { unit: e.target.value })} />
            <Input className={cn('col-span-3', withTax ? 'sm:col-span-2' : 'sm:col-span-3')} type="number" step="0.0001" min={0} placeholder={priceLabel} value={l.price} onChange={(e) => set(i, { price: e.target.value })} />
            {withTax && <Input className="col-span-2 sm:col-span-1" type="number" step="0.01" min={0} max={100} placeholder="Tax %" title="Input tax %" value={l.taxRate} onChange={(e) => set(i, { taxRate: e.target.value })} />}
            <Button type="button" size="icon" variant="ghost" className="col-span-1" onClick={() => setLines(lines.filter((_, j) => j !== i))} aria-label="Remove line"><Trash2 /></Button>
          </div>
        )
      })}
      <Button type="button" size="sm" variant="outline" onClick={() => setLines([...lines, blankLine(lines[0]?.taxRate ?? '')])}><Plus /> Line</Button>
    </div>
  )
}

export function BudgetNote({ b }: { b: BudgetCheck | null | undefined }) {
  if (!b) return null
  return (
    <div className={cn('rounded-lg border p-3 text-sm', b.over ? 'border-destructive/40 bg-destructive/5' : 'bg-muted/40')}>
      <div className="font-medium">{b.department} budget {b.month ? `${new Date(b.year, b.month - 1).toLocaleString('en-GB', { month: 'long' })} ${b.year}` : b.year}: {money(b.budget)}</div>
      <div className="text-muted-foreground">Spent {money(b.spent)} · committed {money(b.committed)} · this {money(b.thisDocument)} → {b.over ? <span className="font-medium text-destructive">over by {money(-b.remaining)}</span> : <>{money(b.remaining)} left</>} ({b.usedPercent}%)</div>
    </div>
  )
}
