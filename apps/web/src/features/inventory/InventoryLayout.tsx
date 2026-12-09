import { NavLink, Outlet } from 'react-router-dom'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'

const TABS = [
  { to: 'stock', label: 'Stock', permission: 'inventory.view' },
  { to: 'receive', label: 'Receive', permission: 'inventory.receive' },
  { to: 'adjust', label: 'Adjust / waste', permission: 'inventory.adjust' },
  { to: 'transfers', label: 'Transfers', permission: 'inventory.view' },
  { to: 'counts', label: 'Stock counts', permission: 'inventory.view' },
  { to: 'returnables', label: 'Crates & empties', permission: 'inventory.view' },
  { to: 'documents', label: 'History', permission: 'inventory.view' },
  { to: 'items', label: 'Items', permission: 'inventory.view' },
  { to: 'recipes', label: 'Recipes', permission: 'inventory.view' },
  { to: 'locations', label: 'Locations', permission: 'inventory.view' },
]

export function InventoryLayout() {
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
