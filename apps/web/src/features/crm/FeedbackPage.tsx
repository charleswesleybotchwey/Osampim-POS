import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { AlertTriangle, MessageSquarePlus, Star, ThumbsUp } from 'lucide-react'
import { get, post } from '@/lib/api'
import { cn, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { GuestLine, GuestPicker, fmtWhen, money, useStaff } from './shared'
import type { Feedback, FeedbackChannel, FeedbackDashboard, FeedbackKind, FeedbackStatus, FeedbackSummary, GuestCard } from './types'

const KIND_V: Record<FeedbackKind, 'destructive' | 'success' | 'secondary' | 'outline'> = { Complaint: 'destructive', Compliment: 'success', Suggestion: 'secondary', Survey: 'outline' }
const STATUS_V: Record<FeedbackStatus, 'warning' | 'accent' | 'success' | 'outline'> = { Open: 'warning', InProgress: 'accent', Resolved: 'success', Closed: 'outline' }
const CHANNELS: { v: FeedbackChannel; l: string }[] = [{ v: 'InPerson', l: 'In person' }, { v: 'Phone', l: 'Phone' }, { v: 'Email', l: 'E-mail' }, { v: 'WhatsApp', l: 'WhatsApp' }, { v: 'Online', l: 'Online review' }, { v: 'SurveyCard', l: 'Survey card' }]
const Stars = ({ n }: { n: number | null }) => (n ? <span className="whitespace-nowrap text-warning">{'★'.repeat(n)}<span className="text-muted-foreground/40">{'★'.repeat(5 - n)}</span></span> : null)

export function FeedbackPage() {
  const has = useSession((s) => s.has)
  const manager = has('crm.manage')
  const [status, setStatus] = useState(''); const [kind, setKind] = useState(''); const [dept, setDept] = useState(''); const [openOnly, setOpenOnly] = useState(manager)
  const [log, setLog] = useState(false); const [view, setView] = useState<string | null>(null)
  const departments = useQuery({ queryKey: ['crm-depts'], queryFn: () => get<string[]>('/api/crm/feedback/departments'), staleTime: Infinity })
  const dash = useQuery({ queryKey: ['crm-fb-dash'], enabled: manager, queryFn: () => get<FeedbackDashboard>('/api/crm/feedback/dashboard') })
  const list = useQuery({ queryKey: ['crm-feedback', status, kind, dept, openOnly], queryFn: () => get<FeedbackSummary[]>(`/api/crm/feedback?${new URLSearchParams({ ...(status ? { status } : {}), ...(kind ? { kind } : {}), ...(dept ? { department: dept } : {}), ...(openOnly ? { open: 'true' } : {}) })}`) })
  const d = dash.data
  return (
    <>
      <PageHeader title="Feedback" description={manager ? 'Compliments, complaints and suggestions from every department. Complaints have an owner and a deadline until they are resolved.' : 'Log what guests tell you; a manager follows up complaints.'}
        actions={<Button onClick={() => setLog(true)}><MessageSquarePlus /> Log feedback</Button>} />
      {manager && d && (
        <div className="mb-4 grid grid-cols-2 gap-3 md:grid-cols-5">
          <Card className="p-4"><div className="text-xs text-muted-foreground">Open</div><div className="text-2xl font-semibold">{d.open}</div></Card>
          <Card className={cn('p-4', d.overdue > 0 && 'border-destructive/60')}><div className="text-xs text-muted-foreground">Overdue</div><div className={cn('text-2xl font-semibold', d.overdue > 0 && 'text-destructive')}>{d.overdue}</div></Card>
          <Card className="p-4"><div className="text-xs text-muted-foreground">Complaints (30 days)</div><div className="text-2xl font-semibold">{d.complaints30}</div></Card>
          <Card className="p-4"><div className="text-xs text-muted-foreground">Compliments (30 days)</div><div className="text-2xl font-semibold">{d.compliments30}</div></Card>
          <Card className="p-4"><div className="text-xs text-muted-foreground">Average rating</div><div className="text-2xl font-semibold">{d.averageRating30 ?? '—'}</div><div className="text-xs text-muted-foreground">out of 5, 30 days</div></Card>
        </div>
      )}
      {manager && d && d.byDepartment.length > 0 && (
        <div className="mb-4 flex flex-wrap gap-2">{d.byDepartment.map((x) => (
          <button key={x.department} onClick={() => setDept(dept === x.department ? '' : x.department)} className={cn('rounded-lg border px-3 py-2 text-left text-sm', dept === x.department && 'border-primary bg-primary/5')}>
            <div className="font-medium">{x.department}</div><div className="text-xs text-muted-foreground"><AlertTriangle className="inline h-3 w-3" /> {x.complaints} · <ThumbsUp className="inline h-3 w-3" /> {x.compliments}{x.averageRating ? ` · ${x.averageRating}★` : ''}{x.open ? ` · ${x.open} open` : ''}</div>
          </button>))}</div>
      )}
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <Select className="h-9 w-40" value={kind} onChange={(e) => setKind(e.target.value)}><option value="">All kinds</option>{(['Complaint', 'Compliment', 'Suggestion', 'Survey'] as const).map((k) => <option key={k}>{k}</option>)}</Select>
        <Select className="h-9 w-40" value={status} onChange={(e) => { setStatus(e.target.value); setOpenOnly(false) }}><option value="">Any status</option>{(['Open', 'InProgress', 'Resolved', 'Closed'] as const).map((k) => <option key={k} value={k}>{k === 'InProgress' ? 'In progress' : k}</option>)}</Select>
        <Select className="h-9 w-44" value={dept} onChange={(e) => setDept(e.target.value)}><option value="">All departments</option>{departments.data?.map((x) => <option key={x}>{x}</option>)}</Select>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={openOnly} onChange={(e) => { setOpenOnly(e.target.checked); if (e.target.checked) setStatus('') }} /> Needs follow-up</label>
      </div>
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <Table>
          <THead><TR><TH>No.</TH><TH>About</TH><TH>Guest</TH><TH>Department</TH><TH>Owner</TH><TH>Status</TH></TR></THead>
          <TBody>
            {list.data!.length === 0 && <EmptyRow colSpan={6}>Nothing here.</EmptyRow>}
            {list.data!.map((f) => (
              <TR key={f.id} className="cursor-pointer" onClick={() => setView(f.id)}>
                <TD className="font-mono text-xs">{f.number}<div className="text-muted-foreground">{fmtWhen(f.reportedAt)}</div></TD>
                <TD><Badge variant={KIND_V[f.kind]} className="mr-1">{f.kind}</Badge>{f.subject} <Stars n={f.rating} /></TD>
                <TD className="text-sm">{f.guestName ?? '—'}</TD><TD className="text-sm">{f.department}</TD><TD className="text-sm">{f.assignedToName ?? '—'}</TD>
                <TD><Badge variant={STATUS_V[f.status]}>{f.status === 'InProgress' ? 'In progress' : f.status}</Badge>{f.overdue && <Badge variant="destructive" className="ml-1">overdue</Badge>}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {log && <LogDialog departments={departments.data ?? []} onClose={() => setLog(false)} />}
      {view && <FeedbackDialog id={view} onClose={() => setView(null)} />}
    </>
  )
}

export function LogDialog({ departments, onClose, guest: initialGuest = null, reference = '' }: { departments: string[]; onClose: () => void; guest?: GuestCard | null; reference?: string }) {
  const qc = useQueryClient()
  const [id] = useState(uuid())
  const [f, setF] = useState({ kind: 'Complaint' as FeedbackKind, channel: 'InPerson' as FeedbackChannel, department: departments[0] ?? 'Restaurant', rating: 0, subject: '', details: '', reference, guestName: '', contact: '' })
  const [guest, setGuest] = useState<GuestCard | null>(initialGuest); const [pick, setPick] = useState(false)
  const save = useMutation({
    mutationFn: () => post<Feedback>('/api/crm/feedback', { id, kind: f.kind, channel: f.channel, department: f.department, rating: f.rating || null, subject: f.subject, details: f.details || null, reference: f.reference || null,
      guestId: guest?.id ?? null, guestName: guest ? null : f.guestName || null, contact: guest ? null : f.contact || null }),
    onSuccess: (r) => { toast.success(`${r.summary.number} logged`); qc.invalidateQueries({ queryKey: ['crm-feedback'] }); qc.invalidateQueries({ queryKey: ['crm-fb-dash'] }); onClose() }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Log feedback" className="max-w-xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid grid-cols-4 gap-2">{(['Complaint', 'Compliment', 'Suggestion', 'Survey'] as const).map((k) => <Button key={k} type="button" size="sm" variant={f.kind === k ? 'accent' : 'outline'} onClick={() => setF({ ...f, kind: k })}>{k}</Button>)}</div>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Department"><Select value={f.department} onChange={(e) => setF({ ...f, department: e.target.value })}>{(departments.length ? departments : ['Restaurant']).map((d) => <option key={d}>{d}</option>)}</Select></Field>
            <Field label="How it came"><Select value={f.channel} onChange={(e) => setF({ ...f, channel: e.target.value as FeedbackChannel })}>{CHANNELS.map((c) => <option key={c.v} value={c.v}>{c.l}</option>)}</Select></Field>
          </div>
          <Field label="Subject"><Input required placeholder="e.g. Food arrived cold, Friendly receptionist" value={f.subject} onChange={(e) => setF({ ...f, subject: e.target.value })} /></Field>
          <Field label="What the guest said"><Textarea rows={3} value={f.details} onChange={(e) => setF({ ...f, details: e.target.value })} /></Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Rating"><div className="flex gap-1">{[1, 2, 3, 4, 5].map((n) => <button type="button" key={n} onClick={() => setF({ ...f, rating: f.rating === n ? 0 : n })} aria-label={`${n} stars`}><Star className={cn('h-6 w-6', n <= f.rating ? 'fill-warning text-warning' : 'text-muted-foreground/40')} /></button>)}</div></Field>
            <Field label="Room, bill or table"><Input value={f.reference} onChange={(e) => setF({ ...f, reference: e.target.value })} /></Field>
          </div>
          <Field label="Guest">{guest ? <GuestLine g={guest} onClear={() => setGuest(null)} /> : (
            <div className="grid gap-2 sm:grid-cols-[1fr_1fr_auto]"><Input placeholder="Name" value={f.guestName} onChange={(e) => setF({ ...f, guestName: e.target.value })} />
              <Input placeholder="Phone or e-mail" value={f.contact} onChange={(e) => setF({ ...f, contact: e.target.value })} /><Button type="button" variant="outline" onClick={() => setPick(true)}>Find…</Button></div>)}</Field>
          <DialogFooter><Button type="submit" loading={save.isPending}>Log</Button></DialogFooter>
        </form>
        <GuestPicker open={pick} onClose={() => setPick(false)} onPick={setGuest} allowCreate={false} />
      </DialogContent>
    </Dialog>
  )
}

function FeedbackDialog({ id, onClose }: { id: string; onClose: () => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const manager = has('crm.manage')
  const q = useQuery({ queryKey: ['crm-fb', id], queryFn: () => get<Feedback>(`/api/crm/feedback/${id}`) })
  const staff = useStaff(manager)
  const [resolution, setResolution] = useState(''); const [voucher, setVoucher] = useState(''); const [close, setClose] = useState(true)
  const done = (f: Feedback) => { qc.setQueryData(['crm-fb', id], f); qc.invalidateQueries({ queryKey: ['crm-feedback'] }); qc.invalidateQueries({ queryKey: ['crm-fb-dash'] }) }
  const assign = useMutation({ mutationFn: (b: { userId?: string | null; status?: FeedbackStatus | null }) => post<Feedback>(`/api/crm/feedback/${id}/assign`, { userId: b.userId ?? null, status: b.status ?? null }), onSuccess: done, onError: (e) => toast.error(e.message) })
  const resolve = useMutation({ mutationFn: () => post<Feedback>(`/api/crm/feedback/${id}/resolve`, { resolution, goodwillVoucher: Number(voucher) || null, close }), onSuccess: (f) => { done(f); toast.success(f.voucher ? `Resolved · voucher ${f.voucher.code}` : 'Resolved') }, onError: (e) => toast.error(e.message) })
  const f = q.data
  const open = f && (f.summary.status === 'Open' || f.summary.status === 'InProgress')
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={f ? `${f.summary.number} · ${f.summary.subject}` : 'Feedback'} className="max-w-xl">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : f && (
          <div className="space-y-3 text-sm">
            <div className="flex flex-wrap items-center gap-2"><Badge variant={KIND_V[f.summary.kind]}>{f.summary.kind}</Badge><Badge variant={STATUS_V[f.summary.status]}>{f.summary.status}</Badge><Stars n={f.summary.rating} />
              {f.summary.dueAt && open && <span className={cn('text-xs', f.summary.overdue ? 'font-medium text-destructive' : 'text-muted-foreground')}>due {fmtWhen(f.summary.dueAt)}</span>}</div>
            <div className="text-muted-foreground">{f.summary.department} · {CHANNELS.find((c) => c.v === f.summary.channel)?.l} · logged {fmtWhen(f.summary.reportedAt)} by {f.reportedByName}{f.reference ? ` · ${f.reference}` : ''}</div>
            {(f.summary.guestName || f.contact) && <div><b>{f.summary.guestName}</b>{f.contact ? ` · ${f.contact}` : ''}</div>}
            {f.details && <div className="whitespace-pre-wrap rounded-md bg-muted p-2">{f.details}</div>}
            {f.resolution && <div className="rounded-md border border-success/40 p-2"><div className="text-xs text-muted-foreground">Resolved {f.resolvedAt ? fmtWhen(f.resolvedAt) : ''}</div>{f.resolution}{f.voucher && <div className="mt-1 text-xs">Goodwill voucher <span className="font-mono">{f.voucher.code}</span> · {money(f.voucher.value)}</div>}</div>}
            {manager && (
              <div className="space-y-3 border-t pt-3">
                <div className="flex flex-wrap items-end gap-2">
                  <Field label="Owner" className="min-w-48 flex-1"><Select value={f.assignedTo ?? ''} onChange={(e) => e.target.value && assign.mutate({ userId: e.target.value })} disabled={!open}><option value="">Not assigned</option>{staff.data?.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}</Select></Field>
                  {!open && <Button size="sm" variant="outline" onClick={() => assign.mutate({ status: 'InProgress' })} disabled={f.summary.status === 'Closed'}>Reopen</Button>}
                </div>
                {f.summary.status !== 'Closed' && (
                  <form className="space-y-2" onSubmit={(e) => { e.preventDefault(); resolve.mutate() }}>
                    <Field label="Resolution"><Textarea required rows={2} placeholder="What was done and what the guest was told" value={resolution} onChange={(e) => setResolution(e.target.value)} /></Field>
                    <div className="flex flex-wrap items-center gap-3">
                      {has('crm.loyalty.manage') && !f.voucher && <Field label="Goodwill voucher (GH₵)" className="w-44"><Input type="number" min={0} step="1" placeholder="None" value={voucher} onChange={(e) => setVoucher(e.target.value)} /></Field>}
                      <label className="flex items-center gap-2"><input type="checkbox" checked={close} onChange={(e) => setClose(e.target.checked)} /> Close it</label>
                    </div>
                    <DialogFooter><Button type="submit" loading={resolve.isPending}>Resolve</Button></DialogFooter>
                  </form>
                )}
              </div>
            )}
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}
