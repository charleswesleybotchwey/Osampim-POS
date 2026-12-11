import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, KeyRound, QrCode, UserX, UserCheck, Printer, Trash2 } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import type { User } from '@/features/settings/types'
import { DepartmentSelect, QrImage, StatusBadge, money, printBadges, todayIso, useComponents, useHrSettings } from './shared'
import type { Employee, EmployeeStatus, EmployeeSummary, LeaveBalance, Structure } from './types'
import { CustomFieldsPanel } from '@/features/automation/FieldsPage'

export function EmployeesPage() {
  const has = useSession((s) => s.has)
  const [search, setSearch] = useState(''); const [dept, setDept] = useState(''); const [status, setStatus] = useState<EmployeeStatus | ''>('Active')
  const list = useQuery({ queryKey: ['hr-employees', status, search, dept], queryFn: () => get<EmployeeSummary[]>('/api/hr/employees', { status: status || undefined, search: search || undefined, department: dept || undefined }) })
  const [edit, setEdit] = useState<string | 'new' | null>(null)
  const badges = async () => {
    const full = await Promise.all((list.data ?? []).map((e) => get<Employee>(`/api/hr/employees/${e.id}`)))
    printBadges(full.map((e) => ({ name: `${e.firstName} ${e.lastName}`, number: e.number, position: e.position, qrToken: e.qrToken })))
  }
  return (
    <>
      <PageHeader title="Employees" description="Staff records, pay, clock-in PIN and badge, and the login used for the self-service portal."
        actions={<>
          <Button variant="outline" onClick={badges} disabled={!list.data?.length}><Printer /> Badges</Button>
          {has('hr.employees.manage') && <Button onClick={() => setEdit('new')}><Plus /> Employee</Button>}
        </>} />
      <div className="mb-3 flex flex-wrap gap-2">
        <Input className="h-9 w-56" placeholder="Search name, number, position" value={search} onChange={(e) => setSearch(e.target.value)} />
        <DepartmentSelect className="h-9 w-48" value={dept} onChange={setDept} all />
        <Select className="h-9 w-36" value={status} onChange={(e) => setStatus(e.target.value as EmployeeStatus | '')}><option value="Active">Active</option><option value="Terminated">Left</option><option value="">All</option></Select>
      </div>
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Employee</TH><TH>Department</TH><TH>Type</TH><TH>Since</TH><TH>Today</TH><TH /></TR></THead>
            <TBody>
              {list.data!.length === 0 && <EmptyRow colSpan={6}>No employees.</EmptyRow>}
              {list.data!.map((e) => (
                <TR key={e.id} className="cursor-pointer" onClick={() => setEdit(e.id)}>
                  <TD><div className="font-medium">{e.name}</div><div className="text-xs text-muted-foreground">{e.number}{e.phone && ` · ${e.phone}`}</div></TD>
                  <TD>{e.department}<div className="text-xs text-muted-foreground">{e.position}</div></TD>
                  <TD>{e.employmentType}</TD><TD>{e.hireDate}</TD>
                  <TD>{e.onLeaveToday ? <Badge variant="secondary">On leave</Badge> : e.clockedIn ? <Badge variant="success">In</Badge> : <span className="text-muted-foreground">—</span>}</TD>
                  <TD className="text-right">{e.status !== 'Active' && <StatusBadge status={e.status} />}{!e.hasPin && e.status === 'Active' && <span className="text-xs text-muted-foreground">no PIN</span>}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      {edit && <EmployeeDialog id={edit === 'new' ? null : edit} onClose={() => setEdit(null)} />}
    </>
  )
}

interface ItemRow { componentId: string; amount: string; percent: string }

function EmployeeDialog({ id, onClose }: { id: string | null; onClose: () => void }) {
  const qc = useQueryClient()
  const can = useSession((s) => s.has)('hr.employees.manage')
  const q = useQuery({ queryKey: ['hr-employee', id], queryFn: () => get<Employee>(`/api/hr/employees/${id}`), enabled: !!id })
  if (id && q.isLoading) return null
  if (id && q.error) return <Dialog open onOpenChange={(o) => !o && onClose()}><DialogContent title="Employee"><ErrorBox error={q.error} /></DialogContent></Dialog>
  return <EmployeeForm e={q.data ?? null} can={can} onClose={onClose} onSaved={() => { qc.invalidateQueries({ queryKey: ['hr-employees'] }); qc.invalidateQueries({ queryKey: ['hr-employee', id] }) }} />
}

function EmployeeForm({ e, can, onClose, onSaved }: { e: Employee | null; can: boolean; onClose: () => void; onSaved: () => void }) {
  const qc = useQueryClient()
  const settings = useHrSettings(); const comps = useComponents()
  const users = useQuery({ queryKey: ['users-for-hr'], queryFn: () => get<{ items: User[] }>('/api/users', { pageSize: 500 }).then((r) => r.items).catch(() => [] as User[]), enabled: can })
  const structures = useQuery({ queryKey: ['hr-structures'], queryFn: () => get<Structure[]>('/api/hr/structures') })
  const balances = useQuery({ queryKey: ['hr-balances', e?.id], queryFn: () => get<LeaveBalance[]>(`/api/hr/employees/${e!.id}/leave-balances`), enabled: !!e })
  const [tab, setTab] = useState<'person' | 'job' | 'pay' | 'access'>('person')
  const [f, setF] = useState(() => ({
    firstName: e?.firstName ?? '', lastName: e?.lastName ?? '', otherNames: e?.otherNames ?? '', gender: e?.gender ?? '', dateOfBirth: e?.dateOfBirth ?? '', phone: e?.phone ?? '', email: e?.email ?? '',
    address: e?.address ?? '', emergencyContact: e?.emergencyContact ?? '', ghanaCard: e?.ghanaCard ?? '', ssnitNumber: e?.ssnitNumber ?? '', department: e?.department ?? '', position: e?.position ?? '',
    employmentType: e?.employmentType ?? 'Permanent', hireDate: e?.hireDate ?? todayIso(), basicSalary: String(e?.basicSalary ?? ''), hourlyRate: String(e?.hourlyRate ?? ''), payMethod: e?.payMethod ?? 'Bank',
    bankName: e?.bankName ?? '', bankAccount: e?.bankAccount ?? '', momoNumber: e?.momoNumber ?? '', ssnitExempt: e?.ssnitExempt ?? false, nonResident: e?.nonResident ?? false,
    annualLeaveDays: String(e?.annualLeaveDays ?? settings.data?.annualLeaveDays ?? 15), userId: e?.userId ?? '',
  }))
  const [items, setItems] = useState<ItemRow[]>(e?.payItems.map((i) => ({ componentId: i.componentId, amount: i.amount ? String(i.amount) : '', percent: i.percent ? String(i.percent) : '' })) ?? [])
  const set = (p: Partial<typeof f>) => setF({ ...f, ...p })
  const casual = f.employmentType === 'Casual'
  const save = useMutation({
    mutationFn: () => {
      const body = { ...f, otherNames: f.otherNames || null, gender: f.gender || null, dateOfBirth: f.dateOfBirth || null, phone: f.phone || null, email: f.email || null, address: f.address || null,
        emergencyContact: f.emergencyContact || null, ghanaCard: f.ghanaCard || null, ssnitNumber: f.ssnitNumber || null, basicSalary: Number(f.basicSalary) || 0, hourlyRate: Number(f.hourlyRate) || 0,
        bankName: f.bankName || null, bankAccount: f.bankAccount || null, momoNumber: f.momoNumber || null, annualLeaveDays: Number(f.annualLeaveDays) || null, userId: f.userId || null,
        payItems: items.filter((i) => i.componentId).map((i) => ({ componentId: i.componentId, amount: Number(i.amount) || 0, percent: Number(i.percent) || 0 })) }
      return e ? put<Employee>(`/api/hr/employees/${e.id}`, body) : post<Employee>('/api/hr/employees', body)
    },
    onSuccess: (x) => { toast.success(`${x.firstName} ${x.lastName} saved (${x.number})`); onSaved(); if (!e) onClose() },
    onError: (err) => toast.error(err.message),
  })
  const act = useMutation({
    mutationFn: ({ path, body }: { path: string; body?: unknown }) => post<Employee>(`/api/hr/employees/${e!.id}/${path}`, body ?? {}),
    onSuccess: () => { toast.success('Saved'); onSaved(); qc.invalidateQueries({ queryKey: ['hr-employee', e?.id] }) },
    onError: (err) => toast.error(err.message),
  })
  const gross = (Number(f.basicSalary) || 0) + items.reduce((s, i) => { const c = comps.data?.find((x) => x.id === i.componentId); return c?.kind === 'Earning' ? s + (Number(i.amount) || 0) + (Number(f.basicSalary) || 0) * (Number(i.percent) || 0) / 100 : s }, 0)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={e ? `${e.firstName} ${e.lastName} · ${e.number}` : 'New employee'} className="max-w-3xl">
        <div className="flex gap-1">{(['person', 'job', 'pay', 'access'] as const).filter((t) => e || t !== 'access').map((t) => (
          <button key={t} type="button" onClick={() => setTab(t)} className={cn('rounded-full px-3 py-1.5 text-sm', tab === t ? 'bg-primary text-primary-foreground' : 'bg-secondary')}>
            {{ person: 'Personal', job: 'Job & leave', pay: 'Pay', access: 'Clock-in & portal' }[t]}</button>))}
          {e && e.status !== 'Active' && <span className="ml-auto"><StatusBadge status={e.status} /></span>}
        </div>
        <form data-draft className="space-y-3" onSubmit={(x) => { x.preventDefault(); save.mutate() }}>
          <fieldset disabled={!can} className="space-y-3">
            {tab === 'person' && <div className="grid gap-3 sm:grid-cols-3">
              <Field label="First name"><Input value={f.firstName} onChange={(x) => set({ firstName: x.target.value })} required /></Field>
              <Field label="Last name"><Input value={f.lastName} onChange={(x) => set({ lastName: x.target.value })} required /></Field>
              <Field label="Other names"><Input value={f.otherNames} onChange={(x) => set({ otherNames: x.target.value })} /></Field>
              <Field label="Gender"><Select value={f.gender} onChange={(x) => set({ gender: x.target.value })}><option value="">—</option><option>Female</option><option>Male</option></Select></Field>
              <Field label="Date of birth"><Input type="date" value={f.dateOfBirth} onChange={(x) => set({ dateOfBirth: x.target.value })} /></Field>
              <Field label="Phone"><Input value={f.phone} onChange={(x) => set({ phone: x.target.value })} /></Field>
              <Field label="Email"><Input type="email" value={f.email} onChange={(x) => set({ email: x.target.value })} /></Field>
              <Field label="Ghana Card (TIN)"><Input value={f.ghanaCard} onChange={(x) => set({ ghanaCard: x.target.value })} placeholder="GHA-000000000-0" /></Field>
              <Field label="SSNIT number"><Input value={f.ssnitNumber} onChange={(x) => set({ ssnitNumber: x.target.value })} /></Field>
              <Field label="Address" className="sm:col-span-2"><Input value={f.address} onChange={(x) => set({ address: x.target.value })} /></Field>
              <Field label="Emergency contact"><Input value={f.emergencyContact} onChange={(x) => set({ emergencyContact: x.target.value })} /></Field>
            </div>}
            {tab === 'job' && <div className="space-y-3"><div className="grid gap-3 sm:grid-cols-3">
              <Field label="Department"><DepartmentSelect value={f.department} onChange={(v) => set({ department: v })} /></Field>
              <Field label="Position"><Input value={f.position} onChange={(x) => set({ position: x.target.value })} required /></Field>
              <Field label="Employment"><Select value={f.employmentType} onChange={(x) => set({ employmentType: x.target.value as typeof f.employmentType })}>{['Permanent', 'Contract', 'Casual', 'Intern'].map((t) => <option key={t}>{t}</option>)}</Select></Field>
              <Field label="Hired on"><Input type="date" value={f.hireDate} onChange={(x) => set({ hireDate: x.target.value })} required /></Field>
              <Field label="Annual leave (days)"><Input type="number" min={0} value={f.annualLeaveDays} onChange={(x) => set({ annualLeaveDays: x.target.value })} /></Field>
            </div>
              {balances.data && <div className="flex flex-wrap gap-2 text-xs">{balances.data.filter((b) => b.entitlement > 0).map((b) => <span key={b.leaveTypeId} className="rounded-full bg-muted px-2 py-1">{b.name}: {b.remaining} of {b.entitlement} left</span>)}</div>}
              {e?.status === 'Terminated' && <p className="text-sm text-muted-foreground">Left on {e.endDate}: {e.endReason}</p>}
            </div>}
            {tab === 'pay' && <div className="space-y-3">
              <div className="grid gap-3 sm:grid-cols-3">
                {casual ? <Field label="Hourly rate"><Input type="number" step="0.01" min={0} value={f.hourlyRate} onChange={(x) => set({ hourlyRate: x.target.value })} required /></Field>
                  : <Field label="Monthly basic salary"><Input type="number" step="0.01" min={0} value={f.basicSalary} onChange={(x) => set({ basicSalary: x.target.value })} required /></Field>}
                <Field label="Paid by"><Select value={f.payMethod} onChange={(x) => set({ payMethod: x.target.value as typeof f.payMethod })}><option value="Bank">Bank</option><option value="MobileMoney">Mobile money</option><option value="Cash">Cash</option></Select></Field>
                {f.payMethod === 'Bank' && <><Field label="Bank"><Input value={f.bankName} onChange={(x) => set({ bankName: x.target.value })} placeholder="GCB, Ecobank…" /></Field>
                  <Field label="Account number"><Input value={f.bankAccount} onChange={(x) => set({ bankAccount: x.target.value })} /></Field></>}
                {f.payMethod === 'MobileMoney' && <Field label="MoMo number"><Input value={f.momoNumber} onChange={(x) => set({ momoNumber: x.target.value })} /></Field>}
              </div>
              <div className="flex flex-wrap gap-4 text-sm">
                <label className="flex items-center gap-2"><input type="checkbox" checked={f.ssnitExempt} onChange={(x) => set({ ssnitExempt: x.target.checked })} /> No SSNIT (e.g. pensioner)</label>
                <label className="flex items-center gap-2"><input type="checkbox" checked={f.nonResident} onChange={(x) => set({ nonResident: x.target.checked })} /> Non-resident for PAYE</label>
              </div>
              {!casual && <div className="space-y-2">
                <div className="flex items-center justify-between"><h4 className="text-sm font-semibold">Allowances and deductions (monthly)</h4>
                  {e && (structures.data?.length ?? 0) > 0 && <Select className="h-8 w-52" value="" onChange={(x) => x.target.value && confirm('Replace the basic salary and items with this structure?') && act.mutate({ path: 'structure', body: { structureId: x.target.value } })}>
                    <option value="">Apply a salary structure…</option>{structures.data!.map((s) => <option key={s.id} value={s.id}>{s.name} · {money(s.basicSalary)}</option>)}</Select>}</div>
                {items.map((i, n) => (
                  <div key={n} className="flex gap-2">
                    <Select className="flex-1" value={i.componentId} onChange={(x) => setItems(items.map((y, k) => (k === n ? { ...y, componentId: x.target.value } : y)))}>
                      <option value="">Choose…</option>{(comps.data ?? []).filter((c) => c.isActive).map((c) => <option key={c.id} value={c.id}>{c.kind === 'Earning' ? '+ ' : '− '}{c.name}</option>)}</Select>
                    <Input className="w-28" type="number" step="0.01" min={0} placeholder="Amount" value={i.amount} onChange={(x) => setItems(items.map((y, k) => (k === n ? { ...y, amount: x.target.value } : y)))} />
                    <Input className="w-24" type="number" step="0.01" min={0} placeholder="% basic" value={i.percent} onChange={(x) => setItems(items.map((y, k) => (k === n ? { ...y, percent: x.target.value } : y)))} />
                    <Button type="button" size="icon" variant="ghost" onClick={() => setItems(items.filter((_, k) => k !== n))} aria-label="Remove"><Trash2 /></Button>
                  </div>))}
                <Button type="button" size="sm" variant="outline" onClick={() => setItems([...items, { componentId: '', amount: '', percent: '' }])}><Plus /> Item</Button>
                <p className="text-sm text-muted-foreground">Monthly gross before overtime: <b>{money(gross)}</b>. SSNIT {settings.data?.ssnitEmployeePercent}% and PAYE are worked out at payroll.</p>
              </div>}
            </div>}
            {tab === 'access' && e && <div className="grid gap-4 sm:grid-cols-2">
              <div className="space-y-3">
                <Field label="Login for the self-service portal"><Select value={f.userId} onChange={(x) => set({ userId: x.target.value })}><option value="">Not linked</option>{(users.data ?? []).map((u) => <option key={u.id} value={u.id}>{u.fullName} ({u.username})</option>)}</Select></Field>
                <p className="text-sm">{e.hasPin ? 'A clock-in PIN is set.' : 'No clock-in PIN yet.'}</p>
                <Button type="button" variant="outline" onClick={() => { const p = prompt('New 4–8 digit clock-in PIN'); if (p) act.mutate({ path: 'pin', body: { pin: p } }) }}><KeyRound /> Set PIN</Button>
              </div>
              <div className="flex flex-col items-center gap-2"><QrImage text={e.qrToken} className="h-36 w-36" /><div className="text-xs text-muted-foreground">Badge for clocking and staff meals</div>
                <div className="flex gap-2"><Button type="button" size="sm" variant="outline" onClick={() => printBadges([{ name: `${e.firstName} ${e.lastName}`, number: e.number, position: e.position, qrToken: e.qrToken }])}><Printer /> Print</Button>
                  <Button type="button" size="sm" variant="ghost" onClick={() => confirm('Issue a new badge? The old one stops working.') && act.mutate({ path: 'badge' })}><QrCode /> New badge</Button></div></div>
            </div>}
          </fieldset>
          {e && <CustomFieldsPanel entity="employee" recordId={e.id} />}
          <DialogFooter>
            {e && can && (e.status === 'Active'
              ? <Button type="button" variant="ghost" onClick={() => { const d = prompt('Last working day (yyyy-mm-dd)', todayIso()); const r = d && prompt('Reason (resigned, dismissed, contract ended…)'); if (d && r) act.mutate({ path: 'terminate', body: { endDate: d, reason: r } }) }}><UserX /> End employment</Button>
              : <Button type="button" variant="ghost" onClick={() => act.mutate({ path: 'reinstate' })}><UserCheck /> Reinstate</Button>)}
            {can && <Button type="submit" loading={save.isPending} disabled={!f.department}>Save</Button>}
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
