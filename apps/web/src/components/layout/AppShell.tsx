import { startDrafts } from '@/lib/drafts'
import { useEffect, useMemo, useRef, useState } from 'react'
import { Link, NavLink, Outlet, useNavigate } from 'react-router-dom'
import { logoSrc, useBranding } from '@/lib/branding'
import { LicenceBanner } from '@/features/platform/LicenceBanner'
import { LogOut, Moon, Sun, Monitor, Wifi, WifiOff, KeyRound, ChevronDown, RefreshCw, AlertTriangle, Menu, Search, X, CornerDownLeft } from 'lucide-react'
import { useSync } from '@/features/sync/engine'
import { NAV, PAGES, type NavItem } from '@/app/nav'
import { useSession } from '@/stores/session'
import { cn } from '@/lib/utils'
import { getTheme, setTheme, type Theme } from '@/lib/theme'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { get, post } from '@/lib/api'
import { useQuery } from '@tanstack/react-query'
import { stopHub } from '@/lib/signalr'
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

const initials = (name: string) => name.split(' ').filter(Boolean).map((p) => p[0]).slice(0, 2).join('').toUpperCase()

/** Avatar, name and role at the top right (the kit's account block); opens the account menu. */
function UserMenu() {
  const { user } = useSession()
  const logout = useLogout()
  const navigate = useNavigate()
  if (!user) return null
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <button className="flex items-center gap-3 rounded-full py-1 pl-1 pr-2 text-left hover:bg-secondary" aria-label="Account">
          <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-primary/15 text-sm font-extrabold text-primary">{initials(user.fullName)}</div>
          <div className="hidden min-w-0 lg:block">
            <div className="max-w-36 truncate text-sm font-bold leading-tight">{user.fullName}</div>
            <div className="max-w-36 truncate text-xs text-muted-foreground">{user.roles[0] ?? user.username}</div>
          </div>
          <ChevronDown className="hidden h-4 w-4 text-muted-foreground lg:block" />
        </button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-60">
        <DropdownMenuLabel>{user.username}{user.terminalCode ? ` · ${user.terminalCode}` : ''}{user.branchName ? ` · ${user.branchName}` : ''}</DropdownMenuLabel>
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

/** The product name in two tones, like the kit's logotype: the first word in the brand colour. */
function Wordmark({ name, className }: { name: string; className?: string }) {
  const [first, ...rest] = name.split(' ')
  return <span className={cn('text-xl font-extrabold tracking-tight', className)}><span className="text-primary">{first}</span>{rest.length ? <span> {rest.join(' ')}</span> : null}</span>
}

function NavItems({ items, compact, onNavigate }: { items: NavItem[]; compact: boolean; onNavigate?: () => void }) {
  return (
    <>
      {items.map((item) => (
        <NavLink key={item.to} to={item.to} end={item.to === '/'} title={item.label} onClick={onNavigate}
          className={({ isActive }) => cn('group relative flex items-center gap-3 rounded-lg py-2 text-sm font-semibold transition-colors', compact ? 'mx-3 justify-center px-0' : 'mx-4 px-4',
            isActive ? 'bg-sidebar-active text-white shadow-sm' : 'text-sidebar-foreground hover:bg-sidebar-hover')}>
          {({ isActive }) => (
            <>
              {isActive && <span className={cn('absolute top-0 h-full w-1.5 rounded-r-md bg-sidebar-active', compact ? '-left-3' : '-left-4')} aria-hidden />}
              <item.icon className={cn('h-5 w-5 shrink-0', !isActive && 'text-sidebar-muted group-hover:text-sidebar-foreground')} />
              {!compact && <span className="truncate">{item.label}</span>}
            </>
          )}
        </NavLink>
      ))}
    </>
  )
}

/** The menu: the main modules, then Settings and Sign out below a rule (as in the kit). */
function SideNav({ items, compact, onNavigate }: { items: NavItem[]; compact: boolean; onNavigate?: () => void }) {
  const brandInfo = useBranding()
  const logout = useLogout()
  const main = items.filter((i) => i.to !== '/settings')
  const settings = items.filter((i) => i.to === '/settings')
  return (
    <div className="flex h-full flex-col">
      <Link to="/" onClick={onNavigate} className={cn('flex h-[70px] shrink-0 items-center gap-2.5', compact ? 'justify-center' : 'px-6')}>
        <img src={logoSrc(brandInfo)} alt="" className="h-9 w-9 rounded-lg object-contain" />
        {!compact && <Wordmark name={brandInfo.productName} className="truncate" />}
      </Link>
      <nav className="flex-1 space-y-1 overflow-y-auto py-3">
        <NavItems items={main} compact={compact} onNavigate={onNavigate} />
      </nav>
      <div className="space-y-1 border-t border-sidebar-border py-3">
        <NavItems items={settings} compact={compact} onNavigate={onNavigate} />
        <button onClick={logout} title="Sign out" className={cn('flex w-[calc(100%-2rem)] items-center gap-3 rounded-lg py-2.5 text-sm font-semibold text-sidebar-foreground hover:bg-sidebar-hover', compact ? 'mx-3 w-[calc(100%-1.5rem)] justify-center' : 'mx-4 px-4')}>
          <LogOut className="h-5 w-5 text-sidebar-muted" />{!compact && 'Sign out'}
        </button>
      </div>
    </div>
  )
}

/** Header search: finds any page you may open (modules and their sections) and goes there. */
function PageSearch({ items, className, autoFocus, onDone }: { items: NavItem[]; className?: string; autoFocus?: boolean; onDone?: () => void }) {
  const has = useSession((s) => s.has)
  const navigate = useNavigate()
  const [q, setQ] = useState('')
  const [open, setOpen] = useState(false)
  const [sel, setSel] = useState(0)
  const ref = useRef<HTMLInputElement>(null)
  const pages = useMemo(() => {
    const visible = new Set(items.map((i) => i.to))
    return PAGES.filter((p) => (!p.permission || has(p.permission)) && (visible.has(p.to) || visible.has('/' + p.to.split('/')[1])))
  }, [items, has])
  const term = q.trim().toLowerCase()
  const hits = term ? pages.filter((p) => (p.label + ' ' + (p.area ?? '') + ' ' + (p.keywords ?? '')).toLowerCase().includes(term)).slice(0, 8) : []
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); ref.current?.focus() } }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [])
  const go = (to: string) => { navigate(to); setQ(''); setOpen(false); ref.current?.blur(); onDone?.() }
  return (
    <div className={cn('relative', className)}>
      <Search className="pointer-events-none absolute left-4 top-1/2 h-4 w-4 -translate-y-1/2 text-muted-foreground" />
      <input ref={ref} autoFocus={autoFocus} value={q} placeholder="Search pages" aria-label="Search pages"
        className="h-10 w-full rounded-full border border-border bg-field pl-11 pr-12 text-sm outline-none placeholder:text-muted-foreground focus:border-primary"
        onChange={(e) => { setQ(e.target.value); setSel(0); setOpen(true) }} onFocus={() => setOpen(true)} onBlur={() => setTimeout(() => setOpen(false), 150)}
        onKeyDown={(e) => {
          if (e.key === 'ArrowDown') { e.preventDefault(); setSel((s) => Math.min(s + 1, hits.length - 1)) }
          else if (e.key === 'ArrowUp') { e.preventDefault(); setSel((s) => Math.max(s - 1, 0)) }
          else if (e.key === 'Enter' && hits[sel]) go(hits[sel].to)
          else if (e.key === 'Escape') { setQ(''); ref.current?.blur(); onDone?.() }
        }} />
      <kbd className="pointer-events-none absolute right-4 top-1/2 hidden -translate-y-1/2 rounded border px-1.5 text-[10px] text-muted-foreground xl:block">Ctrl K</kbd>
      {open && term && (
        <div className="absolute inset-x-0 top-12 z-50 overflow-hidden rounded-xl border bg-popover p-1.5 shadow-xl">
          {hits.map((h, i) => (
            <button key={h.to} onMouseDown={(e) => { e.preventDefault(); go(h.to) }} onMouseEnter={() => setSel(i)}
              className={cn('flex w-full items-center gap-3 rounded-lg px-3 py-2 text-left text-sm', i === sel && 'bg-secondary')}>
              <h.icon className="h-4 w-4 shrink-0 text-muted-foreground" />
              <span className="min-w-0 flex-1 truncate"><span className="font-semibold">{h.label}</span>{h.area && <span className="text-muted-foreground"> · {h.area}</span>}</span>
              {i === sel && <CornerDownLeft className="h-3.5 w-3.5 text-muted-foreground" />}
            </button>
          ))}
          {hits.length === 0 && <div className="px-3 py-2 text-sm text-muted-foreground">No page matches "{q.trim()}".</div>}
        </div>
      )}
    </div>
  )
}

/**
 * Responsive shell (the kit's layout):
 *  - lg+ : white sidebar with labels (folds to an icon rail with the menu button), header with search and account
 *  - md  : icon rail
 *  - phones : header with the menu button (a drawer with every module) and a bottom tab bar
 */
export function AppShell() {
  useEffect(() => { startDrafts() }, [])
  const has = useSession((s) => s.has)
  const brandInfo = useBranding()
  const info = useQuery({ queryKey: ['system-info'], queryFn: () => get<{ cloudHub?: boolean }>('/api/system/info'), staleTime: 10 * 60_000 })
  const items = NAV.filter((n) => (!n.permission || has(n.permission)) && (!n.hubOnly || info.data?.cloudHub === true))
  const [folded, setFolded] = useState(() => { try { return localStorage.getItem('osampim.sidebar') === 'folded' } catch { return false } })
  const [drawer, setDrawer] = useState(false)
  const [searching, setSearching] = useState(false)
  const fold = () => {
    if (window.matchMedia('(max-width: 767px)').matches) { setDrawer(true); return }
    setFolded((f) => { try { localStorage.setItem('osampim.sidebar', f ? 'open' : 'folded') } catch { /* private mode */ } return !f })
  }

  return (
    <div className="flex min-h-dvh">
      {/* Sidebar / rail */}
      <aside className={cn('sticky top-0 hidden h-dvh shrink-0 border-r border-sidebar-border bg-sidebar text-sidebar-foreground safe-top md:block', folded ? 'w-[76px]' : 'w-[76px] lg:w-60')}>
        <div className="h-full lg:hidden"><SideNav items={items} compact /></div>
        <div className="hidden h-full lg:block"><SideNav items={items} compact={folded} /></div>
      </aside>

      {/* Drawer (phones) */}
      {drawer && (
        <div className="fixed inset-0 z-50 md:hidden" role="dialog" aria-modal="true" aria-label="Menu">
          <div className="absolute inset-0 bg-black/40" onClick={() => setDrawer(false)} />
          <div className="absolute inset-y-0 left-0 w-72 max-w-[85vw] bg-sidebar text-sidebar-foreground shadow-2xl safe-top">
            <button className="absolute right-3 top-5 rounded-full p-2 hover:bg-sidebar-hover" onClick={() => setDrawer(false)} aria-label="Close the menu"><X className="h-5 w-5" /></button>
            <SideNav items={items} compact={false} onNavigate={() => setDrawer(false)} />
          </div>
        </div>
      )}

      {/* Main */}
      <div className="flex min-w-0 flex-1 flex-col">
        <header className="sticky top-0 z-30 flex h-[70px] items-center gap-3 border-b border-sidebar-border bg-card px-3 safe-top md:px-6">
          <Button variant="ghost" size="icon" onClick={fold} aria-label="Menu"><Menu className="!size-5" /></Button>
          <Link to="/" className="flex items-center gap-2 md:hidden">
            <img src={logoSrc(brandInfo)} alt="" className="h-8 w-8 rounded-md object-contain" />
            <Wordmark name={brandInfo.shortName} className="text-lg" />
          </Link>
          <PageSearch items={items} className="hidden w-full max-w-sm md:block lg:max-w-md" />
          <div className="ml-auto flex items-center gap-1 sm:gap-2">
            <Button variant="ghost" size="icon" className="md:hidden" onClick={() => setSearching(true)} aria-label="Search pages"><Search /></Button>
            <OnlineBadge className="hidden sm:inline-flex" />
            <InboxBell />
            <ThemeMenu />
            <div className="mx-1 hidden h-8 w-px bg-border sm:block" />
            <UserMenu />
          </div>
        </header>
        {searching && (
          <div className="fixed inset-x-0 top-0 z-50 border-b bg-card p-3 shadow-lg safe-top md:hidden">
            <div className="flex items-center gap-2">
              <PageSearch items={items} className="flex-1" autoFocus onDone={() => setSearching(false)} />
              <Button variant="ghost" size="icon" onClick={() => setSearching(false)} aria-label="Close search"><X /></Button>
            </div>
          </div>
        )}
        <main className="flex-1 px-4 py-5 pb-24 md:px-8 md:py-7 md:pb-8">
          <LicenceBanner />
          <Outlet />
        </main>
      </div>

      {/* Bottom tab bar (phones) */}
      <nav className="fixed inset-x-0 bottom-0 z-30 flex border-t bg-card safe-bottom md:hidden">
        {items.filter((i) => i.mobile).map((item) => (
          <NavLink key={item.to} to={item.to} end={item.to === '/'}
            className={({ isActive }) => cn('flex flex-1 flex-col items-center gap-1 py-2 text-[11px] font-semibold', isActive ? 'text-primary' : 'text-muted-foreground')}>
            <item.icon className="h-5 w-5" />
            {item.label}
          </NavLink>
        ))}
      </nav>
    </div>
  )
}
