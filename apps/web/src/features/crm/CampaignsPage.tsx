import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { AlertTriangle, Mail, MessageCircle, Pause, Play, Plus, RotateCw, Send, Smartphone } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { cn } from '@/lib/utils'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { fmtWhen, useTiers } from './shared'
import type { AudiencePreview, Campaign, CampaignKind, Channel, Message, MessageStatus, MessagingStatus } from './types'

const CH: Record<Channel, { label: string; icon: typeof Mail }> = { Sms: { label: 'SMS', icon: Smartphone }, WhatsApp: { label: 'WhatsApp', icon: MessageCircle }, Email: { label: 'E-mail', icon: Mail } }
const MSG_V: Record<MessageStatus, 'success' | 'destructive' | 'secondary' | 'outline'> = { Sent: 'success', Failed: 'destructive', Queued: 'secondary', Skipped: 'outline' }
const FIELDS = ['first_name', 'name', 'points', 'points_value', 'tier', 'membership', 'hotel', 'unsubscribe']
const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']

export function CampaignsPage() {
  const qc = useQueryClient()
  const [tab, setTab] = useState<'campaigns' | 'log'>('campaigns')
  const [edit, setEdit] = useState<Campaign | 'new' | null>(null); const [view, setView] = useState<Campaign | null>(null)
  const status = useQuery({ queryKey: ['crm-msg-status'], queryFn: () => get<MessagingStatus>('/api/crm/messaging/status'), refetchInterval: 30_000 })
  const list = useQuery({ queryKey: ['crm-campaigns'], queryFn: () => get<Campaign[]>('/api/crm/campaigns') })
  const [filter, setFilter] = useState<MessageStatus | ''>('')
  const log = useQuery({ queryKey: ['crm-messages', filter], enabled: tab === 'log', queryFn: () => get<Message[]>(`/api/crm/messages${filter ? `?status=${filter}` : ''}`) })
  const retry = useMutation({ mutationFn: (id: string) => post(`/api/crm/messages/${id}/retry`), onSuccess: () => { qc.invalidateQueries({ queryKey: ['crm-messages'] }); toast.success('Queued again') }, onError: (e) => toast.error(e.message) })
  const s = status.data
  return (
    <>
      <PageHeader title="Messages" description="Campaigns and greetings by SMS, WhatsApp or e-mail — only to guests who agreed to that channel, each message once."
        actions={<Button onClick={() => setEdit('new')}><Plus /> Campaign</Button>} />
      {s && (
        <div className={cn('mb-4 flex flex-wrap items-center gap-3 rounded-md border p-3 text-sm', s.mode !== 'live' && 'border-warning/60 bg-warning/10')}>
          <span>Sending: <b>{s.mode === 'live' ? 'on' : s.mode === 'simulate' ? 'simulated (nothing leaves the server)' : 'paused'}</b></span>
          {(['Sms', 'WhatsApp', 'Email'] as Channel[]).map((c) => { const ok = c === 'Sms' ? s.smsReady : c === 'WhatsApp' ? s.whatsAppReady : s.emailReady
            return <Badge key={c} variant={ok ? 'success' : 'outline'}>{CH[c].label} {ok ? 'ready' : 'not set up'}</Badge> })}
          <span className="text-muted-foreground">{s.queued} waiting{s.failed24h ? ` · ${s.failed24h} failed today` : ''}</span>
          {!(s.smsReady || s.whatsAppReady || s.emailReady) && s.mode === 'live' && <span className="flex items-center gap-1 text-warning"><AlertTriangle className="h-4 w-4" /> Providers are set in the server configuration (see DEPLOYMENT.md).</span>}
        </div>
      )}
      <div className="mb-3 flex gap-1 border-b">{([['campaigns', 'Campaigns'], ['log', 'Message log']] as const).map(([k, l]) => <button key={k} onClick={() => setTab(k)} className={cn('-mb-px border-b-2 px-3 py-2 text-sm', tab === k ? 'border-primary font-medium' : 'border-transparent text-muted-foreground')}>{l}</button>)}</div>
      {tab === 'campaigns' && (list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <Table>
          <THead><TR><TH>Campaign</TH><TH>Channel</TH><TH>Status</TH><TH className="text-right">Sent</TH><TH className="text-right">Waiting</TH><TH className="text-right">Failed</TH><TH className="text-right">Skipped</TH></TR></THead>
          <TBody>
            {list.data!.length === 0 && <EmptyRow colSpan={7}>No campaigns yet. Start with a birthday greeting — it runs by itself once switched on.</EmptyRow>}
            {list.data!.map((c) => { const I = CH[c.channel].icon; return (
              <TR key={c.id} className="cursor-pointer" onClick={() => setView(c)}>
                <TD><div className="font-medium">{c.name}</div><div className="text-xs text-muted-foreground">{c.kind === 'Manual' ? (c.sentAt ? `sent ${fmtWhen(c.sentAt)}` : 'draft') : `${c.kind.toLowerCase()} greeting`} · {c.createdByName}</div></TD>
                <TD><span className="inline-flex items-center gap-1 text-sm"><I className="h-4 w-4" />{CH[c.channel].label}</span></TD>
                <TD><Badge variant={c.status === 'Sent' || c.status === 'Active' ? 'success' : c.status === 'Paused' ? 'outline' : 'secondary'}>{c.status === 'Active' ? 'On' : c.status}</Badge></TD>
                <TD className="text-right">{c.sent}</TD><TD className="text-right">{c.queued}</TD><TD className={cn('text-right', c.failed > 0 && 'text-destructive')}>{c.failed}</TD><TD className="text-right text-muted-foreground">{c.skipped}</TD>
              </TR>) })}
          </TBody>
        </Table>
      ))}
      {tab === 'log' && (
        <>
          <Select className="mb-2 h-9 w-40" value={filter} onChange={(e) => setFilter(e.target.value as MessageStatus | '')}><option value="">All messages</option>{(['Queued', 'Sent', 'Failed'] as const).map((x) => <option key={x}>{x}</option>)}</Select>
          {log.isLoading ? <Loading /> : (
            <Table>
              <THead><TR><TH>When</TH><TH>To</TH><TH>Message</TH><TH>Status</TH><TH /></TR></THead>
              <TBody>
                {(log.data ?? []).length === 0 && <EmptyRow colSpan={5}>No messages.</EmptyRow>}
                {(log.data ?? []).map((m) => (
                  <TR key={m.id}>
                    <TD className="whitespace-nowrap text-sm">{fmtWhen(m.queuedAt)}</TD>
                    <TD className="text-sm">{m.guestName ?? '—'}<div className="text-xs text-muted-foreground">{CH[m.channel].label} · {m.to}</div></TD>
                    <TD className="max-w-md text-sm">{m.subject && <div className="font-medium">{m.subject}</div>}<div className="line-clamp-2 text-muted-foreground">{m.body}</div></TD>
                    <TD><Badge variant={MSG_V[m.status]}>{m.status}</Badge>{m.error && <div className="max-w-xs text-xs text-destructive">{m.error}</div>}</TD>
                    <TD>{m.status === 'Failed' && <Button size="sm" variant="ghost" onClick={() => retry.mutate(m.id)}><RotateCw /> Retry</Button>}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          )}
        </>
      )}
      {edit && <CampaignEditor c={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onSaved={(c) => { setEdit(null); setView(c) }} />}
      {view && <CampaignDialog c={view} onClose={() => setView(null)} onEdit={() => { setEdit(view); setView(null) }} />}
    </>
  )
}

function CampaignEditor({ c, onClose, onSaved }: { c: Campaign | null; onClose: () => void; onSaved: (c: Campaign) => void }) {
  const qc = useQueryClient()
  const tiers = useTiers()
  const [f, setF] = useState({ name: c?.name ?? '', kind: (c?.kind ?? 'Manual') as CampaignKind, channel: (c?.channel ?? 'Sms') as Channel, subject: c?.subject ?? '', body: c?.body ?? 'Hello {first_name}, ' })
  const [a, setA] = useState({ tierId: c?.audience.tierId ?? '', membersOnly: c?.audience.membersOnly ?? false, lastVisitWithinDays: c?.audience.lastVisitWithinDays?.toString() ?? '', noVisitForDays: c?.audience.noVisitForDays?.toString() ?? '',
    minSpend: c?.audience.minSpend?.toString() ?? '', birthdayMonth: c?.audience.birthdayMonth?.toString() ?? '', preference: c?.audience.preference ?? '' })
  const n = (s: string) => (s.trim() ? Number(s) : null)
  const save = useMutation({
    mutationFn: () => { const body = { ...f, subject: f.channel === 'Email' ? f.subject : null, audience: f.kind === 'Manual' ? { tierId: a.tierId || null, membersOnly: a.membersOnly || null, lastVisitWithinDays: n(a.lastVisitWithinDays), noVisitForDays: n(a.noVisitForDays), minSpend: n(a.minSpend), birthdayMonth: n(a.birthdayMonth), preference: a.preference || null } : null }
      return c ? put<Campaign>(`/api/crm/campaigns/${c.id}`, body) : post<Campaign>('/api/crm/campaigns', body) },
    onSuccess: (x) => { qc.invalidateQueries({ queryKey: ['crm-campaigns'] }); toast.success('Saved'); onSaved(x) }, onError: (e) => toast.error(e.message),
  })
  const sms = f.channel !== 'Email'
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={c ? `Edit ${c.name}` : 'New campaign'} className="max-w-2xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-[1fr_11rem_9rem]">
            <Field label="Name"><Input required value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
            <Field label="Kind"><Select value={f.kind} disabled={!!c} onChange={(e) => setF({ ...f, kind: e.target.value as CampaignKind })}><option value="Manual">One-off campaign</option><option value="Birthday">Birthday greeting</option><option value="Anniversary">Anniversary greeting</option></Select></Field>
            <Field label="Channel"><Select value={f.channel} onChange={(e) => setF({ ...f, channel: e.target.value as Channel })}>{(['Sms', 'WhatsApp', 'Email'] as Channel[]).map((x) => <option key={x} value={x}>{CH[x].label}</option>)}</Select></Field>
          </div>
          {!sms && <Field label="Subject"><Input required value={f.subject} onChange={(e) => setF({ ...f, subject: e.target.value })} /></Field>}
          <Field label="Message" hint={sms ? `${f.body.length} characters · ${Math.max(1, Math.ceil(f.body.length / 160))} SMS (max 640)` : 'An unsubscribe line is added to e-mails automatically.'}>
            <Textarea required rows={sms ? 4 : 7} value={f.body} onChange={(e) => setF({ ...f, body: e.target.value })} />
          </Field>
          <div className="flex flex-wrap gap-1">{FIELDS.map((x) => <button key={x} type="button" className="rounded border px-1.5 py-0.5 font-mono text-xs hover:border-accent" onClick={() => setF({ ...f, body: `${f.body}{${x}}` })}>{`{${x}}`}</button>)}</div>
          {f.kind === 'Manual' ? (
            <div className="space-y-2 rounded-md border p-3">
              <div className="text-sm font-medium">Who gets it (all filters must match; consent is always required)</div>
              <div className="grid gap-2 sm:grid-cols-3">
                <Field label="Tier"><Select value={a.tierId} onChange={(e) => setA({ ...a, tierId: e.target.value })}><option value="">Any</option>{tiers.data?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</Select></Field>
                <Field label="Visited in the last (days)"><Input type="number" min={1} value={a.lastVisitWithinDays} onChange={(e) => setA({ ...a, lastVisitWithinDays: e.target.value })} /></Field>
                <Field label="Not seen for (days)"><Input type="number" min={1} value={a.noVisitForDays} onChange={(e) => setA({ ...a, noVisitForDays: e.target.value })} /></Field>
                <Field label="Spent in 12 months (GH₵)"><Input type="number" min={0} value={a.minSpend} onChange={(e) => setA({ ...a, minSpend: e.target.value })} /></Field>
                <Field label="Birthday in"><Select value={a.birthdayMonth} onChange={(e) => setA({ ...a, birthdayMonth: e.target.value })}><option value="">Any month</option>{MONTHS.map((m, i) => <option key={m} value={i + 1}>{m}</option>)}</Select></Field>
                <Field label="Preference"><Input placeholder="e.g. Vegetarian" value={a.preference} onChange={(e) => setA({ ...a, preference: e.target.value })} /></Field>
              </div>
              <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={a.membersOnly} onChange={(e) => setA({ ...a, membersOnly: e.target.checked })} /> Loyalty members only</label>
            </div>
          ) : <p className="text-sm text-muted-foreground">Goes out each day to guests whose {f.kind === 'Birthday' ? 'birthday' : 'wedding anniversary'} it is, once a year, while the greeting is switched on.</p>}
          <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function CampaignDialog({ c: initial, onClose, onEdit }: { c: Campaign; onClose: () => void; onEdit: () => void }) {
  const qc = useQueryClient()
  const [c, setC] = useState(initial); const [to, setTo] = useState('')
  const preview = useQuery({ queryKey: ['crm-preview', c.id, c.status], queryFn: () => get<AudiencePreview>(`/api/crm/campaigns/${c.id}/preview`) })
  const done = (x: Campaign) => { setC(x); qc.invalidateQueries({ queryKey: ['crm-campaigns'] }); qc.invalidateQueries({ queryKey: ['crm-msg-status'] }) }
  const send = useMutation({ mutationFn: () => post<Campaign>(`/api/crm/campaigns/${c.id}/send`), onSuccess: (x) => { done(x); toast.success(`${x.recipients} message(s) queued`) }, onError: (e) => toast.error(e.message) })
  const sw = useMutation({ mutationFn: (on: boolean) => post<Campaign>(`/api/crm/campaigns/${c.id}/${on ? 'on' : 'off'}`), onSuccess: done, onError: (e) => toast.error(e.message) })
  const test = useMutation({ mutationFn: () => post<Message>(`/api/crm/campaigns/${c.id}/test`, { to }), onSuccess: (m) => toast.success(`Test queued to ${m.to}`), onError: (e) => toast.error(e.message) })
  const p = preview.data; const I = CH[c.channel].icon
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={c.name} className="max-w-2xl">
        <div className="space-y-4 text-sm">
          <div className="flex flex-wrap items-center gap-2"><span className="inline-flex items-center gap-1"><I className="h-4 w-4" />{CH[c.channel].label}</span><Badge variant="outline">{c.kind === 'Manual' ? 'One-off' : `${c.kind} greeting`}</Badge><Badge variant="secondary">{c.status === 'Active' ? 'On' : c.status}</Badge>
            {c.status !== 'Sent' && <Button size="sm" variant="ghost" onClick={onEdit}>Edit</Button>}</div>
          <Card className="space-y-1 p-3">
            <div className="text-xs text-muted-foreground">Preview{p?.sample[0] ? ` for ${p.sample[0]}` : ''}</div>
            {c.subject && <div className="font-medium">{c.subject}</div>}
            <div className="whitespace-pre-wrap">{p?.sampleMessage ?? c.body}</div>
          </Card>
          {preview.isLoading ? <Loading /> : p && (
            <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
              <div className="rounded-md border p-2"><div className="text-xs text-muted-foreground">{c.kind === 'Manual' ? 'Match the filters' : 'Next 30 days'}</div><div className="text-lg font-semibold">{p.matching}</div></div>
              <div className="rounded-md border border-success/50 p-2"><div className="text-xs text-muted-foreground">Will receive it</div><div className="text-lg font-semibold">{p.reachable}</div></div>
              <div className="rounded-md border p-2"><div className="text-xs text-muted-foreground">No consent</div><div className="text-lg font-semibold">{p.noConsent}</div></div>
              <div className="rounded-md border p-2"><div className="text-xs text-muted-foreground">No {c.channel === 'Email' ? 'e-mail' : 'phone'}</div><div className="text-lg font-semibold">{p.noAddress}</div></div>
            </div>
          )}
          {c.status === 'Sent' && <div>Sent {c.sentAt ? fmtWhen(c.sentAt) : ''}: {c.sent} delivered, {c.queued} waiting, {c.failed} failed, {c.skipped} without consent or address.</div>}
          <form className="flex items-end gap-2" onSubmit={(e) => { e.preventDefault(); test.mutate() }}>
            <Field label={`Send a test to your own ${c.channel === 'Email' ? 'e-mail' : 'number'}`} className="flex-1"><Input required value={to} onChange={(e) => setTo(e.target.value)} /></Field>
            <Button type="submit" variant="outline" loading={test.isPending}>Test</Button>
          </form>
        </div>
        <DialogFooter>
          {c.kind === 'Manual' && c.status !== 'Sent' && <Button onClick={() => confirm(`Send to ${p?.reachable ?? 0} guest(s) now?`) && send.mutate()} loading={send.isPending} disabled={!p?.reachable}><Send /> Send to {p?.reachable ?? 0}</Button>}
          {c.kind !== 'Manual' && (c.status === 'Active'
            ? <Button variant="outline" onClick={() => sw.mutate(false)} loading={sw.isPending}><Pause /> Switch off</Button>
            : <Button onClick={() => sw.mutate(true)} loading={sw.isPending}><Play /> Switch on</Button>)}
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
