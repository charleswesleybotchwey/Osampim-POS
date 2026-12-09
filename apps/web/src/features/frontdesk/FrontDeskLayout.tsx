import { NavLink, Outlet } from 'react-router-dom'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'

const TABS = [
  { to: 'office', label: 'Front office', permission: 'frontdesk.view' },
  { to: 'day-use', label: 'Day use', permission: 'frontdesk.view' },
  { to: 'requests', label: 'Guest requests', permission: 'frontdesk.view' },
  { to: 'keys', label: 'Room keys', permission: 'devices.keys' },
  { to: 'calendar', label: 'Calendar', permission: 'frontdesk.view' },
  { to: 'reservations', label: 'Reservations', permission: 'frontdesk.view' },
  { to: 'invoices', label: 'Company accounts', permission: 'frontdesk.view' },
  { to: 'night-audit', label: 'Night audit', permission: 'frontdesk.view' },
  { to: 'cashier', label: 'Cash', permission: 'reports.financial' },
  { to: 'rooms', label: 'Rooms', permission: 'frontdesk.view' },
  { to: 'room-types', label: 'Room types', permission: 'frontdesk.view' },
  { to: 'rates', label: 'Rate plans', permission: 'frontdesk.view' },
  { to: 'corporates', label: 'Corporate accounts', permission: 'frontdesk.view' },
  { to: 'guests', label: 'Guests', permission: 'frontdesk.view' },
]

export function FrontDeskLayout() {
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
