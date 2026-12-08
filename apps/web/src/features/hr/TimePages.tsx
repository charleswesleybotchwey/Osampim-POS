import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Upload, Copy, ChevronLeft, ChevronRight, Check } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { cn, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { DepartmentSelect, EmployeeSelect, addDays, hours, monday, time, todayIso } from './shared'
import type { Attendance, AttendanceSummary, Roster } from './types'

// ================= attendance =================

export function AttendancePage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [from, setFrom] = useState(addDays(todayIso(), -6)); const [to, setTo] = useState(todayIso())
  const [view, setView] = useState<'records' | 'summary'>('records')
  const recs = useQuery({ queryKey: ['hr-att', from, to], queryFn: () => get<Attendance[]>('/api/hr/attendance', { from, to }) })
  const summ = useQuery({ queryKey: ['hr-att-sum', from, to], queryFn: () => get<AttendanceSummary[]>('/api/hr/attendance/summary', { from, to }), enabled: view === 'summary' })
  const [edit, setEdit] = useState<Attendance | 'new' | null>(null); const [importing, setImporting] = useState(false)
  const refresh = () => { qc.invalidateQueries({ queryKey: ['hr-att'] }); qc.invalidateQueries({ queryKey: ['hr-att-sum'] }) }
  const ot = useMutation({ mutationFn: ({ a, approve }: { a: Attendance; approve: boolean }) => post(`/api/hr/attendance/${a.id}/overtime`, { approve, note: null }), onSuccess: refresh, onError: (e) => toast.error(e.message) })
  const manage = has('hr.attendance.manage')
  return (
    <>
      <PageHeader title="Attendance" description="Clock-ins from the PIN pad, badges and the biometric reader. Lateness and overtime are measured against the roster; overtime is paid once approved."
        actions={manage && <><Button variant="outline" onClick={() => setImporting(true)}><Upload /> Import punches</Button><Button onClick={() => setEdit('new')}><Plus /> Record</Button></>} />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <Input type="date" className="h-9 w-40" value={from} onChange={(e) => setFrom(e.target.value)} /><span>to</span><Input type="date" className="h-9 w-40" value={to} onChange={(e) => setTo(e.target.value)} />
        <div className="ml-2 flex gap-1">{(['records', 'summary'] as const).map((v) => <Button key={v} size="sm" variant={view === v ? 'default' : 'outline'} onClick={() => setView(v)}>{v === 'records' ? 'Records' : 'Summary'}</Button>)}</div>
      </div>
      {view === 'records' ? (recs.isLoading ? <Loading /> : recs.error ? <ErrorBox error={recs.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Employee</TH><TH>Date</TH><TH>In</TH><TH>Out</TH><TH>Shift</TH><TH className="text-right">Worked</TH><TH className="text-right">Late</TH><TH className="text-right">Overtime</TH></TR></THead>
            <TBody>
              {recs.data!.length === 0 && <EmptyRow colSpan={8}>No attendance in this period.</EmptyRow>}
              {recs.data!.map((a) => (
                <TR key={a.id} className={cn(manage && 'cursor-pointer')} onClick={() => manage && setEdit(a)}>
                  <TD>{a.employeeName}<div className="text-xs text-muted-foreground">{a.employeeNumber} · {a.method}{a.editReason && ` · edited: ${a.editReason}`}</div></TD>
                  <TD>{a.date}</TD><TD>{time(a.clockIn)}</TD><TD>{a.clockOut ? time(a.clockOut) : <Badge variant="success">In</Badge>}</TD><TD className="text-sm">{a.shiftName ?? '—'}</TD>
                  <TD className="text-right tabular-nums">{hours(a.workedMinutes)}</TD>
                  <TD className={cn('text-right tabular-nums', a.lateMinutes > 0 && 'text-destructive')}>{a.lateMinutes ? `${a.lateMinutes}m` : '—'}</TD>
                  <TD className="text-right tabular-nums" onClick={(e) => e.stopPropagation()}>{a.overtimeMinutes > 0 ? <span className="inline-flex items-center gap-1">{hours(a.overtimeMinutes)}
                    {manage ? <Button size="sm" variant={a.overtimeApproved ? 'default' : 'outline'} onClick={() => ot.mutate({ a, approve: !a.overtimeApproved })}><Check />{a.overtimeApproved ? 'Approved' : 'Approve'}</Button>
                      : a.overtimeApproved && <Badge variant="success">approved</Badge>}</span> : '—'}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )) : (summ.isLoading ? <Loading /> : summ.error ? <ErrorBox error={summ.error} /> : (
        <Table>
          <THead><TR><TH>Employee</TH><TH className="text-right">Days</TH><TH className="text-right">Rostered</TH><TH className="text-right">Absent</TH><TH className="text-right">Late (days / min)</TH><TH className="text-right">Hours</TH><TH className="text-right">Overtime (approved)</TH></TR></THead>
          <TBody>{summ.data!.map((s) => (
            <TR key={s.employeeId}><TD>{s.employeeName}<div className="text-xs text-muted-foreground">{s.department}</div></TD><TD className="text-right">{s.daysWorked}</TD><TD className="text-right">{s.rosteredDays}</TD>
              <TD className={cn('text-right', s.absences > 0 && 'font-medium text-destructive')}>{s.absences}</TD><TD className="text-right">{s.lateDays} / {s.lateMinutes}</TD>
              <TD className="text-right tabular-nums">{s.hoursWorked}</TD><TD className="text-right tabular-nums">{s.overtimeHours} ({s.approvedOvertimeHours})</TD></TR>))}</TBody>
        </Table>
      ))}
      {edit && <RecordDialog rec={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onDone={() => { setEdit(null); refresh() }} />}
      {importing && <ImportDialog onClose={() => setImporting(false)} onDone={() => { setImporting(false); refresh() }} />}
    </>
  )
}

const local = (iso: string | null) => (iso ? new Date(new Date(iso).getTime() - new Date().getTimezoneOffset() * 60000).toISOString().slice(0, 16) : '')

function RecordDialog({ rec, onClose, onDone }: { rec: Attendance | null; onClose: () => void; onDone: () => void }) {
  const [id] = useState(() => rec?.id ?? uuid())
  const [emp, setEmp] = useState(rec?.employeeId ?? ''); const [inAt, setIn] = useState(local(rec?.clockIn ?? null)); const [outAt, setOut] = useState(local(rec?.clockOut ?? null)); const [reason, setReason] = useState('')
  const save = useMutation({
    mutationFn: () => post<Attendance>('/api/hr/attendance', { id, employeeId: emp, clockIn: new Date(inAt).toISOString(), clockOut: outAt ? new Date(outAt).toISOString() : null, reason }),
    onSuccess: (a) => { toast.success(`${a.employeeName}: ${hours(a.workedMinutes)} worked${a.lateMinutes ? `, ${a.lateMinutes} min late` : ''}`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={rec ? `Correct ${rec.employeeName}'s record` : 'Record attendance'} description="Lateness and overtime are worked out again from the roster.">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          {!rec && <Field label="Employee"><EmployeeSelect value={emp} onChange={setEmp} required /></Field>}
          <div className="grid grid-cols-2 gap-3"><Field label="Clock in"><Input type="datetime-local" value={inAt} onChange={(e) => setIn(e.target.value)} required /></Field>
            <Field label="Clock out"><Input type="datetime-local" value={outAt} onChange={(e) => setOut(e.target.value)} /></Field></div>
          <Field label="Why"><Input value={reason} onChange={(e) => setReason(e.target.value)} required placeholder="Forgot to clock out; reader was down…" /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending} disabled={!emp}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function ImportDialog({ onClose, onDone }: { onClose: () => void; onDone: () => void }) {
  const [text, setText] = useState('')
  const rows = useMemo(() => text.split(/\r?\n/).map((l) => l.split(/[,\t;]/).map((x) => x.trim())).filter((c) => c.length >= 2 && c[0] && !isNaN(Date.parse(c.slice(1).join(' ').replace(/\//g, '-'))))
    .map((c) => ({ employeeNumber: c[0], at: c.slice(1).join(' ').replace(/\//g, '-').replace(' ', 'T') })), [text])
  const save = useMutation({
    mutationFn: () => post<{ records: number; skipped: number; unknown: string[] }>('/api/hr/attendance/import', { punches: rows }),
    onSuccess: (r) => { toast.success(`${r.records} records added, ${r.skipped} days already recorded${r.unknown.length ? `; unknown staff numbers: ${r.unknown.join(', ')}` : ''}`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Import biometric punches" description="Paste the reader's export: staff number, then date and time (one punch per line). The first and last punch of each day become the clock-in and clock-out.">
        <Textarea rows={10} className="font-mono text-xs" value={text} onChange={(e) => setText(e.target.value)} placeholder={'EMP-000001, 2026-12-07 07:58\nEMP-000001, 2026-12-07 16:04'} />
        <DialogFooter><span className="mr-auto text-sm text-muted-foreground">{rows.length} punches read</span><Button onClick={() => save.mutate()} loading={save.isPending} disabled={rows.length === 0}>Import</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

// ================= roster =================

export function RosterPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has)('hr.rosters.manage')
  const [week, setWeek] = useState(monday(todayIso())); const [dept, setDept] = useState('')
  const q = useQuery({ queryKey: ['hr-roster', week, dept], queryFn: () => get<Roster>('/api/hr/roster', { from: week, to: addDays(week, 6), department: dept || undefined }) })
  const days = Array.from({ length: 7 }, (_, i) => addDays(week, i))
  const save = useMutation({
    mutationFn: (cell: { employeeId: string; date: string; shiftTypeId: string | null; clear: boolean }) => put('/api/hr/roster', { cells: [{ employeeId: cell.employeeId, date: cell.date, shiftTypeId: cell.shiftTypeId, note: null }], clear: cell.clear }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['hr-roster'] }), onError: (e) => toast.error(e.message),
  })
  const copy = useMutation({
    mutationFn: () => post<{ saved: number }>('/api/hr/roster/copy', { fromWeek: addDays(week, -7), toWeek: week }),
    onSuccess: (r) => { toast.success(`${r.saved} shifts copied from last week`); qc.invalidateQueries({ queryKey: ['hr-roster'] }) }, onError: (e) => toast.error(e.message),
  })
  const r = q.data
  return (
    <>
      <PageHeader title="Roster" description="Who works which shift. Clock-ins are matched to the rostered shift for lateness and overtime; approved leave and public holidays are shown."
        actions={can && <Button variant="outline" onClick={() => copy.mutate()} loading={copy.isPending}><Copy /> Copy last week</Button>} />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <Button size="icon" variant="outline" onClick={() => setWeek(addDays(week, -7))} aria-label="Previous week"><ChevronLeft /></Button>
        <span className="text-sm font-medium">Week of {new Date(week + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })}</span>
        <Button size="icon" variant="outline" onClick={() => setWeek(addDays(week, 7))} aria-label="Next week"><ChevronRight /></Button>
        <DepartmentSelect className="h-9 w-48" value={dept} onChange={setDept} all />
        {r && <div className="ml-auto flex flex-wrap gap-2 text-xs">{r.shifts.map((s) => <span key={s.id} className="flex items-center gap-1"><span className="h-3 w-3 rounded" style={{ background: s.color }} />{s.code} {s.start.slice(0, 5)}–{s.end.slice(0, 5)}</span>)}</div>}
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : r && (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Employee</TH>{days.map((d) => { const h = r.holidays.find((x) => x.date === d); return <TH key={d} className={cn('text-center', h && 'bg-warning/10')} title={h?.name}>{new Date(d + 'T12:00:00').toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric' })}{h && <div className="text-[10px] font-normal">{h.name}</div>}</TH> })}</TR></THead>
            <TBody>
              {r.employees.length === 0 && <EmptyRow colSpan={8}>No employees.</EmptyRow>}
              {r.employees.map((e) => (
                <TR key={e.id}>
                  <TD className="whitespace-nowrap">{e.name}<div className="text-xs text-muted-foreground">{e.department}</div></TD>
                  {days.map((d) => {
                    const cell = r.cells.find((c) => c.employeeId === e.id && c.date === d); const leave = r.leave.some((c) => c.employeeId === e.id && c.date === d)
                    const shift = r.shifts.find((s) => s.id === cell?.shiftTypeId)
                    return (
                      <TD key={d} className="p-1 text-center">
                        {leave ? <Badge variant="secondary">Leave</Badge> : can ? (
                          <select className="h-8 w-full rounded-md border bg-background px-1 text-xs" style={shift ? { background: shift.color, color: '#fff' } : undefined}
                            value={cell ? (cell.shiftTypeId ?? 'off') : ''}
                            onChange={(x) => save.mutate({ employeeId: e.id, date: d, shiftTypeId: x.target.value && x.target.value !== 'off' ? x.target.value : null, clear: x.target.value === '' })}>
                            <option value="">—</option><option value="off">Off</option>{r.shifts.map((s) => <option key={s.id} value={s.id}>{s.code}</option>)}
                          </select>
                        ) : <span className="text-xs">{shift?.code ?? (cell ? 'Off' : '—')}</span>}
                      </TD>
                    )
                  })}
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
    </>
  )
}
