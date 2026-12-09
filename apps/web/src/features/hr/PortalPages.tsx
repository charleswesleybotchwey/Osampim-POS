import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ArrowLeftRight, Check, Megaphone, Pin, Plus, Trash2, UserPen, Users } from 'lucide-react'
import { del, get, post, put } from '@/lib/api'
import { formatDateTime } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { DepartmentSelect, StatusBadge, addDays, todayIso } from './shared'
import type { Employee } from './types'

export interface Notice {
  id: string; title: string; body: string; department: string | null; branchId: string | null; pinned: boolean; requiresAck: boolean; publishedAt: string; publishedByName: string
  expiresOn: string | null; readAt: string | null; acknowledgedAt: string | null; readers: number; acknowledged: number; audience: number
}
export interface NoticeReader { employeeId: string; name: string; department: string; readAt: string | null; acknowledgedAt: string | null }
export interface Colleague { id: string; name: string; department: string; position: string }
export interface Swap {
  id: string; kind: 'Swap' | 'Cover'; date: string; requesterId: string; requesterName: string; requesterShift: string | null; colleagueId: string; colleagueName: string; colleagueShift: string | null
  department: string; reason: string; status: 'Requested' | 'Accepted' | 'Declined' | 'Approved' | 'Rejected' | 'Cancelled'; requestedAt: string; answeredAt: string | null
  decidedByName: string | null; decidedAt: string | null; decisionNote: string | null
}
export interface ProfileChange {
  id: string; employeeId: string; employeeName: string; department: string; phone: string | null; email: string | null; address: string | null; emergencyContact: string | null
  bankName: string | null; bankAccount: string | null; momoNumber: string | null; payMethod: string | null; note: string | null; status: 'Pending' | 'Approved' | 'Rejected' | 'Cancelled'
  requestedAt: string; decidedByName: string | null; decidedAt: string | null; decisionNote: string | null; changes: string[]
}
export interface StaffPortal { announcements: Notice[]; unread: number; swaps: Swap[]; profileChanges: ProfileChange[]; colleagues: Colleague[] }

const day = (iso: string) => new Date(iso + 'T12:00:00').toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short' })
const SWAP_STATUS: Record<Swap['status'], string> = { Requested: 'Waiting for colleague', Accepted: 'Waiting for manager', Declined: 'Colleague declined', Approved: 'Approved', Rejected: 'Not approved', Cancelled: 'Cancelled' }
const swapLine = (s: Swap) => s.kind === 'Swap'
  ? `${s.requesterName} (${s.requesterShift ?? 'off'}) ⇄ ${s.colleagueName} (${s.colleagueShift ?? 'off'})`
  : `${s.colleagueName} covers ${s.requesterName}'s ${s.requesterShift ?? 'shift'}`

// ============================== employee side (on My page) ==============================

/** Notices, shift swaps and details changes for the signed-in employee. */
export function MyPortal({ me }: { me: Employee }) {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['hr-portal'], queryFn: () => get<StaffPortal>('/api/hr/me/portal') })
  const [reading, setReading] = useState<Notice | null>(null)
  const [swap, setSwap] = useState(false)
  const [details, setDetails] = useState(false)
  const refresh = () => { qc.invalidateQueries({ queryKey: ['hr-portal'] }); qc.invalidateQueries({ queryKey: ['hr-me'] }) }
  const read = useMutation({
    mutationFn: (v: { id: string; ack: boolean }) => post(`/api/hr/me/notices/${v.id}/read${v.ack ? '?acknowledge=true' : ''}`),
    onSuccess: (_, v) => { refresh(); if (v.ack) { toast.success('Acknowledged'); setReading(null) } },
    onError: (e) => toast.error(e.message),
  })
  const answer = useMutation({
    mutationFn: (v: { id: string; action: 'accept' | 'decline' | 'cancel' }) => post(`/api/hr/me/swaps/${v.id}/${v.action}`),
    onSuccess: (_, v) => { refresh(); toast.success(v.action === 'accept' ? 'Agreed. Your manager approves it next.' : v.action === 'decline' ? 'Declined' : 'Cancelled') },
    onError: (e) => toast.error(e.message),
  })
  const cancelChange = useMutation({ mutationFn: (id: string) => post(`/api/hr/me/profile-changes/${id}/cancel`), onSuccess: refresh, onError: (e) => toast.error(e.message) })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const p = q.data!
  const open = (n: Notice) => { setReading(n); if (!n.readAt) read.mutate({ id: n.id, ack: false }) }
  const pendingChange = p.profileChanges.find((c) => c.status === 'Pending')
  return (
    <>
      <section className="mb-4 rounded-xl border bg-card p-4" aria-labelledby="notices">
        <div className="mb-2 flex items-center justify-between gap-2">
          <h3 id="notices" className="flex items-center gap-2 font-semibold"><Megaphone className="h-4 w-4" /> Notice board{p.unread > 0 && <Badge variant="warning">{p.unread} new</Badge>}</h3>
        </div>
        {p.announcements.length === 0 ? <p className="text-sm text-muted-foreground">No notices.</p> : (
          <ul className="divide-y divide-border">
            {p.announcements.slice(0, 8).map((n) => (
              <li key={n.id}>
                <button type="button" onClick={() => open(n)} className="flex w-full items-start justify-between gap-3 py-2 text-left">
                  <div className="min-w-0">
                    <div className={`flex items-center gap-1.5 ${n.readAt ? '' : 'font-semibold'}`}>{n.pinned && <Pin className="h-3.5 w-3.5 shrink-0" />}{n.title}</div>
                    <div className="line-clamp-1 text-sm text-muted-foreground">{n.body}</div>
                  </div>
                  <div className="shrink-0 text-right text-xs text-muted-foreground">
                    {new Date(n.publishedAt).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })}
                    {n.requiresAck && !n.acknowledgedAt && <div><Badge variant="warning">Please acknowledge</Badge></div>}
                  </div>
                </button>
              </li>
            ))}
          </ul>
        )}
      </section>

      <div className="mb-4 grid gap-4 lg:grid-cols-2">
        <section className="rounded-xl border bg-card p-4">
          <div className="mb-2 flex items-center justify-between"><h3 className="flex items-center gap-2 font-semibold"><ArrowLeftRight className="h-4 w-4" /> Shift swaps</h3><Button size="sm" variant="outline" onClick={() => setSwap(true)}><Plus /> Ask</Button></div>
          <Table><TBody>
            {p.swaps.length === 0 && <EmptyRow colSpan={3}>No swaps. Ask a colleague to swap or cover a shift; your manager approves it.</EmptyRow>}
            {p.swaps.map((s) => {
              const mine = s.requesterId === me.id
              return (
                <TR key={s.id}>
                  <TD><div className="font-medium">{day(s.date)}</div><div className="text-xs text-muted-foreground">{swapLine(s)}</div>{s.decisionNote && <div className="text-xs">{s.decisionNote}</div>}</TD>
                  <TD className="text-sm">{!mine && s.status === 'Requested' ? 'Asks you' : SWAP_STATUS[s.status]}</TD>
                  <TD className="whitespace-nowrap text-right">
                    {!mine && s.status === 'Requested' && <><Button size="sm" onClick={() => answer.mutate({ id: s.id, action: 'accept' })}>Agree</Button> <Button size="sm" variant="ghost" onClick={() => answer.mutate({ id: s.id, action: 'decline' })}>Decline</Button></>}
                    {mine && (s.status === 'Requested' || s.status === 'Accepted') && <Button size="sm" variant="ghost" onClick={() => answer.mutate({ id: s.id, action: 'cancel' })}>Cancel</Button>}
                  </TD>
                </TR>
              )
            })}
          </TBody></Table>
        </section>
        <section className="rounded-xl border bg-card p-4">
          <div className="mb-2 flex items-center justify-between"><h3 className="flex items-center gap-2 font-semibold"><UserPen className="h-4 w-4" /> My details</h3>{!pendingChange && <Button size="sm" variant="outline" onClick={() => setDetails(true)}>Ask to change</Button>}</div>
          <dl className="grid grid-cols-2 gap-x-4 gap-y-1 text-sm">
            <dt className="text-muted-foreground">Phone</dt><dd>{me.phone ?? '—'}</dd>
            <dt className="text-muted-foreground">E-mail</dt><dd className="truncate">{me.email ?? '—'}</dd>
            <dt className="text-muted-foreground">Paid by</dt><dd>{me.payMethod === 'MobileMoney' ? `Mobile money ${me.momoNumber ?? ''}` : me.payMethod === 'Bank' ? `${me.bankName ?? 'Bank'} ${me.bankAccount ?? ''}` : 'Cash'}</dd>
            <dt className="text-muted-foreground">Emergency contact</dt><dd>{me.emergencyContact ?? '—'}</dd>
          </dl>
          {p.profileChanges.slice(0, 3).map((c) => (
            <div key={c.id} className="mt-3 rounded-lg bg-muted/50 p-2 text-sm">
              <div className="flex items-center justify-between gap-2"><span className="text-xs text-muted-foreground">Asked {formatDateTime(c.requestedAt)}</span><StatusBadge status={c.status} /></div>
              <ul className="mt-1 list-disc pl-5">{c.changes.map((x) => <li key={x}>{x}</li>)}</ul>
              {c.decisionNote && <div className="mt-1 text-xs">{c.decisionNote}</div>}
              {c.status === 'Pending' && <Button size="sm" variant="ghost" className="mt-1" onClick={() => cancelChange.mutate(c.id)}>Withdraw</Button>}
            </div>
          ))}
        </section>
      </div>

      {reading && (
        <Dialog open onOpenChange={(o) => !o && setReading(null)}>
          <DialogContent title={reading.title} description={`${reading.publishedByName}, ${formatDateTime(reading.publishedAt)}`}>
            <p className="whitespace-pre-line text-sm">{reading.body}</p>
            {reading.requiresAck && (
              <DialogFooter>
                {reading.acknowledgedAt ? <span className="flex items-center gap-1 text-sm text-muted-foreground"><Check className="h-4 w-4" /> Acknowledged {formatDateTime(reading.acknowledgedAt)}</span>
                  : <Button loading={read.isPending} onClick={() => read.mutate({ id: reading.id, ack: true })}>I have read and understood this</Button>}
              </DialogFooter>
            )}
          </DialogContent>
        </Dialog>
      )}
      {swap && <SwapDialog colleagues={p.colleagues} onClose={() => setSwap(false)} onDone={() => { setSwap(false); refresh() }} />}
      {details && <DetailsDialog me={me} onClose={() => setDetails(false)} onDone={() => { setDetails(false); refresh() }} />}
    </>
  )
}

function SwapDialog({ colleagues, onClose, onDone }: { colleagues: Colleague[]; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({ kind: 'Swap', date: addDays(todayIso(), 1), colleagueId: '', reason: '' })
  const send = useMutation({ mutationFn: () => post('/api/hr/me/swaps', f), onSuccess: () => { toast.success('Sent to your colleague'); onDone() }, onError: (e) => toast.error(e.message) })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Swap or cover a shift" description="Your colleague agrees first, then your manager approves and the roster changes.">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); send.mutate() }}>
          <div className="flex gap-2" role="radiogroup" aria-label="Kind">
            {[['Swap', 'Swap shifts'], ['Cover', 'Ask them to cover mine']].map(([v, l]) => (
              <Button key={v} type="button" size="sm" role="radio" aria-checked={f.kind === v} variant={f.kind === v ? 'default' : 'secondary'} onClick={() => setF({ ...f, kind: v })}>{l}</Button>
            ))}
          </div>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Day"><Input type="date" required min={todayIso()} value={f.date} onChange={(e) => setF({ ...f, date: e.target.value })} /></Field>
            <Field label="Colleague">
              <Select required value={f.colleagueId} onChange={(e) => setF({ ...f, colleagueId: e.target.value })}>
                <option value="">Choose…</option>
                {colleagues.map((c) => <option key={c.id} value={c.id}>{c.name} · {c.position}</option>)}
              </Select>
            </Field>
          </div>
          <Field label="Reason"><Textarea required rows={2} maxLength={250} value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} /></Field>
          <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Cancel</Button><Button type="submit" loading={send.isPending}>Send</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function DetailsDialog({ me, onClose, onDone }: { me: Employee; onClose: () => void; onDone: () => void }) {
  const [f, setF] = useState({
    phone: me.phone ?? '', email: me.email ?? '', address: me.address ?? '', emergencyContact: me.emergencyContact ?? '', payMethod: me.payMethod as string,
    bankName: me.bankName ?? '', bankAccount: me.bankAccount ?? '', momoNumber: me.momoNumber ?? '', note: '',
  })
  const blank = (v: string, was: string | null | undefined) => (v.trim() === (was ?? '').trim() ? null : v.trim())
  const send = useMutation({
    mutationFn: () => post('/api/hr/me/profile-changes', {
      phone: blank(f.phone, me.phone), email: blank(f.email, me.email), address: blank(f.address, me.address), emergencyContact: blank(f.emergencyContact, me.emergencyContact),
      payMethod: f.payMethod === me.payMethod ? null : f.payMethod, bankName: blank(f.bankName, me.bankName), bankAccount: blank(f.bankAccount, me.bankAccount),
      momoNumber: blank(f.momoNumber, me.momoNumber), note: f.note.trim() || null,
    }),
    onSuccess: () => { toast.success('Sent to HR. Your details change once they approve.'); onDone() },
    onError: (e) => toast.error(e.message),
  })
  const set = (p: Partial<typeof f>) => setF({ ...f, ...p })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Change my details" description="HR checks and approves changes, especially where your pay goes.">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); send.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Phone"><Input maxLength={32} value={f.phone} onChange={(e) => set({ phone: e.target.value })} /></Field>
            <Field label="E-mail"><Input type="email" maxLength={128} value={f.email} onChange={(e) => set({ email: e.target.value })} /></Field>
          </div>
          <Field label="Address"><Input maxLength={256} value={f.address} onChange={(e) => set({ address: e.target.value })} /></Field>
          <Field label="Emergency contact" hint="Name, relationship and phone."><Input maxLength={256} value={f.emergencyContact} onChange={(e) => set({ emergencyContact: e.target.value })} /></Field>
          <Field label="Pay me by">
            <Select value={f.payMethod} onChange={(e) => set({ payMethod: e.target.value })}><option value="Bank">Bank</option><option value="MobileMoney">Mobile money</option><option value="Cash">Cash</option></Select>
          </Field>
          {f.payMethod === 'Bank' && <div className="grid gap-3 sm:grid-cols-2"><Field label="Bank"><Input maxLength={64} value={f.bankName} onChange={(e) => set({ bankName: e.target.value })} /></Field><Field label="Account number"><Input maxLength={32} value={f.bankAccount} onChange={(e) => set({ bankAccount: e.target.value })} /></Field></div>}
          {f.payMethod === 'MobileMoney' && <Field label="Mobile money number"><Input maxLength={32} value={f.momoNumber} onChange={(e) => set({ momoNumber: e.target.value })} /></Field>}
          <Field label="Note for HR (optional)"><Textarea rows={2} maxLength={250} value={f.note} onChange={(e) => set({ note: e.target.value })} /></Field>
          <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Cancel</Button><Button type="submit" loading={send.isPending}>Send to HR</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ============================== HR side ==============================

const EMPTY_NOTICE = { title: '', body: '', department: '', pinned: false, requiresAck: false, expiresOn: '' }

/** HR posts notices to everyone or one department, and sees who has read and acknowledged them. */
export function NoticesPage() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['hr-notices'], queryFn: () => get<Notice[]>('/api/hr/notices') })
  const [edit, setEdit] = useState<Notice | 'new' | null>(null)
  const [readers, setReaders] = useState<Notice | null>(null)
  const [f, setF] = useState(EMPTY_NOTICE)
  const begin = (n: Notice | 'new') => { setEdit(n); setF(n === 'new' ? EMPTY_NOTICE : { title: n.title, body: n.body, department: n.department ?? '', pinned: n.pinned, requiresAck: n.requiresAck, expiresOn: n.expiresOn ?? '' }) }
  const save = useMutation({
    mutationFn: () => {
      const body = { ...f, department: f.department || null, expiresOn: f.expiresOn || null, branchId: null }
      return edit === 'new' ? post('/api/hr/notices', body) : put(`/api/hr/notices/${(edit as Notice).id}`, body)
    },
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['hr-notices'] }); setEdit(null); toast.success('Published') },
    onError: (e) => toast.error(e.message),
  })
  const remove = useMutation({ mutationFn: (id: string) => del(`/api/hr/notices/${id}`), onSuccess: () => { qc.invalidateQueries({ queryKey: ['hr-notices'] }); setEdit(null) }, onError: (e) => toast.error(e.message) })
  return (
    <>
      <PageHeader title="Notices" description="Shown on every employee's My page. Ask for an acknowledgement for policies and safety notices." actions={<Button onClick={() => begin('new')}><Plus /> New notice</Button>} />
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>Notice</TH><TH>For</TH><TH>Published</TH><TH className="text-right">Read</TH><TH /></TR></THead>
          <TBody>
            {(q.data ?? []).length === 0 && <EmptyRow colSpan={5}>No notices yet.</EmptyRow>}
            {q.data?.map((n) => (
              <TR key={n.id}>
                <TD><button type="button" className="text-left font-medium hover:underline" onClick={() => begin(n)}>{n.pinned && <Pin className="mr-1 inline h-3.5 w-3.5" />}{n.title}</button>{n.expiresOn && <div className="text-xs text-muted-foreground">Until {n.expiresOn}</div>}</TD>
                <TD>{n.department ?? 'Everyone'}</TD>
                <TD className="whitespace-nowrap text-sm">{formatDateTime(n.publishedAt)}<div className="text-xs text-muted-foreground">{n.publishedByName}</div></TD>
                <TD className="text-right tabular-nums">{n.readers} / {n.audience}{n.requiresAck && <div className="text-xs text-muted-foreground">{n.acknowledged} acknowledged</div>}</TD>
                <TD className="text-right"><Button size="sm" variant="ghost" onClick={() => setReaders(n)}><Users /> Readers</Button></TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {edit && (
        <Dialog open onOpenChange={(o) => !o && setEdit(null)}>
          <DialogContent title={edit === 'new' ? 'New notice' : 'Edit notice'}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
              <Field label="Title"><Input required maxLength={128} value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} /></Field>
              <Field label="Message"><Textarea required rows={6} maxLength={4000} value={f.body} onChange={(e) => setF({ ...f, body: e.target.value })} /></Field>
              <div className="grid gap-3 sm:grid-cols-2">
                <Field label="For"><DepartmentSelect all value={f.department} onChange={(d) => setF({ ...f, department: d })} /></Field>
                <Field label="Show until (optional)"><Input type="date" value={f.expiresOn} onChange={(e) => setF({ ...f, expiresOn: e.target.value })} /></Field>
              </div>
              <SwitchField label="Pin to the top" checked={f.pinned} onCheckedChange={(v) => setF({ ...f, pinned: v })} />
              <SwitchField label="Ask staff to acknowledge" hint="For policies, rules and safety notices." checked={f.requiresAck} onCheckedChange={(v) => setF({ ...f, requiresAck: v })} />
              <DialogFooter>
                {edit !== 'new' && <Button type="button" variant="ghost" className="mr-auto text-destructive" loading={remove.isPending} onClick={() => remove.mutate(edit.id)}><Trash2 /> Remove</Button>}
                <Button type="button" variant="ghost" onClick={() => setEdit(null)}>Cancel</Button><Button type="submit" loading={save.isPending}>Publish</Button>
              </DialogFooter>
            </form>
          </DialogContent>
        </Dialog>
      )}
      {readers && <ReadersDialog notice={readers} onClose={() => setReaders(null)} />}
    </>
  )
}

function ReadersDialog({ notice, onClose }: { notice: Notice; onClose: () => void }) {
  const q = useQuery({ queryKey: ['hr-notice-readers', notice.id], queryFn: () => get<NoticeReader[]>(`/api/hr/notices/${notice.id}/readers`) })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={notice.title} description="Who has opened it, and who has acknowledged it.">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
          <div className="max-h-[60dvh] overflow-y-auto">
            <Table><TBody>
              {q.data?.map((r) => (
                <TR key={r.employeeId}>
                  <TD>{r.name}<div className="text-xs text-muted-foreground">{r.department}</div></TD>
                  <TD className="text-sm">{r.acknowledgedAt ? `Acknowledged ${formatDateTime(r.acknowledgedAt)}` : r.readAt ? `Read ${formatDateTime(r.readAt)}` : <span className="text-muted-foreground">Not yet</span>}</TD>
                </TR>
              ))}
            </TBody></Table>
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}

/** Managers approve shift swaps the colleagues have agreed, and HR approves changes to staff details. */
export function StaffRequestsPage({ canSwaps, canChanges }: { canSwaps: boolean; canChanges: boolean }) {
  const qc = useQueryClient()
  const [status, setStatus] = useState('Open')
  const swaps = useQuery({ queryKey: ['hr-swaps', status], enabled: canSwaps, queryFn: () => get<Swap[]>('/api/hr/swaps', { status: status === 'Open' ? 'Accepted' : status }) })
  const changes = useQuery({ queryKey: ['hr-profile-changes', status], enabled: canChanges, queryFn: () => get<ProfileChange[]>('/api/hr/profile-changes', { status: status === 'Open' ? 'Pending' : status }) })
  const [deciding, setDeciding] = useState<{ kind: 'swap' | 'change'; id: string; approve: boolean; title: string } | null>(null)
  const [note, setNote] = useState('')
  const decide = useMutation({
    mutationFn: () => post(`/api/hr/${deciding!.kind === 'swap' ? 'swaps' : 'profile-changes'}/${deciding!.id}/decide`, { approve: deciding!.approve, note: note || null }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['hr-swaps'] }); qc.invalidateQueries({ queryKey: ['hr-profile-changes'] }); qc.invalidateQueries({ queryKey: ['hr-roster'] }); setDeciding(null); setNote(''); toast.success('Done') },
    onError: (e) => toast.error(e.message),
  })
  return (
    <>
      <PageHeader title="Staff requests" description="Shift swaps both colleagues agreed to, and changes staff asked for to their details." />
      <div className="mb-3 flex gap-2">
        {[['Open', 'Waiting'], ['Approved', 'Approved'], ['Rejected', 'Rejected']].map(([v, l]) => <Button key={v} size="sm" variant={status === v ? 'default' : 'secondary'} onClick={() => setStatus(v)}>{l}</Button>)}
      </div>
      {canSwaps && (
        <section className="mb-6">
          <h2 className="mb-2 font-semibold">Shift swaps</h2>
          {swaps.isLoading ? <Loading /> : swaps.error ? <ErrorBox error={swaps.error} /> : (
            <Table>
              <THead><TR><TH>Day</TH><TH>Change</TH><TH>Reason</TH><TH>Status</TH><TH /></TR></THead>
              <TBody>
                {(swaps.data ?? []).length === 0 && <EmptyRow colSpan={5}>Nothing here.</EmptyRow>}
                {swaps.data?.map((s) => (
                  <TR key={s.id}>
                    <TD className="whitespace-nowrap font-medium">{day(s.date)}<div className="text-xs text-muted-foreground">{s.department}</div></TD>
                    <TD className="text-sm">{swapLine(s)}</TD>
                    <TD className="max-w-xs text-sm">{s.reason}{s.decisionNote && <div className="text-xs text-muted-foreground">{s.decidedByName}: {s.decisionNote}</div>}</TD>
                    <TD className="text-sm">{SWAP_STATUS[s.status]}</TD>
                    <TD className="whitespace-nowrap text-right">{s.status === 'Accepted' && <>
                      <Button size="sm" onClick={() => setDeciding({ kind: 'swap', id: s.id, approve: true, title: `Approve the ${day(s.date)} ${s.kind.toLowerCase()}` })}>Approve</Button>{' '}
                      <Button size="sm" variant="ghost" onClick={() => setDeciding({ kind: 'swap', id: s.id, approve: false, title: `Turn down the ${day(s.date)} ${s.kind.toLowerCase()}` })}>Reject</Button></>}
                    </TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          )}
        </section>
      )}
      {canChanges && (
        <section>
          <h2 className="mb-2 font-semibold">Changes to staff details</h2>
          {changes.isLoading ? <Loading /> : changes.error ? <ErrorBox error={changes.error} /> : (
            <Table>
              <THead><TR><TH>Employee</TH><TH>Asked to change</TH><TH>Status</TH><TH /></TR></THead>
              <TBody>
                {(changes.data ?? []).length === 0 && <EmptyRow colSpan={4}>Nothing here.</EmptyRow>}
                {changes.data?.map((c) => (
                  <TR key={c.id}>
                    <TD className="whitespace-nowrap font-medium">{c.employeeName}<div className="text-xs text-muted-foreground">{c.department} · {formatDateTime(c.requestedAt)}</div></TD>
                    <TD className="text-sm"><ul className="list-disc pl-5">{c.changes.map((x) => <li key={x}>{x}</li>)}</ul>{c.note && <div className="text-xs text-muted-foreground">“{c.note}”</div>}</TD>
                    <TD><StatusBadge status={c.status} /></TD>
                    <TD className="whitespace-nowrap text-right">{c.status === 'Pending' && <>
                      <Button size="sm" onClick={() => setDeciding({ kind: 'change', id: c.id, approve: true, title: `Approve ${c.employeeName}'s changes` })}>Approve</Button>{' '}
                      <Button size="sm" variant="ghost" onClick={() => setDeciding({ kind: 'change', id: c.id, approve: false, title: `Turn down ${c.employeeName}'s changes` })}>Reject</Button></>}
                    </TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          )}
        </section>
      )}
      {deciding && (
        <Dialog open onOpenChange={(o) => !o && setDeciding(null)}>
          <DialogContent title={deciding.title} description={deciding.approve ? (deciding.kind === 'swap' ? 'The roster changes for both people.' : 'The employee record is updated now.') : 'The employee sees your note.'}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); decide.mutate() }}>
              <Textarea rows={2} maxLength={250} required={!deciding.approve} placeholder={deciding.approve ? 'Note (optional)' : 'Why not?'} value={note} onChange={(e) => setNote(e.target.value)} />
              <DialogFooter><Button type="button" variant="ghost" onClick={() => setDeciding(null)}>Back</Button><Button type="submit" variant={deciding.approve ? 'default' : 'destructive'} loading={decide.isPending}>{deciding.approve ? 'Approve' : 'Reject'}</Button></DialogFooter>
            </form>
          </DialogContent>
        </Dialog>
      )}
    </>
  )
}

/** Shows the parts the signed-in person may decide: swaps (roster managers) and details changes (HR). */
export function StaffRequestsRoute() {
  const has = useSession((s) => s.has)
  const canSwaps = has('hr.rosters.manage'), canChanges = has('hr.employees.manage')
  if (!canSwaps && !canChanges) return <PageHeader title="Staff requests" description="Approving swaps needs roster rights, and details changes need employee rights." />
  return <StaffRequestsPage canSwaps={canSwaps} canChanges={canChanges} />
}
