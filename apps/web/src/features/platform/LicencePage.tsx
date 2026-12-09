import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Check, KeyRound, Minus } from 'lucide-react'
import { get, put } from '@/lib/api'
import { formatDateTime } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Textarea } from '@/components/ui/input'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import type { Licence, LicenceStatus } from './types'

const STATUS: Record<LicenceStatus, { label: string; variant: 'success' | 'warning' | 'destructive' | 'secondary' }> = {
  Active: { label: 'Licensed', variant: 'success' },
  Trial: { label: 'Trial', variant: 'warning' },
  Grace: { label: 'Renewal overdue', variant: 'warning' },
  Expired: { label: 'Expired', variant: 'destructive' },
  TrialEnded: { label: 'Trial ended', variant: 'destructive' },
  Invalid: { label: 'Not valid', variant: 'destructive' },
}

const LIMITS: { key: 'branches' | 'users' | 'terminals'; label: string }[] = [
  { key: 'branches', label: 'Branches' },
  { key: 'users', label: 'Active users' },
  { key: 'terminals', label: 'Tills and devices' },
]

/** Settings → Licence: plan, modules, limits against what is in use, and installing a licence from Osampim. */
export function LicencePage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has)('system.licence.manage')
  const q = useQuery({ queryKey: ['licence'], queryFn: () => get<Licence>('/api/platform/licence') })
  const [text, setText] = useState('')
  const install = useMutation({
    mutationFn: () => put<Licence>('/api/platform/licence', { licence: text }),
    onSuccess: (l) => { qc.setQueryData(['licence'], l); qc.invalidateQueries({ queryKey: ['branding'] }); setText(''); toast.success(`Licence installed: ${l.plan} for ${l.customer}`) },
    onError: (e) => toast.error(e.message),
  })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const l = q.data!
  const s = STATUS[l.status]
  return (
    <>
      <PageHeader title="Licence" description="What this installation may use. Selling, stock, reports and guests' check-out and payments always keep working; other modules need the licence." />
      <div className="grid gap-4 lg:grid-cols-[1fr_1fr]">
        <Card>
          <CardHeader className="flex-row items-start justify-between space-y-0">
            <div>
              <CardTitle className="capitalize">{l.plan}</CardTitle>
              <CardDescription>{l.customer ?? 'No licence installed'}{l.licenceId ? ` · ${l.licenceId}` : ''}</CardDescription>
            </div>
            <Badge variant={s.variant}>{s.label}</Badge>
          </CardHeader>
          <CardContent className="space-y-3 text-sm">
            <p>{l.message}</p>
            {l.expires && <div><span className="text-muted-foreground">{l.status === 'Trial' || l.status === 'TrialEnded' ? 'Trial ends' : 'Valid until'}</span> {new Date(l.expires).toLocaleDateString('en-GH', { day: 'numeric', month: 'long', year: 'numeric' })}</div>}
            {l.licenceInstalledAt && <div className="text-muted-foreground">Installed by {l.licenceInstalledByName}, {formatDateTime(l.licenceInstalledAt)}</div>}
            {!l.enforced && <p className="text-muted-foreground">Limits are not enforced on this server (Licensing:Enforce is off).</p>}
            <table className="w-full">
              <thead><tr className="text-left text-xs text-muted-foreground"><th className="py-1 font-medium">Limit</th><th className="py-1 text-right font-medium">In use</th><th className="py-1 text-right font-medium">Allowed</th></tr></thead>
              <tbody>
                {LIMITS.map((x) => {
                  const max = l.limits[x.key]; const used = l.inUse[x.key] ?? 0
                  return (
                    <tr key={x.key} className="border-t">
                      <td className="py-1.5">{x.label}</td>
                      <td className={`py-1.5 text-right tabular-nums ${max > 0 && used >= max ? 'font-semibold text-destructive' : ''}`}>{used}</td>
                      <td className="py-1.5 text-right tabular-nums">{max > 0 ? max : 'No limit'}</td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </CardContent>
        </Card>
        <Card>
          <CardHeader><CardTitle>Modules</CardTitle><CardDescription>Included in this licence</CardDescription></CardHeader>
          <CardContent>
            <ul className="grid gap-1.5 text-sm sm:grid-cols-2">
              {l.allFeatures.map((f) => (
                <li key={f.key} className={`flex items-center gap-2 ${f.included ? '' : 'text-muted-foreground'}`}>
                  {f.included ? <Check className="h-4 w-4 text-success" /> : <Minus className="h-4 w-4" />} {f.name}
                </li>
              ))}
            </ul>
          </CardContent>
        </Card>
      </div>
      {can && (
        <form className="mt-6 max-w-3xl space-y-3" onSubmit={(e) => { e.preventDefault(); install.mutate() }}>
          <h2 className="font-semibold">Install a licence</h2>
          <p className="text-sm text-muted-foreground">Paste the licence Osampim sent you (it starts with OSL1.). It is checked on this server; no internet connection is needed. The new licence replaces the current one.</p>
          <Textarea required rows={4} className="font-mono text-xs" placeholder="OSL1.eyJ…" value={text} onChange={(e) => setText(e.target.value)} spellCheck={false} />
          <Button type="submit" loading={install.isPending} disabled={!text.trim()}><KeyRound /> Install licence</Button>
        </form>
      )}
    </>
  )
}
