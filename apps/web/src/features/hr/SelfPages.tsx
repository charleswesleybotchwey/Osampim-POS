import { useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { LogIn, LogOut, Delete, Printer, Plus } from 'lucide-react'
import { get, post } from '@/lib/api'
import { cn } from '@/lib/utils'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Textarea } from '@/components/ui/input'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { StatusBadge, hours, money, monthName, printPayslips, time } from './shared'
import { LeaveDialog } from './PeoplePages'
import { LoanDialog } from './PayPages'
import type { ClockResult, Me } from './types'
import { MyPortal } from './PortalPages'

// ================= clock-in terminal =================

/** A shared terminal by the staff entrance: staff number + PIN on the pad, or a badge scanned into the field (scanners type the code and Enter). */
export function ClockPage() {
  const [number, setNumber] = useState(''); const [pin, setPin] = useState(''); const [step, setStep] = useState<'number' | 'pin'>('number')
  const [result, setResult] = useState<ClockResult | null>(null); const [now, setNow] = useState(new Date())
  const scan = useRef<HTMLInputElement>(null)
  useEffect(() => { const t = setInterval(() => setNow(new Date()), 1000); return () => clearInterval(t) }, [])
  useEffect(() => { if (result) { const t = setTimeout(() => setResult(null), 6000); return () => clearTimeout(t) } }, [result])
  const clock = useMutation({
    mutationFn: (body: { employeeNumber: string | null; pin: string | null; qrToken: string | null }) => post<ClockResult>('/api/hr/clock', body),
    onSuccess: (r) => { setResult(r); setNumber(''); setPin(''); setStep('number'); scan.current?.focus() },
    onError: (e) => { toast.error(e.message); setPin(''); setStep('number'); setNumber(''); scan.current?.focus() },
  })
  const press = (k: string) => {
    if (k === 'del') { step === 'pin' ? setPin(pin.slice(0, -1)) : setNumber(number.slice(0, -1)); return }
    if (k === 'ok') {
      if (step === 'number' && number) { setStep('pin'); return }
      if (step === 'pin' && pin.length >= 4) clock.mutate({ employeeNumber: /^\d+$/.test(number) ? `EMP-${number.padStart(6, '0')}` : number, pin, qrToken: null })
      return
    }
    step === 'pin' ? pin.length < 8 && setPin(pin + k) : number.length < 12 && setNumber(number + k)
  }
  return (
    <div className="mx-auto max-w-md space-y-4 py-4 text-center">
      <div><div className="text-5xl font-semibold tabular-nums">{now.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit', second: '2-digit' })}</div>
        <div className="text-muted-foreground">{now.toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'long' })}</div></div>
      {result ? (
        <div className={cn('rounded-2xl p-6 text-white', result.action === 'in' ? 'bg-success' : 'bg-primary')}>
          {result.action === 'in' ? <LogIn className="mx-auto h-12 w-12" /> : <LogOut className="mx-auto h-12 w-12" />}
          <div className="mt-2 text-2xl font-semibold">{result.action === 'in' ? 'Welcome' : 'Goodbye'}, {result.employeeName.split(' ')[0]}</div>
          <div>{result.action === 'in' ? `Clocked in at ${time(result.at)}${result.shiftName ? ` for ${result.shiftName}` : ''}` : `Clocked out at ${time(result.at)} · ${hours(result.workedMinutes)} worked`}</div>
          {result.lateMinutes > 0 && <div className="mt-1 font-medium">{result.lateMinutes} minutes late</div>}
          {result.overtimeMinutes > 0 && <div className="mt-1">{hours(result.overtimeMinutes)} overtime (for approval)</div>}
        </div>
      ) : (
        <>
          <form onSubmit={(e) => { e.preventDefault(); const v = scan.current?.value.trim(); if (v) { clock.mutate({ employeeNumber: null, pin: null, qrToken: v }); scan.current!.value = '' } }}>
            <Input ref={scan} autoFocus placeholder="Scan your badge…" className="text-center" />
          </form>
          <div className="text-sm text-muted-foreground">or enter your staff number, then your PIN</div>
          <div className="rounded-xl border bg-card p-3 text-2xl tracking-widest">{step === 'number' ? (number || <span className="text-muted-foreground">Staff no.</span>) : ('•'.repeat(pin.length) || <span className="text-muted-foreground">PIN</span>)}</div>
          <div className="grid grid-cols-3 gap-2">{['1', '2', '3', '4', '5', '6', '7', '8', '9', 'del', '0', 'ok'].map((k) => (
            <Button key={k} type="button" variant={k === 'ok' ? 'default' : 'outline'} className="h-16 text-2xl" onClick={() => press(k)} loading={k === 'ok' && clock.isPending}>
              {k === 'del' ? <Delete /> : k === 'ok' ? (step === 'number' ? 'Next' : 'Clock') : k}</Button>))}</div>
        </>
      )}
    </div>
  )
}

// ================= self service =================

export function MePage() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['hr-me'], queryFn: () => get<Me>('/api/hr/me') })
  const [leave, setLeave] = useState(false); const [loan, setLoan] = useState(false); const [ack, setAck] = useState<string | null>(null); const [comment, setComment] = useState('')
  const refresh = () => qc.invalidateQueries({ queryKey: ['hr-me'] })
  const clock = useMutation({ mutationFn: () => post<ClockResult>('/api/hr/me/clock'), onSuccess: (r) => { toast.success(`Clocked ${r.action} at ${time(r.at)}`); refresh() }, onError: (e) => toast.error(e.message) })
  const cancel = useMutation({ mutationFn: (id: string) => post(`/api/hr/me/leave/${id}/cancel`), onSuccess: refresh, onError: (e) => toast.error(e.message) })
  const acknowledge = useMutation({ mutationFn: () => post(`/api/hr/me/appraisals/${ack}/acknowledge`, { comment: comment || null }), onSuccess: () => { setAck(null); refresh() }, onError: (e) => toast.error(e.message) })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const m = q.data!
  const shift = (id: string | null) => m.shifts.find((s) => s.id === id)
  return (
    <>
      <PageHeader title={`${m.employee.firstName} ${m.employee.lastName}`} description={`${m.employee.number} · ${m.employee.position}, ${m.employee.department}`}
        actions={<Button onClick={() => clock.mutate()} loading={clock.isPending} variant={m.clockedIn ? 'outline' : 'default'}>{m.clockedIn ? <><LogOut /> Clock out</> : <><LogIn /> Clock in</>}</Button>} />
      <MyPortal me={m.employee} />
      <div className="grid gap-4 lg:grid-cols-2">
        <section className="rounded-xl border bg-card p-4">
          <div className="mb-2 flex items-center justify-between"><h3 className="font-semibold">My leave {new Date().getFullYear()}</h3><Button size="sm" variant="outline" onClick={() => setLeave(true)}><Plus /> Ask for leave</Button></div>
          <div className="mb-3 grid grid-cols-2 gap-2 sm:grid-cols-3">{m.leave.filter((b) => b.entitlement > 0).map((b) => <div key={b.leaveTypeId} className="rounded-lg bg-muted/50 p-2"><div className="text-xs text-muted-foreground">{b.name}</div><div className="font-semibold">{b.remaining} <span className="text-xs font-normal">of {b.entitlement} left</span></div></div>)}</div>
          <Table><TBody>{m.leaveRequests.length === 0 && <EmptyRow colSpan={3}>No requests.</EmptyRow>}{m.leaveRequests.slice(0, 8).map((l) => (
            <TR key={l.id}><TD>{l.leaveType}<div className="text-xs text-muted-foreground">{l.from}{l.to !== l.from && ` → ${l.to}`} · {l.days} day(s)</div></TD><TD><StatusBadge status={l.status} /></TD>
              <TD className="text-right">{(l.status === 'Pending' || (l.status === 'Approved' && l.from > new Date().toLocaleDateString('en-CA'))) && <Button size="sm" variant="ghost" onClick={() => cancel.mutate(l.id)}>Cancel</Button>}</TD></TR>))}</TBody></Table>
        </section>
        <section className="rounded-xl border bg-card p-4">
          <h3 className="mb-2 font-semibold">My shifts (next two weeks)</h3>
          <div className="flex flex-wrap gap-2">{m.roster.length === 0 && <span className="text-sm text-muted-foreground">Nothing rostered yet.</span>}{m.roster.map((r) => { const s = shift(r.shiftTypeId); return (
            <div key={r.date} className="rounded-lg border px-3 py-2 text-sm" style={s ? { borderColor: s.color } : undefined}><div className="text-xs text-muted-foreground">{new Date(r.date + 'T12:00:00').toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short' })}</div>
              <div className="font-medium">{s ? `${s.name} ${s.start.slice(0, 5)}–${s.end.slice(0, 5)}` : 'Off'}</div></div>) })}</div>
          <h3 className="mb-2 mt-4 font-semibold">Recent clock-ins</h3>
          <Table><TBody>{m.attendance.slice(0, 7).map((a) => <TR key={a.id}><TD>{a.date}</TD><TD>{time(a.clockIn)} – {a.clockOut ? time(a.clockOut) : 'now'}</TD><TD className="text-right">{hours(a.workedMinutes)}{a.lateMinutes > 0 && <span className="ml-2 text-destructive">{a.lateMinutes}m late</span>}</TD></TR>)}</TBody></Table>
        </section>
        <section className="rounded-xl border bg-card p-4">
          <h3 className="mb-2 font-semibold">My payslips</h3>
          <Table><THead><TR><TH>Month</TH><TH className="text-right">Gross</TH><TH className="text-right">Net</TH><TH /></TR></THead><TBody>{m.payslips.length === 0 && <EmptyRow colSpan={4}>No payslips yet.</EmptyRow>}{m.payslips.map((p) => (
            <TR key={p.id}><TD>{monthName(p.year, p.month)}</TD><TD className="text-right tabular-nums">{money(p.gross)}</TD><TD className="text-right font-medium tabular-nums">{money(p.net)}</TD>
              <TD className="text-right"><Button size="sm" variant="ghost" onClick={() => printPayslips([p])}><Printer /></Button></TD></TR>))}</TBody></Table>
        </section>
        <section className="rounded-xl border bg-card p-4">
          <div className="mb-2 flex items-center justify-between"><h3 className="font-semibold">Loans and advances</h3><Button size="sm" variant="outline" onClick={() => setLoan(true)}><Plus /> Ask</Button></div>
          <Table><TBody>{m.loans.length === 0 && <EmptyRow colSpan={3}>None.</EmptyRow>}{m.loans.map((l) => <TR key={l.id}><TD>{l.number}<div className="text-xs text-muted-foreground">{l.reason}</div></TD><TD className="text-right tabular-nums">{money(l.balance)} of {money(l.amount)}</TD><TD><StatusBadge status={l.status} /></TD></TR>)}</TBody></Table>
          <h3 className="mb-2 mt-4 font-semibold">Appraisals</h3>
          <Table><TBody>{m.appraisals.length === 0 && <EmptyRow colSpan={3}>None shared with you yet.</EmptyRow>}{m.appraisals.map((a) => (
            <TR key={a.id}><TD>{a.period}<div className="text-xs text-muted-foreground">by {a.reviewerName} · {a.overallScore.toFixed(1)} / 5</div></TD><TD><StatusBadge status={a.status} /></TD>
              <TD className="text-right">{a.status === 'Shared' && <Button size="sm" onClick={() => setAck(a.id)}>Read &amp; acknowledge</Button>}</TD></TR>))}</TBody></Table>
        </section>
      </div>
      {leave && <LeaveDialog self onClose={() => setLeave(false)} onDone={() => { setLeave(false); refresh() }} />}
      {loan && <LoanDialog self onClose={() => setLoan(false)} onDone={() => { setLoan(false); refresh() }} />}
      {ack && (() => { const a = m.appraisals.find((x) => x.id === ack)!; return (
        <Dialog open onOpenChange={(o) => !o && setAck(null)}><DialogContent title={`${a.period} appraisal`}>
          <Table><TBody>{a.scores.map((s) => <TR key={s.criterion}><TD>{s.criterion}{s.comment && <div className="text-xs text-muted-foreground">{s.comment}</div>}</TD><TD className="text-right">{s.score} / 5</TD></TR>)}</TBody></Table>
          {a.strengths && <p className="text-sm"><b>Strengths:</b> {a.strengths}</p>}{a.improvements && <p className="text-sm"><b>To improve:</b> {a.improvements}</p>}{a.goals && <p className="text-sm"><b>Goals:</b> {a.goals}</p>}
          <Textarea rows={2} placeholder="Your comment (optional)" value={comment} onChange={(e) => setComment(e.target.value)} />
          <DialogFooter><Button onClick={() => acknowledge.mutate()} loading={acknowledge.isPending}>Acknowledge</Button></DialogFooter>
        </DialogContent></Dialog>) })()}
    </>
  )
}
