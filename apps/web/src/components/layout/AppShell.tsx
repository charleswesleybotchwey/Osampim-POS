import { Link, NavLink, Outlet, useNavigate } from 'react-router-dom'
import { logoSrc, useBranding } from '@/lib/branding'
import { LicenceBanner } from '@/features/platform/LicenceBanner'
import { LogOut, Moon, Sun, Monitor, Wifi, WifiOff, KeyRound, ChevronsUpDown, RefreshCw, AlertTriangle } from 'lucide-react'
import { useSync } from '@/features/sync/engine'
import { NAV } from '@/app/nav'
import { useSession } from '@/stores/session'
import { cn } from '@/lib/utils'
import { getTheme, setTheme, type Theme } from '@/lib/theme'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { get, post } from '@/lib/api'
import { useQuery } from '@tanstack/react-query'
import { stopHub } from '@/lib/signalr'
import { useState } from 'react'
import { InboxBell } from '@/features/automation/InboxPage'

function useLogout() {
  const navigate = useNavigate()
  const { refreshToken, clear } = useSession()
  return async () => {
    try { await post('/api/auth/logout', { refreshToken }) } catch { /* offline: local sign-out still works */ }
    await stopHub()
    clear()
    navigate('/login', { replace: true })
  }
}

function ThemeMenu() {
  const [theme, set] = useState<Theme>(getTheme())
  const Icon = theme === 'dark' ? Moon : theme === 'light' ? Sun : Monitor
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" size="icon" aria-label="Theme"><Icon /></Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end">
        {(['light', 'dark', 'system'] as Theme[]).map((t) => (
          <DropdownMenuItem key={t} onSelect={() => { setTheme(t); set(t) }} className={cn(t === theme && 'font-semibold')}>
            {t === 'light' ? <Sun /> : t === 'dark' ? <Moon /> : <Monitor />} {t[0].toUpperCase() + t.slice(1)}
          </DropdownMenuItem>
        ))}
      </DropdownMenuContent>
    </DropdownMenu>
  )
}

function UserMenu() {
  const { user } = useSession()
  const logout = useLogout()
  const navigate = useNavigate()
  if (!user) return null
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <button className="flex items-center gap-2 rounded-lg px-2 py-1.5 text-left hover:bg-sidebar-active xl:w-full">
          <div className="flex h-8 w-8 items-center justify-center rounded-full bg-accent text-sm font-bold text-accent-foreground">
            {user.fullName.split(' ').map((p) => p[0]).slice(0, 2).join('')}
          </div>
          <div className="hidden min-w-0 flex-1 xl:block">
            <div className="truncate text-sm font-medium">{user.fullName}</div>
            <div className="truncate text-xs text-sidebar-muted">{user.roles.join(', ') || user.username}</div>
          </div>
          <ChevronsUpDown className="hidden h-4 w-4 text-sidebar-muted xl:block" />
        </button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-56">
        <DropdownMenuLabel>{user.username}{user.terminalCode ? ` · ${user.terminalCode}` : ''}</DropdownMenuLabel>
        <DropdownMenuSeparator />
        <DropdownMenuItem onSelect={() => navigate('/sync')}><RefreshCw /> Sync status</DropdownMenuItem>
        <DropdownMenuItem onSelect={() => navigate('/change-password')}><KeyRound /> Change password</DropdownMenuItem>
        <DropdownMenuItem onSelect={logout} destructive><LogOut /> Sign out</DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )
}

/** Connection and sync state; opens the Sync page. Shows how many sale steps are waiting and whether any were refused. */
export function OnlineBadge({ className }: { className?: string }) {
  const online = useSession((s) => s.online)
  const pending = useSync((s) => s.pending)
  const conflicts = useSync((s) => s.conflicts)
  const syncing = useSync((s) => s.syncing)
  const tone = conflicts > 0 ? 'bg-destructive/15 text-destructive' : online && pending === 0 ? 'bg-success/15 text-success' : 'bg-warning/25 text-foreground'
  const Icon = conflicts > 0 ? AlertTriangle : syncing ? RefreshCw : online ? Wifi : WifiOff
  return (
    <Link to="/sync" title="Sync status" className={cn('inline-flex items-center gap-1.5 rounded-full px-2 py-0.5 text-xs font-medium hover:opacity-80', tone, className)}>
      <Icon className={cn('h-3.5 w-3.5', syncing && 'animate-spin')} />
      {online ? (syncing ? 'Syncing' : 'Online') : 'Offline'}
      {pending > 0 && <span className="tabular-nums">· {pending} waiting</span>}
      {conflicts > 0 && <span className="tabular-nums">· {conflicts} refused</span>}
    </Link>
  )
}

/**
 * Responsive shell:
 *  - xl+ : left sidebar with labels
 *  - md  : narrow icon rail
 *  - sm  : top bar + bottom tab bar
 */
export function AppShell() {
  const has = useSession((s) => s.has)
  const user = useSession((s) => s.user)
  const brandInfo = useBranding()
  const info = useQuery({ queryKey: ['system-info'], queryFn: () => get<{ cloudHub?: boolean }>('/api/system/info'), staleTime: 10 * 60_000 })
  const items = NAV.filter((n) => (!n.permission || has(n.permission)) && (!n.hubOnly || info.data?.cloudHub === true))

  return (
    <div className="flex min-h-dvh">
      {/* Sidebar / rail */}
      <aside className="hidden md:flex md:w-16 xl:w-64 flex-col bg-sidebar text-sidebar-foreground safe-top">
        <div className="flex h-16 items-center gap-3 px-3 xl:px-5">
          <img src={logoSrc(brandInfo)} alt="" className="h-9 w-9 rounded-lg object-contain" />
          <div className="hidden xl:block">
            <div className="font-semibold leading-tight">{brandInfo.productName}</div>
            <div className="text-xs text-sidebar-muted truncate">{user?.branchName ?? 'Hotel management'}</div>
          </div>
        </div>
        <nav className="flex-1 space-y-1 px-2 py-2">
          {items.map((item) => (
            <NavLink
              key={item.to}
              to={item.to}
              end={item.to === '/'}
              className={({ isActive }) =>
                cn('flex items-center gap-3 rounded-lg px-3 py-2.5 text-sm font-medium transition-colors', isActive ? 'bg-sidebar-active text-white' : 'text-sidebar-muted hover:bg-sidebar-active/60 hover:text-white')
              }
              title={item.label}
            >
              <item.icon className="h-5 w-5 shrink-0" />
              <span className="hidden xl:inline">{item.label}</span>
            </NavLink>
          ))}
        </nav>
        <div className="border-t border-white/10 p-2">
          <UserMenu />
        </div>
      </aside>

      {/* Main */}
      <div className="flex min-w-0 flex-1 flex-col">
        <header className="sticky top-0 z-30 flex h-14 items-center gap-2 border-b bg-background/80 px-3 backdrop-blur safe-top md:px-6">
          <img src={logoSrc(brandInfo)} alt="" className="h-8 w-8 rounded-md object-contain md:hidden" />
          <div className="font-semibold md:hidden">{brandInfo.shortName}</div>
          <div className="ml-auto flex items-center gap-1">
            <OnlineBadge />
            <InboxBell />
            <ThemeMenu />
            <div className="md:hidden"><UserMenu /></div>
          </div>
        </header>
        <main className="flex-1 px-3 py-4 pb-24 md:px-6 md:py-6 md:pb-6">
          <LicenceBanner />
          <Outlet />
        </main>
      </div>

      {/* Bottom tab bar (phones) */}
      <nav className="fixed inset-x-0 bottom-0 z-30 flex border-t bg-card safe-bottom md:hidden">
        {items.filter((i) => i.mobile).map((item) => (
          <NavLink
            key={item.to}
            to={item.to}
            end={item.to === '/'}
            className={({ isActive }) => cn('flex flex-1 flex-col items-center gap-1 py-2 text-[11px] font-medium', isActive ? 'text-accent' : 'text-muted-foreground')}
          >
            <item.icon className="h-5 w-5" />
            {item.label}
          </NavLink>
        ))}
      </nav>
    </div>
  )
}
