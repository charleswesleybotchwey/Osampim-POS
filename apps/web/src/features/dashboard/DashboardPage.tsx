import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Store, MonitorSmartphone, Users, DatabaseBackup, Server, Boxes } from 'lucide-react'
import { PageHeader } from '@/components/ui/page'
import { Card, CardContent, CardHeader, CardTitle, CardDescription } from '@/components/ui/card'
import { Badge } from '@/components/ui/badge'
import { useSession } from '@/stores/session'
import { get } from '@/lib/api'
import type { Outlet, Terminal, Paged, User } from '@/features/settings/types'
import { formatDateTime } from '@/lib/utils'

type SystemInfo = { product: string; version: string; environment: string; deploymentMode: string; modules: string[]; serverTime: string }
type BackupStatus = { lastRunAt?: string | null; isStale: boolean; lastError?: string | null }

/**
 * Phase 1 dashboard: shows live configuration and system health only. Revenue, occupancy, stock and vendor tiles
 * are added by the sprints that make those numbers real (blueprint area 02).
 */
export function DashboardPage() {
  const user = useSession((s) => s.user)
  const has = useSession((s) => s.has)
  const canOrg = has('org.view')
  const info = useQuery({ queryKey: ['system-info'], queryFn: () => get<SystemInfo>('/api/system/info') })
  const outlets = useQuery({ queryKey: ['outlets'], enabled: canOrg, queryFn: () => get<Outlet[]>('/api/outlets') })
  const terminals = useQuery({ queryKey: ['terminals'], enabled: canOrg, queryFn: () => get<Terminal[]>('/api/terminals') })
  const users = useQuery({ queryKey: ['users', '', false], enabled: has('identity.users.view'), queryFn: () => get<Paged<User>>('/api/users', { pageSize: 1 }) })
  const backups = useQuery({ queryKey: ['backups'], enabled: has('system.backups.manage'), queryFn: () => get<BackupStatus>('/api/system/backups') })
  const stockAlerts = useQuery({ queryKey: ['inv-alerts'], enabled: has('inventory.view'), queryFn: () => get<{ lowStock: unknown[]; expiring: unknown[]; negativeCount: number }>('/api/inventory/alerts') })

  const hour = new Date().getHours()
  const greeting = hour < 12 ? 'Good morning' : hour < 17 ? 'Good afternoon' : 'Good evening'
  const tenMinAgo = Date.now() - 10 * 60 * 1000
  const onlineTerminals = terminals.data?.filter((t) => t.lastSeenAt && new Date(t.lastSeenAt).getTime() > tenMinAgo).length

  const tiles = [
    has('inventory.view') && { label: 'Stock alerts', value: stockAlerts.data ? String(stockAlerts.data.lowStock.length + stockAlerts.data.expiring.length + stockAlerts.data.negativeCount) : '…', icon: Boxes, to: '/inventory/stock', warn: !!stockAlerts.data && stockAlerts.data.lowStock.length + stockAlerts.data.negativeCount > 0 },
    canOrg && { label: 'Active outlets', value: outlets.data ? String(outlets.data.filter((o) => o.isActive).length) : '…', icon: Store, to: '/settings/outlets' },
    canOrg && { label: 'Terminals online', value: terminals.data ? `${onlineTerminals} / ${terminals.data.length}` : '…', icon: MonitorSmartphone, to: '/settings/terminals' },
    has('identity.users.view') && { label: 'Active users', value: users.data ? String(users.data.totalCount) : '…', icon: Users, to: '/settings/users' },
    has('system.backups.manage') && { label: 'Last backup', value: backups.data ? (backups.data.lastRunAt ? formatDateTime(backups.data.lastRunAt) : 'Never') : '…', icon: DatabaseBackup, to: '/settings/system', warn: backups.data?.isStale },
  ].filter(Boolean) as { label: string; value: string; icon: typeof Store; to: string; warn?: boolean }[]

  return (
    <>
      <PageHeader title={`${greeting}, ${user?.fullName.split(' ')[0] ?? ''}`} description={[user?.branchName, user?.outletName, user?.terminalCode].filter(Boolean).join(' · ') || 'Back office'} />
      {tiles.length > 0 && (
        <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          {tiles.map((t) => (
            <Link key={t.label} to={t.to}>
              <Card className="h-full transition hover:border-accent">
                <CardHeader className="flex-row items-center justify-between space-y-0 pb-2">
                  <CardDescription>{t.label}</CardDescription>
                  <t.icon className="h-4 w-4 text-muted-foreground" />
                </CardHeader>
                <CardContent>
                  <div className="text-2xl font-semibold">{t.value}</div>
                  {t.warn && <Badge variant="warning" className="mt-2">{t.label === 'Stock alerts' ? 'Needs attention' : 'Backup overdue'}</Badge>}
                </CardContent>
              </Card>
            </Link>
          ))}
        </div>
      )}
      <div className="mt-6 grid gap-4 lg:grid-cols-2">
        <Card>
          <CardHeader>
            <CardTitle className="flex items-center gap-2"><Server className="h-4 w-4" /> Server</CardTitle>
            <CardDescription>Connection and deployment details</CardDescription>
          </CardHeader>
          <CardContent className="text-sm">
            {info.data ? (
              <dl className="grid grid-cols-2 gap-y-2">
                <dt className="text-muted-foreground">Version</dt><dd>{info.data.version}</dd>
                <dt className="text-muted-foreground">Mode</dt><dd>{info.data.deploymentMode}</dd>
                <dt className="text-muted-foreground">Environment</dt><dd>{info.data.environment}</dd>
                <dt className="text-muted-foreground">Modules</dt><dd>{info.data.modules.join(', ')}</dd>
              </dl>
            ) : info.error ? <span className="text-destructive">Server unreachable — working offline.</span> : 'Loading…'}
          </CardContent>
        </Card>
        {canOrg && (
          <Card>
            <CardHeader>
              <CardTitle>Getting started</CardTitle>
              <CardDescription>Set up the property before the POS sprint goes live</CardDescription>
            </CardHeader>
            <CardContent className="text-sm space-y-2">
              <p>1. Fill in the company details and tax numbers under <Link className="underline" to="/settings/company">Settings → Company</Link>.</p>
              <p>2. Create the outlets you operate and register each device as a <Link className="underline" to="/settings/terminals">terminal</Link>.</p>
              <p>3. Add staff <Link className="underline" to="/settings/users">users</Link> with roles and PINs.</p>
              <p>4. Confirm the <Link className="underline" to="/settings/taxes">tax components</Link> match your GRA registration.</p>
            </CardContent>
          </Card>
        )}
      </div>
    </>
  )
}
