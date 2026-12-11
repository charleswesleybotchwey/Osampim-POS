import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { DatabaseBackup, Play } from 'lucide-react'
import { get, post } from '@/lib/api'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Card, CardContent, CardHeader, CardTitle, CardDescription } from '@/components/ui/card'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { formatDateTime } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { BusinessRules } from './BusinessRules'
import { UpdatesCard } from './UpdatesCard'
import { RemoteAccessCard } from './RemoteAccessCard'

type BackupStatus = { lastRunAt?: string | null; nextRunAt?: string | null; lastFile?: string | null; lastError?: string | null; isStale: boolean
  offsiteTarget?: string | null; encrypted?: boolean; lastOffsiteAt?: string | null; lastOffsiteFile?: string | null; lastOffsiteBytes?: number | null; offsiteError?: string | null }
type AuditLog = { id: number; occurredAt: string; username?: string | null; module: string; entityType: string; entityId: string; operation: string; reason?: string | null }
type Paged<T> = { items: T[]; totalCount: number }

export function SystemPage() {
  const qc = useQueryClient()
  const canAudit = useSession((s) => s.has('system.audit.view'))
  const canUpdate = useSession((s) => s.has('system.update'))
  const canDevices = useSession((s) => s.has('org.terminals.manage'))
  const backups = useQuery({ queryKey: ['backups'], queryFn: () => get<BackupStatus>('/api/system/backups') })
  const audit = useQuery({ queryKey: ['audit'], enabled: canAudit, queryFn: () => get<Paged<AuditLog>>('/api/system/audit', { pageSize: 50 }) })
  const run = useMutation({
    mutationFn: () => post<{ file: string }>('/api/system/backups/run'),
    onSuccess: (r) => { toast.success(`Backup written: ${r.file}`); qc.invalidateQueries({ queryKey: ['backups'] }) },
    onError: (e) => toast.error(e.message),
  })
  const test = useMutation({
    mutationFn: () => post('/api/system/backups/test-offsite'),
    onSuccess: () => toast.success('The off-site destination accepted an encrypted test file'),
    onError: (e) => toast.error(e.message),
  })

  if (backups.isLoading) return <Loading />
  if (backups.error) return <ErrorBox error={backups.error} />
  const b = backups.data!

  return (
    <>
      <PageHeader title="System" description="Updates, business rules, backups and the audit trail." />
      {canUpdate && <UpdatesCard />}
      {canDevices && <RemoteAccessCard />}
      <BusinessRules />
      <Card className="mb-6">
        <CardHeader className="flex-row items-start justify-between space-y-0">
          <div>
            <CardTitle className="flex items-center gap-2"><DatabaseBackup className="h-4 w-4" /> Database backups</CardTitle>
            <CardDescription>Nightly pg_dump on the server, and an encrypted copy off the property when an off-site destination is set (see DEPLOYMENT.md).</CardDescription>
          </div>
          <Button onClick={() => run.mutate()} loading={run.isPending}><Play /> Back up now</Button>
        </CardHeader>
        <CardContent className="grid gap-2 text-sm sm:grid-cols-2">
          <div><span className="text-muted-foreground">Last backup:</span> {formatDateTime(b.lastRunAt)} {b.isStale ? <Badge variant="warning">Stale</Badge> : <Badge variant="success">OK</Badge>}</div>
          <div><span className="text-muted-foreground">Next scheduled:</span> {formatDateTime(b.nextRunAt)}</div>
          <div className="sm:col-span-2"><span className="text-muted-foreground">Last file:</span> <span className="font-mono text-xs">{b.lastFile ?? '—'}</span></div>
          {b.lastError && <div className="sm:col-span-2 text-destructive">{b.lastError}</div>}
          <div className="border-t pt-2 sm:col-span-2">
            <span className="text-muted-foreground">Off-site copy:</span>{' '}
            {b.offsiteTarget ? <>{b.encrypted ? <Badge variant="success">Encrypted</Badge> : <Badge variant="destructive">No passphrase</Badge>} to {b.offsiteTarget}, last {formatDateTime(b.lastOffsiteAt)}
              {b.lastOffsiteBytes ? ` (${(b.lastOffsiteBytes / 1048576).toFixed(1)} MB)` : ''}</> : <Badge variant="warning">Not set up: backups stay on this server only</Badge>}
            {b.offsiteTarget && <Button size="sm" variant="ghost" className="ml-2" loading={test.isPending} onClick={() => test.mutate()}>Test</Button>}
          </div>
          {b.offsiteError && <div className="sm:col-span-2 text-destructive">Off-site: {b.offsiteError}</div>}
        </CardContent>
      </Card>

      {canAudit && (
        <>
          <h2 className="mb-2 text-lg font-semibold">Recent audit entries</h2>
          <Table>
            <THead><TR><TH>When</TH><TH>User</TH><TH>Module</TH><TH>Entity</TH><TH>Operation</TH><TH>Reason</TH></TR></THead>
            <TBody>
              {audit.data?.items.map((a) => (
                <TR key={a.id}>
                  <TD className="whitespace-nowrap text-muted-foreground">{formatDateTime(a.occurredAt)}</TD>
                  <TD>{a.username ?? 'system'}</TD>
                  <TD>{a.module}</TD>
                  <TD className="font-mono text-xs">{a.entityType} <span className="text-muted-foreground">{a.entityId.slice(0, 8)}</span></TD>
                  <TD><Badge variant={a.operation === 'Insert' ? 'success' : a.operation.includes('Delete') ? 'destructive' : 'secondary'}>{a.operation}</Badge></TD>
                  <TD className="text-muted-foreground">{a.reason ?? ''}</TD>
                </TR>
              ))}
              {audit.data?.items.length === 0 && <EmptyRow colSpan={6} />}
            </TBody>
          </Table>
        </>
      )}
    </>
  )
}
