import { NavLink, Outlet } from 'react-router-dom'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'

const TABS = [
  { to: 'company', label: 'Company', permission: 'org.view' },
  { to: 'outlets', label: 'Branches & outlets', permission: 'org.view' },
  { to: 'terminals', label: 'Terminals', permission: 'org.view' },
  { to: 'floor-plans', label: 'Floor plans', permission: 'sales.sell' },
  { to: 'taxes', label: 'Taxes', permission: 'org.view' },
  { to: 'users', label: 'Users', permission: 'identity.users.view' },
  { to: 'roles', label: 'Roles', permission: 'identity.users.view' },
  { to: 'system', label: 'System', permission: 'system.backups.manage' },
  { to: 'cloud', label: 'Cloud', permission: 'cloud.manage' },
  { to: 'licence', label: 'Licence', permission: 'org.view' },
  { to: 'branding', label: 'Branding', permission: 'system.branding.manage' },
  { to: 'api', label: 'API & webhooks', permission: 'system.api.manage' },
  { to: 'ai', label: 'AI', permission: 'intelligence.manage' },
  { to: 'devices', label: 'Devices', permission: 'devices.manage' },
  { to: 'rules', label: 'Rules', permission: 'automation.manage' },
  { to: 'fields', label: 'Custom fields', permission: 'automation.manage' },
]

export function SettingsLayout() {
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
