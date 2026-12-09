import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { CloudUpload, Link2, Unlink } from 'lucide-react'
import { del, get, post, put } from '@/lib/api'
import { formatDateTime } from '@/lib/utils'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import type { HubLink } from './types'

/** Settings → Cloud: this property reporting its figures to the owners' cloud hub. */
export function CloudLinkPage() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['cloud-link'], queryFn: () => get<HubLink>('/api/cloud/link'), refetchInterval: 60_000 })
  const [f, setF] = useState({ hubUrl: '', key: '' })
  const [confirm, setConfirm] = useState(false)
  const set = (l: HubLink) => qc.setQueryData(['cloud-link'], l)
  const link = useMutation({ mutationFn: () => put<HubLink>('/api/cloud/link', f), onSuccess: (l) => { set(l); setF({ hubUrl: '', key: '' }); toast.success(`Linked as ${l.siteName}`) }, onError: (e) => toast.error(e.message) })
  const push = useMutation({ mutationFn: () => post<HubLink>('/api/cloud/link/push'), onSuccess: (l) => { set(l); l.lastError ? toast.error(l.lastError) : toast.success('Sent') }, onError: (e) => toast.error(e.message) })
  const unlink = useMutation({ mutationFn: () => del('/api/cloud/link'), onSuccess: () => { qc.invalidateQueries({ queryKey: ['cloud-link'] }); setConfirm(false) }, onError: (e) => toast.error(e.message) })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const l = q.data!
  return (
    <>
      <PageHeader title="Cloud" description="Send this property's daily figures and health to your owners' cloud hub, so owners see every property in one place. Only figures leave this server; guests' and staff's details do not." />
      {l.linked ? (
        <Card className="max-w-2xl">
          <CardHeader className="flex-row items-start justify-between space-y-0">
            <div>
              <CardTitle className="flex items-center gap-2"><Link2 className="h-4 w-4" /> Reporting as {l.siteName}</CardTitle>
              <CardDescription>{l.hubCompany ? `${l.hubCompany} · ` : ''}<span className="font-mono">{l.hubUrl}</span></CardDescription>
            </div>
            {l.lastError ? <Badge variant="destructive">Not reaching the hub</Badge> : l.lastPushAt ? <Badge variant="success">Reporting</Badge> : <Badge variant="warning">Waiting</Badge>}
          </CardHeader>
          <CardContent className="space-y-2 text-sm">
            <div><span className="text-muted-foreground">Last sent:</span> {formatDateTime(l.lastPushAt)}</div>
            {l.backfillFrom && <div><span className="text-muted-foreground">Still sending earlier days from</span> {l.backfillFrom}</div>}
            {l.lastError && <div className="text-destructive">{formatDateTime(l.lastErrorAt)}: {l.lastError}</div>}
            <div><span className="text-muted-foreground">Linked by</span> {l.linkedByName}, {formatDateTime(l.linkedAt)}</div>
            <div className="flex flex-wrap gap-2 pt-2">
              <Button variant="outline" loading={push.isPending} onClick={() => push.mutate()}><CloudUpload /> Send now</Button>
              <Button variant="ghost" className="text-destructive" onClick={() => setConfirm(true)}><Unlink /> Stop reporting</Button>
            </div>
            <p className="pt-2 text-muted-foreground">To move to another hub or after the hub gave a new key, enter it below; the link is replaced.</p>
          </CardContent>
        </Card>
      ) : (
        <p className="mb-4 max-w-2xl text-sm text-muted-foreground">
          On the hub, open All properties → Properties → Add property. It shows a key once; enter the hub's address and that key here.
          {l.isHub && ' This server is itself a hub: link it to itself (http://localhost:5000) to see this property among the others.'}
        </p>
      )}
      <form className="mt-5 max-w-2xl space-y-3" onSubmit={(e) => { e.preventDefault(); link.mutate() }}>
        <Field label="Hub address"><Input required placeholder="https://owners.example.com" value={f.hubUrl} onChange={(e) => setF({ ...f, hubUrl: e.target.value })} /></Field>
        <Field label="Site key"><Input required placeholder="osk_…" className="font-mono" autoComplete="off" value={f.key} onChange={(e) => setF({ ...f, key: e.target.value })} /></Field>
        <Button type="submit" loading={link.isPending}><Link2 /> {l.linked ? 'Replace link' : 'Link to hub'}</Button>
      </form>
      {confirm && (
        <Dialog open onOpenChange={(o) => !o && setConfirm(false)}>
          <DialogContent title="Stop reporting to the hub?" description="This server stops sending its figures. The hub keeps what it already has and will show the property as not heard from.">
            <DialogFooter><Button variant="ghost" onClick={() => setConfirm(false)}>Keep reporting</Button><Button variant="destructive" loading={unlink.isPending} onClick={() => unlink.mutate()}>Stop</Button></DialogFooter>
          </DialogContent>
        </Dialog>
      )}
    </>
  )
}
