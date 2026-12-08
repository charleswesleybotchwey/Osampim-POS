import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Trash2, Share2, UtensilsCrossed } from 'lucide-react'
import { get, post, put, del } from '@/lib/api'
import { cn, formatDateTime, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { EmployeeSelect, StatusBadge, addDays, money, todayIso, useComponents, useHrSettings, useLeaveTypes, useShifts } from './shared'
import type { Appraisal, Holiday, LeaveRequest, LeaveStatus, Meal, MealType, Structure } from './types'

// ================= leave =================

export function LeavePage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [status, setStatus] = useState<LeaveStatus | ''>('Pending')
  const q = useQuery({ queryKey: ['hr-leave', status], queryFn: () => get<LeaveRequest[]>('/api/hr/leave', { status: status || undefined }) })
  const [create, setCreate] = useState(false)
  const act = useMutation({
    mutationFn: ({ l, path, body }: { l: LeaveRequest; path: string; body?: unknown }) => post<LeaveRequest>(`/api/hr/leave/${l.id}/${path}`, body ?? {}),
    onSuccess: (l) => { toast.success(`${l.employeeName}: ${l.status.toLowerCase()}`); qc.invalidateQueries({ queryKey: ['hr-leave'] }) }, onError: (e) => toast.error(e.message),
  })
  return (
    <>
      <PageHeader title="Leave" description="Requests from the portal or entered by HR; counted in working days (public holidays excluded), approved by someone other than the employee. Unpaid leave reduces pay."
        actions={has('hr.leave.approve') && <Button onClick={() => setCreate(true)}><Plus /> Leave for an employee</Button>} />
      <Select className="mb-3 h-9 w-36" value={status} onChange={(e) => setStatus(e.target.value as LeaveStatus | '')}><option value="Pending">Pending</option><option value="Approved">Approved</option><option value="Rejected">Rejected</option><option value="">All</option></Select>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>Employee</TH><TH>Leave</TH><TH>Dates</TH><TH className="text-right">Days</TH><TH>Status</TH><TH /></TR></THead>
          <TBody>
            {q.data!.length === 0 && <EmptyRow colSpan={6}>Nothing here.</EmptyRow>}
            {q.data!.map((l) => (
              <TR key={l.id}>
                <TD>{l.employeeName}<div className="text-xs text-muted-foreground">{l.department}</div></TD>
                <TD>{l.leaveType}{!l.paid && <Badge variant="warning" className="ml-1">unpaid</Badge>}<div className="text-xs text-muted-foreground">{l.reason}</div></TD>
                <TD className="whitespace-nowrap">{l.from}{l.to !== l.from && ` → ${l.to}`}</TD><TD className="text-right">{l.days}</TD>
                <TD><StatusBadge status={l.status} />{l.decidedByName && <div className="text-xs text-muted-foreground">{l.decidedByName}{l.decisionNote && `: ${l.decisionNote}`}</div>}</TD>
                <TD className="whitespace-nowrap text-right">{has('hr.leave.approve') && l.status === 'Pending' && <>
                  <Button size="sm" onClick={() => act.mutate({ l, path: 'decide', body: { approve: true, note: null } })}>Approve</Button>
                  <Button size="sm" variant="ghost" onClick={() => { const n = prompt('Why is it refused?'); if (n?.trim()) act.mutate({ l, path: 'decide', body: { approve: false, note: n.trim() } }) }}>Refuse</Button></>}
                  {has('hr.leave.approve') && l.status === 'Approved' && l.from > todayIso() && <Button size="sm" variant="ghost" onClick={() => confirm('Cancel this leave?') && act.mutate({ l, path: 'cancel' })}>Cancel</Button>}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {create && <LeaveDialog onClose={() => setCreate(false)} onDone={() => { setCreate(false); qc.invalidateQueries({ queryKey: ['hr-leave'] }) }} />}
    </>
  )
}

export function LeaveDialog({ self, onClose, onDone }: { self?: boolean; onClose: () => void; onDone: () => void }) {
  const types = useLeaveTypes()
  const [id] = useState(uuid)
  const [emp, setEmp] = useState(''); const [type, setType] = useState(''); const [from, setFrom] = useState(addDays(todayIso(), 1)); const [to, setTo] = useState(addDays(todayIso(), 1)); const [reason, setReason] = useState('')
  const save = useMutation({
    mutationFn: () => post<LeaveRequest>(self ? '/api/hr/me/leave' : '/api/hr/leave', { id, employeeId: self ? null : emp, leaveTypeId: type, from, to, reason }),
    onSuccess: (l) => { toast.success(`${l.days} day(s) of ${l.leaveType.toLowerCase()} requested`); onDone() }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={self ? 'Ask for leave' : 'Leave for an employee'}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          {!self && <Field label="Employee"><EmployeeSelect value={emp} onChange={setEmp} required /></Field>}
          <Field label="Kind of leave"><Select value={type} onChange={(e) => setType(e.target.value)} required><option value="">Choose…</option>{(types.data ?? []).filter((t) => t.isActive).map((t) => <option key={t.id} value={t.id}>{t.name}{!t.paid ? ' (unpaid)' : ''}</option>)}</Select></Field>
          <div className="grid grid-cols-2 gap-3"><Field label="From"><Input type="date" value={from} onChange={(e) => { setFrom(e.target.value); if (to < e.target.value) setTo(e.target.value) }} required /></Field>
            <Field label="To"><Input type="date" value={to} min={from} onChange={(e) => setTo(e.target.value)} required /></Field></div>
          <Field label="Reason"><Textarea rows={2} value={reason} onChange={(e) => setReason(e.target.value)} required /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending} disabled={!type || (!self && !emp)}>Send</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ================= staff meals =================

export function MealsPage() {
  const qc = useQueryClient()
  const settings = useHrSettings()
  const [from, setFrom] = useState(todayIso()); const [to, setTo] = useState(todayIso())
  const q = useQuery({ queryKey: ['hr-meals', from, to], queryFn: () => get<Meal[]>('/api/hr/meals', { from, to }) })
  const [code, setCode] = useState(''); const [meal, setMeal] = useState<MealType>(() => { const h = new Date().getHours(); return h < 11 ? 'Breakfast' : h < 16 ? 'Lunch' : 'Supper' })
  const rec = useMutation({
    mutationFn: () => { const c = code.trim(); return post<Meal>('/api/hr/meals', { id: uuid(), employeeId: null, employeeNumber: /^emp-/i.test(c) ? c : null, qrToken: /^emp-/i.test(c) ? null : c, meal, note: null }) },
    onSuccess: (m) => { m.charged ? toast.warning(`${m.employeeName}: ${m.meal.toLowerCase()} charged ${money(m.value)} (beyond the daily allowance)`) : toast.success(`${m.employeeName}: ${m.meal.toLowerCase()}`); setCode(''); qc.invalidateQueries({ queryKey: ['hr-meals'] }) },
    onError: (e) => { toast.error(e.message); setCode('') },
  })
  const list = q.data ?? []
  return (
    <>
      <PageHeader title="Staff meals" description={`Scan the badge or type the staff number at the staff canteen. ${settings.data?.mealsPerDay ?? 1} meal(s) a day are free; more are charged at ${money(settings.data?.mealValue ?? 0)} and recovered at payroll.`} />
      <form className="mb-4 flex flex-wrap items-end gap-2 rounded-xl border bg-card p-3" onSubmit={(e) => { e.preventDefault(); if (code.trim()) rec.mutate() }}>
        <Field label="Badge or staff number"><Input autoFocus className="w-72" value={code} onChange={(e) => setCode(e.target.value)} placeholder="Scan badge…" /></Field>
        <Field label="Meal"><Select value={meal} onChange={(e) => setMeal(e.target.value as MealType)}><option>Breakfast</option><option>Lunch</option><option>Supper</option></Select></Field>
        <Button type="submit" loading={rec.isPending}><UtensilsCrossed /> Record</Button>
      </form>
      <div className="mb-3 flex items-center gap-2"><Input type="date" className="h-9 w-40" value={from} onChange={(e) => setFrom(e.target.value)} /><span>to</span><Input type="date" className="h-9 w-40" value={to} onChange={(e) => setTo(e.target.value)} />
        <span className="ml-auto text-sm text-muted-foreground">{list.length} meals · cost {money(list.reduce((s, m) => s + m.value, 0))} · charged {money(list.filter((m) => m.charged).reduce((s, m) => s + m.value, 0))}</span></div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>When</TH><TH>Employee</TH><TH>Meal</TH><TH className="text-right">Value</TH><TH /></TR></THead>
          <TBody>{list.length === 0 && <EmptyRow colSpan={5}>No meals.</EmptyRow>}{list.map((m) => (
            <TR key={m.id}><TD>{formatDateTime(m.recordedAt)}</TD><TD>{m.employeeName}</TD><TD>{m.meal}</TD><TD className="text-right tabular-nums">{money(m.value)}</TD><TD>{m.charged && <Badge variant="warning">charged</Badge>}</TD></TR>))}</TBody>
        </Table>
      )}
    </>
  )
}

// ================= appraisals =================

const CRITERIA = ['Quality of work', 'Guest service', 'Punctuality and attendance', 'Teamwork', 'Hygiene and safety', 'Initiative']

export function AppraisalsPage() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['hr-appraisals'], queryFn: () => get<Appraisal[]>('/api/hr/appraisals') })
  const [edit, setEdit] = useState<Appraisal | 'new' | null>(null)
  const share = useMutation({ mutationFn: (a: Appraisal) => post(`/api/hr/appraisals/${a.id}/share`), onSuccess: () => { toast.success('Shared — the employee can read and acknowledge it in the portal'); qc.invalidateQueries({ queryKey: ['hr-appraisals'] }) }, onError: (e) => toast.error(e.message) })
  return (
    <>
      <PageHeader title="Appraisals" description="Score each criterion 1–5, note strengths, improvements and goals, then share it; the employee acknowledges it in the portal." actions={<Button onClick={() => setEdit('new')}><Plus /> Appraisal</Button>} />
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>Employee</TH><TH>Period</TH><TH>Reviewer</TH><TH className="text-right">Score</TH><TH>Status</TH><TH /></TR></THead>
          <TBody>{q.data!.length === 0 && <EmptyRow colSpan={6}>No appraisals yet.</EmptyRow>}{q.data!.map((a) => (
            <TR key={a.id} className="cursor-pointer" onClick={() => setEdit(a)}>
              <TD>{a.employeeName}</TD><TD>{a.period}<div className="text-xs text-muted-foreground">{a.date}</div></TD><TD>{a.reviewerName}</TD>
              <TD className={cn('text-right font-medium', a.overallScore < 3 ? 'text-destructive' : a.overallScore >= 4 ? 'text-success' : '')}>{a.overallScore.toFixed(1)}</TD>
              <TD><StatusBadge status={a.status} />{a.employeeComment && <div className="text-xs text-muted-foreground">“{a.employeeComment}”</div>}</TD>
              <TD className="text-right" onClick={(e) => e.stopPropagation()}>{a.status === 'Draft' && <Button size="sm" variant="outline" onClick={() => share.mutate(a)}><Share2 /> Share</Button>}</TD>
            </TR>))}</TBody>
        </Table>
      )}
      {edit && <AppraisalDialog a={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onDone={() => { setEdit(null); qc.invalidateQueries({ queryKey: ['hr-appraisals'] }) }} />}
    </>
  )
}

function AppraisalDialog({ a, onClose, onDone }: { a: Appraisal | null; onClose: () => void; onDone: () => void }) {
  const locked = !!a && a.status !== 'Draft'
  const [emp, setEmp] = useState(a?.employeeId ?? ''); const [period, setPeriod] = useState(a?.period ?? `${new Date().getFullYear()} year-end`)
  const [scores, setScores] = useState(a?.scores.map((s) => ({ criterion: s.criterion, score: String(s.score), comment: s.comment ?? '' })) ?? CRITERIA.map((c) => ({ criterion: c, score: '', comment: '' })))
  const [strengths, setStrengths] = useState(a?.strengths ?? ''); const [improve, setImprove] = useState(a?.improvements ?? ''); const [goals, setGoals] = useState(a?.goals ?? '')
  const save = useMutation({
    mutationFn: () => { const body = { employeeId: emp, period, date: null, strengths: strengths || null, improvements: improve || null, goals: goals || null, scores: scores.filter((s) => s.score).map((s) => ({ criterion: s.criterion, score: Number(s.score), comment: s.comment || null })) }
      return a ? put(`/api/hr/appraisals/${a.id}`, body) : post('/api/hr/appraisals', body) },
    onSuccess: () => { toast.success('Appraisal saved'); onDone() }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={a ? `${a.employeeName} · ${a.period}` : 'New appraisal'} className="max-w-2xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <fieldset disabled={locked} className="space-y-3">
            <div className="grid grid-cols-2 gap-3">{!a && <Field label="Employee"><EmployeeSelect value={emp} onChange={setEmp} required /></Field>}<Field label="Period"><Input value={period} onChange={(e) => setPeriod(e.target.value)} required /></Field></div>
            {scores.map((s, i) => (
              <div key={i} className="flex items-center gap-2">
                <Input className="flex-1" value={s.criterion} onChange={(e) => setScores(scores.map((x, k) => (k === i ? { ...x, criterion: e.target.value } : x)))} />
                <Select className="w-20" value={s.score} onChange={(e) => setScores(scores.map((x, k) => (k === i ? { ...x, score: e.target.value } : x)))}><option value="">—</option>{[1, 2, 3, 4, 5].map((n) => <option key={n}>{n}</option>)}</Select>
                <Input className="flex-1" placeholder="Comment" value={s.comment} onChange={(e) => setScores(scores.map((x, k) => (k === i ? { ...x, comment: e.target.value } : x)))} />
              </div>))}
            <Field label="Strengths"><Textarea rows={2} value={strengths} onChange={(e) => setStrengths(e.target.value)} /></Field>
            <Field label="To improve"><Textarea rows={2} value={improve} onChange={(e) => setImprove(e.target.value)} /></Field>
            <Field label="Goals for the next period"><Textarea rows={2} value={goals} onChange={(e) => setGoals(e.target.value)} /></Field>
          </fieldset>
          {a?.employeeComment && <p className="text-sm">Employee's comment: “{a.employeeComment}”</p>}
          {!locked && <DialogFooter><Button type="submit" loading={save.isPending} disabled={!emp}>Save draft</Button></DialogFooter>}
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ================= setup =================

export function SetupPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has)('hr.employees.manage')
  const comps = useComponents(); const shifts = useShifts(); const types = useLeaveTypes()
  const structures = useQuery({ queryKey: ['hr-structures'], queryFn: () => get<Structure[]>('/api/hr/structures') })
  const year = new Date().getFullYear()
  const holidays = useQuery({ queryKey: ['hr-holidays', year], queryFn: () => get<Holiday[]>('/api/hr/holidays', { year }) })
  const refresh = (k: string) => qc.invalidateQueries({ queryKey: [k] })
  const saveComp = useMutation({ mutationFn: (b: { id?: string; code: string; name: string; kind: string; taxable: boolean; isActive: boolean }) => b.id ? put(`/api/hr/components/${b.id}`, b) : post('/api/hr/components', b), onSuccess: () => refresh('hr-components'), onError: (e) => toast.error(e.message) })
  const saveShift = useMutation({ mutationFn: (b: { code: string; name: string; start: string; end: string; breakMinutes: number; color: string }) => post('/api/hr/shifts', b), onSuccess: () => refresh('hr-shifts'), onError: (e) => toast.error(e.message) })
  const addHol = useMutation({ mutationFn: (b: { date: string; name: string }) => post('/api/hr/holidays', b), onSuccess: () => refresh('hr-holidays'), onError: (e) => toast.error(e.message) })
  const delHol = useMutation({ mutationFn: (id: string) => del(`/api/hr/holidays/${id}`), onSuccess: () => refresh('hr-holidays'), onError: (e) => toast.error(e.message) })
  const saveStruct = useMutation({ mutationFn: (b: { name: string; basicSalary: number; items: { componentId: string; amount: number; percent: number }[] }) => post('/api/hr/structures', b), onSuccess: () => refresh('hr-structures'), onError: (e) => toast.error(e.message) })
  const Section = ({ title, children, action }: { title: string; children: React.ReactNode; action?: React.ReactNode }) => (
    <section className="rounded-xl border bg-card p-4"><div className="mb-2 flex items-center justify-between"><h3 className="font-semibold">{title}</h3>{can && action}</div>{children}</section>)
  return (
    <>
      <PageHeader title="HR setup" description="Allowances and deductions, salary structures, shifts, leave types and public holidays. Rates (SSNIT, PAYE bands, overtime) are in Settings → System under hr." />
      <div className="grid gap-4 lg:grid-cols-2">
        <Section title="Allowances and deductions" action={<Button size="sm" variant="outline" onClick={() => { const name = prompt('Name (e.g. Uniform allowance)'); const code = name && prompt('Short code (e.g. UNIF)'); const ded = code && confirm('Is it a deduction? (OK = deduction, Cancel = allowance)'); if (name && code) saveComp.mutate({ code, name, kind: ded ? 'Deduction' : 'Earning', taxable: !ded, isActive: true }) }}><Plus /> Add</Button>}>
          <Table><TBody>{(comps.data ?? []).map((c) => <TR key={c.id}><TD className="font-mono text-xs">{c.code}</TD><TD>{c.name}</TD><TD>{c.kind === 'Earning' ? <Badge variant="success">allowance{c.taxable ? '' : ', tax-free'}</Badge> : <Badge variant="secondary">deduction</Badge>}</TD>
            <TD className="text-right">{can && <Button size="sm" variant="ghost" onClick={() => saveComp.mutate({ ...c, isActive: !c.isActive })}>{c.isActive ? 'Disable' : 'Enable'}</Button>}</TD></TR>)}</TBody></Table>
        </Section>
        <Section title="Salary structures" action={<Button size="sm" variant="outline" onClick={() => { const name = prompt('Grade name (e.g. Supervisor)'); const basic = name && prompt('Monthly basic'); if (name && basic) saveStruct.mutate({ name, basicSalary: Number(basic), items: [] }) }}><Plus /> Add</Button>}>
          <Table><TBody>{(structures.data ?? []).length === 0 && <EmptyRow colSpan={2}>None yet — grades you can apply to employees.</EmptyRow>}{(structures.data ?? []).map((s) => <TR key={s.id}><TD>{s.name}</TD><TD className="text-right tabular-nums">{money(s.basicSalary)}{s.items.length > 0 && <div className="text-xs text-muted-foreground">{s.items.map((i) => i.name).join(', ')}</div>}</TD></TR>)}</TBody></Table>
        </Section>
        <Section title="Shifts" action={<Button size="sm" variant="outline" onClick={() => { const code = prompt('Code (e.g. SPLIT)'); const name = code && prompt('Name'); const start = name && prompt('Start (HH:mm)', '10:00'); const end = start && prompt('End (HH:mm)', '18:00'); if (code && name && start && end) saveShift.mutate({ code, name, start: `${start}:00`, end: `${end}:00`, breakMinutes: 30, color: '#0ea5e9' }) }}><Plus /> Add</Button>}>
          <Table><TBody>{(shifts.data ?? []).map((s) => <TR key={s.id}><TD><span className="mr-2 inline-block h-3 w-3 rounded" style={{ background: s.color }} />{s.code}</TD><TD>{s.name}</TD><TD>{s.start.slice(0, 5)}–{s.end.slice(0, 5)}</TD><TD className="text-right">{s.breakMinutes} min break</TD></TR>)}</TBody></Table>
        </Section>
        <Section title="Leave types">
          <Table><TBody>{(types.data ?? []).map((t) => <TR key={t.id}><TD>{t.name}</TD><TD>{t.usesEmployeeEntitlement ? "employee's entitlement" : t.daysPerYear ? `${t.daysPerYear} ${t.calendarDays ? 'calendar' : 'working'} days a year` : 'no limit'}</TD><TD>{!t.paid && <Badge variant="warning">unpaid</Badge>}</TD></TR>)}</TBody></Table>
        </Section>
        <Section title={`Public holidays ${year}`} action={<Button size="sm" variant="outline" onClick={() => { const date = prompt('Date (yyyy-mm-dd)'); const name = date && prompt('Name (e.g. Good Friday, Eid al-Fitr)'); if (date && name) addHol.mutate({ date, name }) }}><Plus /> Add</Button>}>
          <p className="mb-2 text-xs text-muted-foreground">Fixed dates are added automatically; add Easter and the Eids each year, and check against the government's gazette.</p>
          <Table><TBody>{(holidays.data ?? []).map((h) => <TR key={h.id}><TD className="whitespace-nowrap">{new Date(h.date + 'T12:00:00').toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short' })}</TD><TD>{h.name}</TD>
            <TD className="text-right">{can && <Button size="icon" variant="ghost" onClick={() => confirm(`Remove ${h.name}?`) && delHol.mutate(h.id)} aria-label="Remove"><Trash2 /></Button>}</TD></TR>)}</TBody></Table>
        </Section>
      </div>
    </>
  )
}
