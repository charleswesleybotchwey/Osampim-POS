import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Copy, KeyRound, Plus, Send, Trash2 } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Card } from '@/components/ui/card'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import type { RatePlan, RoomType } from '@/features/frontdesk/types'
import { copy, fmtWhen, publicBase, useSite } from './shared'
import type { Channel, ChannelLog, ChannelSecrets, Mapping, MappingKind, Push } from './types'

const SOURCES = [{ v: 'BookingCom', l: 'Booking.com' }, { v: 'Expedia', l: 'Expedia' }, { v: 'Airbnb', l: 'Airbnb' }, { v: 'TravelAgent', l: 'Travel agent' }, { v: 'Other', l: 'Other channel manager' }]
type Form = { name: string; source: string; webhookUrl: string; pushAvailability: boolean; pushReservations: boolean; horizonDays: number; isActive: boolean }

export function ChannelsPage() {
  const site = useSite()
  const list = useQuery({ queryKey: ['portal-channels'], queryFn: () => get<Channel[]>('/api/portal/channels') })
  const [edit, setEdit] = useState<{ id?: string; form: Form } | null>(null)
  const [secrets, setSecrets] = useState<ChannelSecrets | null>(null)
  const [maps, setMaps] = useState<Channel | null>(null)
  const [activity, setActivity] = useState<Channel | null>(null)
  const blank: Form = { name: '', source: 'BookingCom', webhookUrl: '', pushAvailability: true, pushReservations: true, horizonDays: 365, isActive: true }
  const api = `${publicBase(site.data)}/api/channel/v1`
  return (
    <>
      <PageHeader title="Channel manager" description="Connect a channel manager (or an OTA's own connection) so rooms sold on Booking.com, Expedia and others arrive as reservations, and they always see your current availability and online rates."
        actions={<Button onClick={() => setEdit({ form: blank })}><Plus />Connect a channel</Button>} />
      <Card className="mb-4 p-4 text-sm">
        <div className="font-medium">For the channel manager's set-up</div>
        <p className="mt-1 text-muted-foreground">API address <code className="rounded bg-secondary px-1">{api}</code> with the key in the <code>X-Api-Key</code> header: <code>GET /products</code> (room and rate codes), <code>GET /ari?from=&amp;to=</code> (availability and rates per night), <code>POST /reservations</code> (new, modify, cancel). Our webhooks are signed: <code>X-Osampim-Signature: t=…,v1=HMAC-SHA256(secret, "t.body")</code>. See docs/API.md.</p>
      </Card>
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <Table>
          <THead><TR><TH>Connection</TH><TH>Key</TH><TH>Pushes</TH><TH>Last activity</TH><TH /></TR></THead>
          <TBody>
            {list.data!.length === 0 && <EmptyRow colSpan={5}>No channel connected.</EmptyRow>}
            {list.data!.map((c) => (
              <TR key={c.id} className={c.isActive ? '' : 'opacity-60'}>
                <TD><div className="font-medium">{c.name}</div><div className="text-xs text-muted-foreground">{SOURCES.find((s) => s.v === c.source)?.l ?? c.source}{c.isActive ? '' : ', switched off'}</div></TD>
                <TD className="font-mono text-xs">{c.keyPrefix}…</TD>
                <TD className="text-sm">{c.webhookUrl ? [c.pushAvailability && 'availability', c.pushReservations && 'bookings'].filter(Boolean).join(' and ') || 'off' : 'no webhook'}
                  {c.pendingPushes > 0 && <Badge variant="secondary" className="ml-1">{c.pendingPushes} waiting</Badge>}{c.failedPushes > 0 && <Badge variant="destructive" className="ml-1">{c.failedPushes} failed</Badge>}
                  {c.lastError && <div className="max-w-xs truncate text-xs text-destructive" title={c.lastError}>{c.lastError}</div>}</TD>
                <TD className="text-xs">In: {fmtWhen(c.lastInboundAt)}<br />Out: {fmtWhen(c.lastPushAt)}</TD>
                <TD className="space-x-1 whitespace-nowrap text-right">
                  <Button size="sm" variant="ghost" onClick={() => setMaps(c)}>Codes</Button>
                  <Button size="sm" variant="ghost" onClick={() => setActivity(c)}>Activity</Button>
                  <Button size="sm" variant="ghost" onClick={() => setEdit({ id: c.id, form: { name: c.name, source: c.source, webhookUrl: c.webhookUrl ?? '', pushAvailability: c.pushAvailability, pushReservations: c.pushReservations, horizonDays: c.horizonDays, isActive: c.isActive } })}>Edit</Button>
                </TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {edit && <ChannelDialog edit={edit} onClose={() => setEdit(null)} onSecrets={(s) => { setEdit(null); setSecrets(s) }} />}
      {secrets && <SecretsDialog s={secrets} onClose={() => setSecrets(null)} />}
      {maps && <MappingsDialog c={maps} onClose={() => setMaps(null)} />}
      {activity && <ActivityDialog c={activity} onClose={() => setActivity(null)} />}
    </>
  )
}

function ChannelDialog({ edit, onClose, onSecrets }: { edit: { id?: string; form: Form }; onClose: () => void; onSecrets: (s: ChannelSecrets) => void }) {
  const qc = useQueryClient()
  const [f, setF] = useState(edit.form)
  const body = { ...f, webhookUrl: f.webhookUrl || null }
  const save = useMutation({
    mutationFn: (): Promise<Channel | ChannelSecrets> => (edit.id ? put<Channel>(`/api/portal/channels/${edit.id}`, body) : post<ChannelSecrets>('/api/portal/channels', body)),
    onSuccess: (r) => { qc.invalidateQueries({ queryKey: ['portal-channels'] }); if ('apiKey' in r) onSecrets(r as ChannelSecrets); else { toast.success('Saved'); onClose() } },
    onError: (e) => toast.error(e.message),
  })
  const rotate = useMutation({
    mutationFn: () => post<ChannelSecrets>(`/api/portal/channels/${edit.id}/rotate`),
    onSuccess: (r) => { qc.invalidateQueries({ queryKey: ['portal-channels'] }); onSecrets(r) }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={edit.id ? 'Channel connection' : 'Connect a channel'} className="max-w-xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Name"><Input required maxLength={64} placeholder="e.g. SiteMinder" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
            <Field label="Bookings come from" hint="Shown as the booking source on reservations."><Select value={f.source} onChange={(e) => setF({ ...f, source: e.target.value })}>{SOURCES.map((s) => <option key={s.v} value={s.v}>{s.l}</option>)}</Select></Field>
          </div>
          <Field label="Webhook address" hint="Where we send changes. Leave empty if the channel only calls us."><Input type="url" maxLength={512} placeholder="https://…" value={f.webhookUrl} onChange={(e) => setF({ ...f, webhookUrl: e.target.value })} /></Field>
          <SwitchField label="Send availability and rates when they change" checked={f.pushAvailability} onCheckedChange={(v) => setF({ ...f, pushAvailability: v })} />
          <SwitchField label="Send booking changes made here" hint="Bookings made on the website or at the desk." checked={f.pushReservations} onCheckedChange={(v) => setF({ ...f, pushReservations: v })} />
          <Field label="Days ahead to send"><Input type="number" min={30} max={400} className="w-28" value={f.horizonDays} onChange={(e) => setF({ ...f, horizonDays: Number(e.target.value) })} /></Field>
          <SwitchField label="Connected" checked={f.isActive} onCheckedChange={(v) => setF({ ...f, isActive: v })} />
          <DialogFooter>
            {edit.id && <Button type="button" variant="outline" loading={rotate.isPending} onClick={() => { if (confirm('Make a new API key and webhook secret? The old key stops working at once.')) rotate.mutate() }}><KeyRound />New key</Button>}
            <Button type="submit" loading={save.isPending}>{edit.id ? 'Save' : 'Connect'}</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function SecretsDialog({ s, onClose }: { s: ChannelSecrets; onClose: () => void }) {
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Give these to the channel manager" description="They are shown only now. If they are lost, make a new key.">
        <Field label="API key"><div className="flex gap-2"><Input readOnly className="font-mono text-xs" value={s.apiKey} /><Button type="button" variant="outline" onClick={() => copy(s.apiKey, 'Key copied')}><Copy /></Button></div></Field>
        <Field label="Webhook secret" hint="Checks that our webhook calls are genuine."><div className="flex gap-2"><Input readOnly className="font-mono text-xs" value={s.webhookSecret} /><Button type="button" variant="outline" onClick={() => copy(s.webhookSecret, 'Secret copied')}><Copy /></Button></div></Field>
        <DialogFooter><Button onClick={onClose}>Done</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function MappingsDialog({ c, onClose }: { c: Channel; onClose: () => void }) {
  const qc = useQueryClient()
  const types = useQuery({ queryKey: ['fd-room-types'], queryFn: () => get<RoomType[]>('/api/frontdesk/room-types') })
  const plans = useQuery({ queryKey: ['fd-rate-plans'], queryFn: () => get<RatePlan[]>('/api/frontdesk/rate-plans') })
  const current = useQuery({ queryKey: ['portal-maps', c.id], queryFn: () => get<Mapping[]>(`/api/portal/channels/${c.id}/mappings`) })
  const [rows, setRows] = useState<{ kind: MappingKind; externalCode: string; internalId: string }[] | null>(null)
  const list = rows ?? current.data?.map((m) => ({ kind: m.kind, externalCode: m.externalCode, internalId: m.internalId })) ?? []
  const online = (plans.data ?? []).filter((p) => p.isOnline && p.isActive)
  const save = useMutation({
    mutationFn: () => put<Mapping[]>(`/api/portal/channels/${c.id}/mappings`, list.filter((r) => r.externalCode.trim() && r.internalId)),
    onSuccess: () => { toast.success('Codes saved; availability will be sent again'); qc.invalidateQueries({ queryKey: ['portal-maps', c.id] }); onClose() }, onError: (e) => toast.error(e.message),
  })
  const set = (i: number, p: Partial<(typeof list)[number]>) => setRows(list.map((r, j) => (j === i ? { ...r, ...p } : r)))
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Codes for ${c.name}`} description="The channel's own code for each room type and rate. Without any, the channel uses our codes. With room codes set, only those room types are sent." className="max-w-2xl">
        {current.isLoading || types.isLoading || plans.isLoading ? <Loading /> : (
          <div className="space-y-2">
            {list.map((r, i) => (
              <div key={i} className="grid grid-cols-[7rem_1fr_1fr_auto] gap-2">
                <Select value={r.kind} onChange={(e) => set(i, { kind: e.target.value as MappingKind, internalId: '' })}><option value="Room">Room type</option><option value="Rate">Rate</option></Select>
                <Input placeholder="Channel's code" value={r.externalCode} onChange={(e) => set(i, { externalCode: e.target.value })} />
                <Select value={r.internalId} onChange={(e) => set(i, { internalId: e.target.value })}>
                  <option value="">Ours…</option>
                  {r.kind === 'Room' ? types.data?.filter((t) => t.isActive).map((t) => <option key={t.id} value={t.id}>{t.code} · {t.name}</option>) : online.map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
                </Select>
                <Button type="button" variant="ghost" size="icon" onClick={() => setRows(list.filter((_, j) => j !== i))} aria-label="Remove"><Trash2 /></Button>
              </div>
            ))}
            {online.length === 0 && <p className="text-sm text-warning">No rate plan is sold online yet. Mark one "Sell online" under Front desk → Rate plans.</p>}
            <Button type="button" variant="outline" size="sm" onClick={() => setRows([...list, { kind: 'Room', externalCode: '', internalId: '' }])}><Plus />Add a code</Button>
          </div>
        )}
        <DialogFooter><Button loading={save.isPending} onClick={() => save.mutate()}>Save codes</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function ActivityDialog({ c, onClose }: { c: Channel; onClose: () => void }) {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['portal-activity', c.id], queryFn: () => get<{ pushes: Push[]; inbound: ChannelLog[] }>(`/api/portal/channels/${c.id}/activity`), refetchInterval: 15_000 })
  const refresh = () => { qc.invalidateQueries({ queryKey: ['portal-activity', c.id] }); qc.invalidateQueries({ queryKey: ['portal-channels'] }) }
  const test = useMutation({ mutationFn: () => post<{ ok: boolean; statusCode: number | null; message: string }>(`/api/portal/channels/${c.id}/test`), onSuccess: (r) => (r.ok ? toast.success(`Webhook answered: ${r.message}`) : toast.error(r.message)), onError: (e) => toast.error(e.message) })
  const push = useMutation({ mutationFn: () => post(`/api/portal/channels/${c.id}/push`, { from: null, to: null }), onSuccess: () => { toast.success('Full availability queued'); refresh() }, onError: (e) => toast.error(e.message) })
  const retry = useMutation({ mutationFn: (id: string) => post(`/api/portal/pushes/${id}/retry`), onSuccess: refresh, onError: (e) => toast.error(e.message) })
  const run = useMutation({ mutationFn: () => post('/api/portal/run-now'), onSuccess: refresh, onError: (e) => toast.error(e.message) })
  const V = { Pending: 'secondary', Sent: 'success', Failed: 'destructive' } as const
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`${c.name}: activity`} className="max-w-3xl">
        <div className="flex flex-wrap gap-2">
          <Button size="sm" variant="outline" disabled={!c.webhookUrl} loading={test.isPending} onClick={() => test.mutate()}><Send />Test the webhook</Button>
          <Button size="sm" variant="outline" disabled={!c.webhookUrl} loading={push.isPending} onClick={() => push.mutate()}>Send all availability</Button>
          <Button size="sm" variant="outline" loading={run.isPending} onClick={() => run.mutate()}>Send waiting now</Button>
        </div>
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
          <div className="grid gap-4 md:grid-cols-2">
            <div>
              <h3 className="mb-1 text-sm font-semibold">Sent to the channel</h3>
              <ul className="max-h-80 space-y-1 overflow-y-auto text-xs">
                {q.data!.pushes.length === 0 && <li className="text-muted-foreground">Nothing yet.</li>}
                {q.data!.pushes.map((p) => (
                  <li key={p.id} className="rounded border px-2 py-1">
                    <div className="flex justify-between gap-2"><span>{p.topic === 'ari' ? `Availability ${p.fromDate} to ${p.toDate}` : 'Booking change'}</span><Badge variant={V[p.status]}>{p.status}</Badge></div>
                    <div className="text-muted-foreground">{fmtWhen(p.sentAt ?? p.createdAt)}{p.attempts > 1 ? `, ${p.attempts} attempts` : ''}{p.lastError ? ` · ${p.lastError}` : ''}</div>
                    {p.status === 'Failed' && <button className="underline" onClick={() => retry.mutate(p.id)}>Try again</button>}
                  </li>
                ))}
              </ul>
            </div>
            <div>
              <h3 className="mb-1 text-sm font-semibold">Received from the channel</h3>
              <ul className="max-h-80 space-y-1 overflow-y-auto text-xs">
                {q.data!.inbound.length === 0 && <li className="text-muted-foreground">Nothing yet.</li>}
                {q.data!.inbound.map((l) => (
                  <li key={l.id} className={`rounded border px-2 py-1 ${l.ok ? '' : 'border-destructive/50'}`}>
                    <div className="flex justify-between gap-2"><span className="font-medium">{l.action} {l.externalReference}</span><span className="text-muted-foreground">{fmtWhen(l.at)}</span></div>
                    <div className={l.ok ? 'text-muted-foreground' : 'text-destructive'}>{l.message}</div>
                  </li>
                ))}
              </ul>
            </div>
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}
