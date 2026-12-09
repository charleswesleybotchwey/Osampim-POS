import { NavLink, Outlet } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import { cn } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { Select } from '@/components/ui/input'
import type { Account, AccountSubType, AccountType, CostCentre } from './types'

const TABS = [
  { to: 'journals', label: 'Journals', permission: 'accounting.view' },
  { to: 'chart', label: 'Chart of accounts', permission: 'accounting.view' },
  { to: 'ledger', label: 'Ledger', permission: 'accounting.view' },
  { to: 'trial-balance', label: 'Trial balance', permission: 'accounting.view' },
  { to: 'tax-return', label: 'Tax return', permission: 'accounting.view' },
  { to: 'statements', label: 'Statements', permission: 'accounting.statements.view' },
  { to: 'budgets', label: 'Budgets', permission: 'accounting.statements.view' },
  { to: 'payables', label: 'Payables', permission: 'accounting.view' },
  { to: 'receivables', label: 'Receivables', permission: 'accounting.view' },
  { to: 'petty-cash', label: 'Petty cash', permission: 'accounting.petty_cash' },
  { to: 'bank', label: 'Bank', permission: 'accounting.bank.reconcile' },
  { to: 'periods', label: 'Periods', permission: 'accounting.view' },
  { to: 'year-end', label: 'Year end', permission: 'accounting.periods.manage' },
  { to: 'cost-centres', label: 'Cost centres', permission: 'accounting.view' },
  { to: 'posting-map', label: 'Posting map', permission: 'accounting.view' },
]

export function AccountingLayout() {
  const has = useSession((s) => s.has)
  return (
    <div className="space-y-5">
      <nav className="-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0">
        {TABS.filter((t) => has(t.permission)).map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>
            {t.label}
          </NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

export const useAccounts = () => useQuery({ queryKey: ['acc-accounts'], queryFn: () => get<Account[]>('/api/accounting/accounts'), staleTime: 60_000 })

/** Picker of postable accounts, grouped by type; optionally only some types or money subtypes. */
export function AccountSelect({ value, onChange, types, subTypes, placeholder = 'Choose an account…', className, required }: {
  value: string; onChange: (id: string) => void; types?: AccountType[]; subTypes?: AccountSubType[]; placeholder?: string; className?: string; required?: boolean
}) {
  const accounts = useAccounts()
  const list = (accounts.data ?? []).filter((a) => !a.isGroup && a.isActive && (!types || types.includes(a.type)) && (!subTypes || subTypes.includes(a.subType)))
  const groups = [...new Set(list.map((a) => a.type))]
  return (
    <Select className={className} value={value} onChange={(e) => onChange(e.target.value)} required={required}>
      <option value="">{placeholder}</option>
      {groups.map((g) => <optgroup key={g} label={g}>{list.filter((a) => a.type === g).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</optgroup>)}
    </Select>
  )
}

export const money = (v: number) => (v === 0 ? '—' : formatMoney(v))
export const signed = (v: number) => (v < 0 ? `(${formatMoney(-v)})` : formatMoney(v))
export const todayIso = () => new Date().toLocaleDateString('en-CA')
export const monthStart = () => { const d = new Date(); return new Date(d.getFullYear(), d.getMonth(), 1).toLocaleDateString('en-CA') }

export const useCostCentres = () => useQuery({ queryKey: ['acc-centres'], queryFn: () => get<CostCentre[]>('/api/accounting/cost-centres'), staleTime: 60_000 })

export function CostCentreSelect({ value, onChange, className, all = 'No cost centre' }: { value: string; onChange: (id: string) => void; className?: string; all?: string }) {
  const c = useCostCentres()
  return (
    <Select className={className} value={value} onChange={(e) => onChange(e.target.value)}>
      <option value="">{all}</option>
      {(c.data ?? []).filter((x) => x.isActive || x.id === value).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
    </Select>
  )
}
