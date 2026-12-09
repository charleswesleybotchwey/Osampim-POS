import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Copy, KeyRound, Pencil, Plus, RotateCcw, Send, Trash2, Webhook as WebhookIcon } from 'lucide-react'
import { apiBase, del, get, post, put } from '@/lib/api'
import { formatDateTime } from '@/lib/utils'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import type { Branch } from '@/features/settings/types'
import { EVENTS, SCOPES, type ApiKey, type Delivery, type Webhook } from './types'

const copy = (s: string) => navigator.clipboard?.writeText(s).then(() => toast.success('Copied'), () => toast.error('Copy it by hand'))

function Secret({ title, value, note, onClose }: { title: string; value: string; note: string; onClose: () => void }) {
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={title} description={note}>
        <div className="flex gap-2"><Input readOnly className="font-mono text-xs" value={value} onFocus={(e) => e.target.select()} /><Button variant="outline" onClick={() => copy(value)}><Copy /> Copy</Button></div>
        <DialogFooter><Button onClick={onClose}>I have kept it</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function Ticks({ items, value, onChange }: { items: { key: string; label: string }[]; value: string[]; onChange: (v: string[]) => void }) {
  return (
    <div className="grid gap-1.5 sm:grid-cols-2">
      {items.map((i) => (
        <label key={i.key} className="flex items-start gap-2 text-sm">
          <input type="checkbox" className="mt-0.5" checked={value.includes(i.key)} onChange={(e) => onChange(e.target.checked ? [...value, i.key] : value.filter((v) => v !== i.key))} />
          <span>{i.label}<span className="block font-mono text-[11px] text-muted-foreground">{i.key}</span></span>
        </label>
      ))}
    </div>
  )
}

/** Settings → API & webhooks: keys for other systems to read and book, and addresses told about events as they happen. */
export function ApiPage() {
  return (
    <>
      <PageHeader title="API & webhooks" description="Connect a website, booking engine, accounting or BI tool. Keys let them call this server; webhooks tell them when something happens." />
      <KeysSection />
      <HooksSection />
    </>
  )
}

function KeysSection() {
  const qc = useQueryClient()
  const keys = useQuery({ queryKey: ['api-keys'], queryFn: () => get<ApiKey[]>('/api/platform/api-keys') })
  const branches = useQuery({ queryKey: ['branches'], queryFn: () => get<Branch[]>('/api/branches') })
  const [form, setForm] = useState<{ name: string; scopes: string[]; branchId: string; expiresOn: string } | null>(null)
  const [secret, setSecret] = useState<string | null>(null)
  const [revoking, setRevoking] = useState<ApiKey | null>(null)
  const create = useMutation({
    mutationFn: () => post<{ key: ApiKey; secret: string }>('/api/platform/api-keys', { name: form!.name, scopes: form!.scopes, branchId: form!.branchId || null, expiresOn: form!.expiresOn || null }),
    onSuccess: (r) => { qc.invalidateQueries({ queryKey: ['api-keys'] }); setForm(null); setSecret(r.secret) },
    onError: (e) => toast.error(e.message),
  })
  const revoke = useMutation({ mutationFn: (id: string) => post(`/api/platform/api-keys/${id}/revoke`), onSuccess: () => { qc.invalidateQueries({ queryKey: ['api-keys'] }); setRevoking(null); toast.success('Key revoked') }, onError: (e) => toast.error(e.message) })
  const branchName = (id: string | null) => (id ? branches.data?.find((b) => b.id === id)?.name ?? '—' : 'Main branch')
  return (
    <section className="mb-8">
      <div className="mb-3 flex items-end justify-between gap-3">
        <div>
          <h2 className="font-semibold">API keys</h2>
          <p className="text-sm text-muted-foreground">Address <code className="rounded bg-secondary px-1">{apiBase() || window.location.origin}/api/v1</code>, key in <code className="rounded bg-secondary px-1">Authorization: Bearer osp_…</code>. See docs/API.md.</p>
        </div>
        <Button onClick={() => setForm({ name: '', scopes: ['rooms.read'], branchId: '', expiresOn: '' })}><Plus /> New key</Button>
      </div>
      {keys.isLoading ? <Loading /> : keys.error ? <ErrorBox error={keys.error} /> : (
        <Table>
          <THead><TR><TH>Name</TH><TH>Key</TH><TH>May</TH><TH>Branch</TH><TH>Last used</TH><TH /></TR></THead>
          <TBody>
            {keys.data!.length === 0 && <EmptyRow colSpan={6}>No keys yet.</EmptyRow>}
            {keys.data!.map((k) => (
              <TR key={k.id} className={k.revokedAt ? 'opacity-50' : ''}>
                <TD className="font-medium">{k.name}<div className="text-xs font-normal text-muted-foreground">by {k.createdByName}, {formatDateTime(k.createdAt)}</div></TD>
                <TD className="font-mono text-xs">{k.prefix}…</TD>
                <TD><div className="flex max-w-xs flex-wrap gap-1">{k.scopes.map((s) => <Badge key={s} variant="secondary">{s}</Badge>)}</div></TD>
                <TD>{branchName(k.branchId)}</TD>
                <TD className="text-sm">{k.revokedAt ? <Badge variant="destructive">Revoked</Badge> : k.lastUsedAt ? formatDateTime(k.lastUsedAt) : 'Never'}{k.expiresOn && !k.revokedAt && <div className="text-xs text-muted-foreground">until {k.expiresOn}</div>}</TD>
                <TD className="text-right">{!k.revokedAt && <Button size="sm" variant="ghost" className="text-destructive" onClick={() => setRevoking(k)}>Revoke</Button>}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {form && (
        <Dialog open onOpenChange={(o) => !o && setForm(null)}>
          <DialogContent title="New API key" description="The key is shown once. Give each system its own key, with only what it needs.">
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); create.mutate() }}>
              <Field label="Name"><Input required autoFocus maxLength={128} placeholder="e.g. Hotel website" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field>
              <Field label="May"><Ticks items={SCOPES} value={form.scopes} onChange={(scopes) => setForm({ ...form, scopes })} /></Field>
              <div className="grid gap-3 sm:grid-cols-2">
                <Field label="Branch"><Select value={form.branchId} onChange={(e) => setForm({ ...form, branchId: e.target.value })}><option value="">Main branch</option>{branches.data?.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</Select></Field>
                <Field label="Valid until" hint="Empty: until revoked"><Input type="date" value={form.expiresOn} onChange={(e) => setForm({ ...form, expiresOn: e.target.value })} /></Field>
              </div>
              <DialogFooter><Button type="button" variant="ghost" onClick={() => setForm(null)}>Cancel</Button><Button type="submit" loading={create.isPending} disabled={form.scopes.length === 0}><KeyRound /> Create key</Button></DialogFooter>
            </form>
          </DialogContent>
        </Dialog>
      )}
      {secret && <Secret title="Your new API key" value={secret} note="Copy it into the other system now. Only a fingerprint is kept here, so it cannot be shown again." onClose={() => setSecret(null)} />}
      {revoking && (
        <Dialog open onOpenChange={(o) => !o && setRevoking(null)}>
          <DialogContent title={`Revoke ${revoking.name}?`} description="Calls with this key stop working at once. This cannot be undone; make a new key if needed.">
            <DialogFooter><Button variant="ghost" onClick={() => setRevoking(null)}>Keep it</Button><Button variant="destructive" loading={revoke.isPending} onClick={() => revoke.mutate(revoking.id)}>Revoke</Button></DialogFooter>
          </DialogContent>
        </Dialog>
      )}
    </section>
  )
}

function HooksSection() {
  const qc = useQueryClient()
  const hooks = useQuery({ queryKey: ['webhooks'], queryFn: () => get<Webhook[]>('/api/platform/webhooks') })
  const [form, setForm] = useState<{ id?: string; name: string; url: string; events: string[]; active: boolean } | null>(null)
  const [secret, setSecret] = useState<string | null>(null)
  const [log, setLog] = useState<Webhook | null>(null)
  const [deleting, setDeleting] = useState<Webhook | null>(null)
  const refresh = () => qc.invalidateQueries({ queryKey: ['webhooks'] })
  const save = useMutation({
    mutationFn: () => {
      const body = { name: form!.name, url: form!.url, events: form!.events, active: form!.active }
      return form!.id ? put(`/api/platform/webhooks/${form!.id}`, body) : post<{ secret: string }>('/api/platform/webhooks', body)
    },
    onSuccess: (r) => { refresh(); const created = !form!.id; setForm(null); if (created) setSecret((r as { secret: string }).secret); else toast.success('Webhook saved') },
    onError: (e) => toast.error(e.message),
  })
  const test = useMutation({ mutationFn: (id: string) => post(`/api/platform/webhooks/${id}/test`), onSuccess: () => toast.success('Test sent; it shows under Deliveries'), onError: (e) => toast.error(e.message) })
  const remove = useMutation({ mutationFn: (id: string) => del(`/api/platform/webhooks/${id}`), onSuccess: () => { refresh(); setDeleting(null) }, onError: (e) => toast.error(e.message) })
  return (
    <section>
      <div className="mb-3 flex items-end justify-between gap-3">
        <div>
          <h2 className="font-semibold">Webhooks</h2>
          <p className="text-sm text-muted-foreground">Each delivery is a signed POST: <code className="rounded bg-secondary px-1">X-Osampim-Signature: t=…,v1=HMAC-SHA256(secret, "t.body")</code>. Failed deliveries are retried for about nine hours; after 20 failures in a row the webhook is switched off.</p>
        </div>
        <Button onClick={() => setForm({ name: '', url: 'https://', events: ['reservation.changed'], active: true })}><Plus /> New webhook</Button>
      </div>
      {hooks.isLoading ? <Loading /> : hooks.error ? <ErrorBox error={hooks.error} /> : (
        <Table>
          <THead><TR><TH>Name</TH><TH>Address</TH><TH>Events</TH><TH>Last</TH><TH /></TR></THead>
          <TBody>
            {hooks.data!.length === 0 && <EmptyRow colSpan={5}>No webhooks yet.</EmptyRow>}
            {hooks.data!.map((h) => (
              <TR key={h.id}>
                <TD className="font-medium">{h.name}{!h.active && <Badge variant="secondary" className="ml-2">Off</Badge>}</TD>
                <TD className="max-w-[16rem] truncate font-mono text-xs" title={h.url}>{h.url}</TD>
                <TD><div className="flex max-w-xs flex-wrap gap-1">{h.events.map((e) => <Badge key={e} variant="secondary">{e}</Badge>)}</div></TD>
                <TD className="text-sm">
                  {h.lastFailureAt && (!h.lastSuccessAt || h.lastFailureAt > h.lastSuccessAt)
                    ? <span className="text-destructive" title={h.lastError ?? ''}>Failing ({h.failCount})</span>
                    : h.lastSuccessAt ? <span className="text-success">OK {formatDateTime(h.lastSuccessAt)}</span> : 'Nothing sent yet'}
                </TD>
                <TD className="whitespace-nowrap text-right">
                  <Button size="sm" variant="ghost" title="Send a test" onClick={() => test.mutate(h.id)}><Send /></Button>
                  <Button size="sm" variant="ghost" onClick={() => setLog(h)}>Deliveries</Button>
                  <Button size="sm" variant="ghost" title="Edit" onClick={() => setForm({ id: h.id, name: h.name, url: h.url, events: h.events, active: h.active })}><Pencil /></Button>
                  <Button size="sm" variant="ghost" title="Delete" className="text-destructive" onClick={() => setDeleting(h)}><Trash2 /></Button>
                </TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {form && (
        <Dialog open onOpenChange={(o) => !o && setForm(null)}>
          <DialogContent title={form.id ? 'Edit webhook' : 'New webhook'} description="The address must use https and be reachable from the internet.">
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
              <Field label="Name"><Input required autoFocus maxLength={128} placeholder="e.g. Accounting sync" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field>
              <Field label="Address"><Input required type="url" maxLength={512} className="font-mono text-xs" value={form.url} onChange={(e) => setForm({ ...form, url: e.target.value })} /></Field>
              <Field label="Send when"><Ticks items={EVENTS} value={form.events} onChange={(events) => setForm({ ...form, events })} /></Field>
              <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} /> On</label>
              <DialogFooter><Button type="button" variant="ghost" onClick={() => setForm(null)}>Cancel</Button><Button type="submit" loading={save.isPending} disabled={form.events.length === 0}><WebhookIcon /> {form.id ? 'Save' : 'Create webhook'}</Button></DialogFooter>
            </form>
          </DialogContent>
        </Dialog>
      )}
      {secret && <Secret title="Signing secret" value={secret} note="The receiving system uses this to check that deliveries came from here. It is shown once." onClose={() => setSecret(null)} />}
      {log && <Deliveries hook={log} onClose={() => setLog(null)} />}
      {deleting && (
        <Dialog open onOpenChange={(o) => !o && setDeleting(null)}>
          <DialogContent title={`Delete ${deleting.name}?`} description="Nothing more is sent to this address, and its delivery history is removed.">
            <DialogFooter><Button variant="ghost" onClick={() => setDeleting(null)}>Keep it</Button><Button variant="destructive" loading={remove.isPending} onClick={() => remove.mutate(deleting.id)}>Delete</Button></DialogFooter>
          </DialogContent>
        </Dialog>
      )}
    </section>
  )
}

function Deliveries({ hook, onClose }: { hook: Webhook; onClose: () => void }) {
  const q = useQuery({ queryKey: ['webhook-deliveries', hook.id], queryFn: () => get<Delivery[]>(`/api/platform/webhooks/${hook.id}/deliveries`), refetchInterval: 10_000 })
  const retry = useMutation({ mutationFn: (id: string) => post(`/api/platform/webhooks/deliveries/${id}/retry`), onSuccess: () => { q.refetch(); toast.success('Queued again') }, onError: (e) => toast.error(e.message) })
  const variant = (s: Delivery['status']): 'success' | 'destructive' | 'warning' => (s === 'Sent' ? 'success' : s === 'Failed' ? 'destructive' : 'warning')
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Deliveries to ${hook.name}`} description="The last 50." className="max-w-3xl">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
          <div className="max-h-[60vh] overflow-auto">
            <Table>
              <THead><TR><TH>Event</TH><TH>Status</TH><TH>When</TH><TH>Answer</TH><TH /></TR></THead>
              <TBody>
                {q.data!.length === 0 && <EmptyRow colSpan={5}>Nothing sent yet.</EmptyRow>}
                {q.data!.map((d) => (
                  <TR key={d.id}>
                    <TD className="font-mono text-xs">{d.event}</TD>
                    <TD><Badge variant={variant(d.status)}>{d.status}</Badge>{d.attempts > 1 && <span className="ml-1 text-xs text-muted-foreground">×{d.attempts}</span>}</TD>
                    <TD className="text-xs">{formatDateTime(d.sentAt ?? d.createdAt)}{d.status === 'Pending' && d.attempts > 0 && <div className="text-muted-foreground">next {formatDateTime(d.nextAttemptAt)}</div>}</TD>
                    <TD className="max-w-[14rem] truncate text-xs" title={d.lastError ?? ''}>{d.lastStatusCode ?? ''} {d.lastError ?? ''}</TD>
                    <TD>{d.status !== 'Sent' && <Button size="sm" variant="ghost" title="Send again" onClick={() => retry.mutate(d.id)}><RotateCcw /></Button>}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}
