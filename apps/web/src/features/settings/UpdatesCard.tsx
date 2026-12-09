import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ArrowUpCircle, CheckCircle2, Loader2, RefreshCw } from 'lucide-react'
import { get, post } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { formatDateTime } from '@/lib/utils'

export interface UpdateState {
  current: string; feed?: string | null; checkedAt?: string | null
  available?: { version: string; url: string; notes?: string | null; published?: string | null; size?: number | null } | null
  error?: string | null; phase: 'idle' | 'downloading' | 'backing-up' | 'installing' | 'failed'; message?: string | null
  canInstall: boolean; cannotInstallReason?: string | null
}

const busy = (p: UpdateState['phase']) => p === 'downloading' || p === 'backing-up' || p === 'installing'

/** Sprint 5.4 — the server tells you when a new version is out; one click downloads it, backs up and installs it. */
export function UpdatesCard() {
  const qc = useQueryClient()
  const [confirm, setConfirm] = useState(false)
  const state = useQuery({
    queryKey: ['server-update'], queryFn: () => get<UpdateState>('/api/system/update'),
    refetchInterval: (q) => (q.state.data && busy(q.state.data.phase) ? 2000 : false), retry: (n) => n < 30,
  })
  const check = useMutation({
    mutationFn: () => post<UpdateState>('/api/system/update/check'),
    onSuccess: (s) => { qc.setQueryData(['server-update'], s); if (!s.error && !s.available) toast.success('This server is up to date') },
    onError: (e) => toast.error(e.message),
  })
  const install = useMutation({
    mutationFn: () => post<UpdateState>('/api/system/update/install'),
    onSuccess: (s) => { qc.setQueryData(['server-update'], s); setConfirm(false) },
    onError: (e) => toast.error(e.message),
  })

  const s = state.data
  if (!s) return null
  const a = s.available
  return (
    <Card className="mb-6">
      <CardHeader className="flex-row items-start justify-between space-y-0">
        <div>
          <CardTitle className="flex items-center gap-2"><ArrowUpCircle className="h-4 w-4" /> Updates</CardTitle>
          <CardDescription>This server runs version {s.current}.{s.checkedAt ? ` Last checked ${formatDateTime(s.checkedAt)}.` : ''}</CardDescription>
        </div>
        <Button variant="outline" onClick={() => check.mutate()} loading={check.isPending} disabled={busy(s.phase)}><RefreshCw /> Check now</Button>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {busy(s.phase) && <div className="flex items-center gap-2 rounded-lg bg-primary/10 px-4 py-3 font-semibold text-primary"><Loader2 className="h-4 w-4 animate-spin" /> {s.message}</div>}
        {s.phase === 'failed' && <div className="rounded-lg border border-destructive/40 bg-destructive/10 px-4 py-3 text-destructive">{s.message}</div>}
        {s.error && <div className="text-muted-foreground">{s.error}</div>}
        {!s.error && !a && s.checkedAt && !busy(s.phase) && <div className="flex items-center gap-2 text-success"><CheckCircle2 className="h-4 w-4" /> Up to date.</div>}
        {a && !busy(s.phase) && (
          <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border bg-field px-4 py-3">
            <div>
              <div className="font-bold">Version {a.version} is available{a.published ? ` (${formatDateTime(a.published)})` : ''}</div>
              {a.notes && <div className="mt-1 whitespace-pre-line text-muted-foreground">{a.notes}</div>}
              {!s.canInstall && <div className="mt-1 text-muted-foreground">{s.cannotInstallReason}</div>}
            </div>
            {s.canInstall && <Button onClick={() => setConfirm(true)}><ArrowUpCircle /> Update now</Button>}
          </div>
        )}
      </CardContent>
      <Dialog open={confirm} onOpenChange={setConfirm}>
        <DialogContent title={`Update to ${a?.version ?? ''}?`} description="The server downloads the new version, backs up the data, installs it and restarts.">
          <ul className="list-disc space-y-1 pl-5 text-sm text-muted-foreground">
            <li>Everyone is signed out for a minute or two while it restarts. Tills keep selling offline and send their sales when it is back.</li>
            <li>Settings and data are kept. If the backup fails, nothing is installed.</li>
            <li>Best done outside busy hours.</li>
          </ul>
          <DialogFooter>
            <Button variant="outline" onClick={() => setConfirm(false)}>Not now</Button>
            <Button onClick={() => install.mutate()} loading={install.isPending}>Update now</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </Card>
  )
}
