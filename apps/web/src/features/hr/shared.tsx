import { NavLink, Outlet } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import qrcode from 'qrcode-generator'
import { get } from '@/lib/api'
import { cn } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { Badge } from '@/components/ui/badge'
import { Select } from '@/components/ui/input'
import type { Component, EmployeeSummary, HrSettings, LeaveType, Payslip, Shift } from './types'

const TABS = [
  { to: 'employees', label: 'Employees', permission: 'hr.view' },
  { to: 'attendance', label: 'Attendance', permission: 'hr.view' },
  { to: 'roster', label: 'Roster', permission: 'hr.view' },
  { to: 'leave', label: 'Leave', permission: 'hr.view' },
  { to: 'payroll', label: 'Payroll', permission: 'payroll.view' },
  { to: 'loans', label: 'Loans & advances', permission: 'payroll.view' },
  { to: 'meals', label: 'Staff meals', permission: 'hr.view' },
  { to: 'appraisals', label: 'Appraisals', permission: 'hr.employees.manage' },
  { to: 'notices', label: 'Notices', permission: 'hr.announcements.manage' },
  { to: 'requests', label: 'Staff requests', permission: 'hr.view' },
  { to: 'setup', label: 'Setup', permission: 'hr.view' },
]

export function HrLayout() {
  const has = useSession((s) => s.has)
  return (
    <div className="space-y-5">
      <nav className="-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0">
        {TABS.filter((t) => has(t.permission)).map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>
            {t.label}
          </NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

export const useHrSettings = () => useQuery({ queryKey: ['hr-settings'], queryFn: () => get<HrSettings>('/api/hr/settings'), staleTime: 60_000 })
export const useEmployees = (status: string | undefined = 'Active') => useQuery({ queryKey: ['hr-employees', status], queryFn: () => get<EmployeeSummary[]>('/api/hr/employees', { status }) })
export const useComponents = () => useQuery({ queryKey: ['hr-components'], queryFn: () => get<Component[]>('/api/hr/components'), staleTime: 60_000 })
export const useShifts = () => useQuery({ queryKey: ['hr-shifts'], queryFn: () => get<Shift[]>('/api/hr/shifts'), staleTime: 60_000 })
export const useLeaveTypes = () => useQuery({ queryKey: ['hr-leave-types'], queryFn: () => get<LeaveType[]>('/api/hr/leave-types'), staleTime: 60_000 })

export const money = (v: number) => formatMoney(v)
export const hours = (min: number) => (min ? `${Math.floor(min / 60)}h ${String(min % 60).padStart(2, '0')}m` : '—')
export const time = (iso: string | null) => (iso ? new Date(iso).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' }) : '—')
export const todayIso = () => new Date().toLocaleDateString('en-CA')
export const addDays = (iso: string, n: number) => { const d = new Date(iso + 'T12:00:00'); d.setDate(d.getDate() + n); return d.toLocaleDateString('en-CA') }
export const monday = (iso: string) => { const d = new Date(iso + 'T12:00:00'); const off = (d.getDay() + 6) % 7; d.setDate(d.getDate() - off); return d.toLocaleDateString('en-CA') }
export const monthName = (y: number, m: number) => new Date(y, m - 1, 1).toLocaleString('en-GB', { month: 'long', year: 'numeric' })

export function EmployeeSelect({ value, onChange, required, className }: { value: string; onChange: (id: string) => void; required?: boolean; className?: string }) {
  const e = useEmployees()
  return (
    <Select className={className} value={value} onChange={(x) => onChange(x.target.value)} required={required}>
      <option value="">Employee…</option>
      {(e.data ?? []).map((x) => <option key={x.id} value={x.id}>{x.name} · {x.number}</option>)}
    </Select>
  )
}

export function DepartmentSelect({ value, onChange, className, all }: { value: string; onChange: (d: string) => void; className?: string; all?: boolean }) {
  const s = useHrSettings()
  return (
    <Select className={className} value={value} onChange={(e) => onChange(e.target.value)} required={!all}>
      <option value="">{all ? 'All departments' : 'Department…'}</option>
      {(s.data?.departments ?? []).map((d) => <option key={d} value={d}>{d}</option>)}
    </Select>
  )
}

const V: Record<string, 'warning' | 'success' | 'outline' | 'secondary' | 'destructive' | 'accent'> = {
  Pending: 'warning', Draft: 'outline', Shared: 'warning', Approved: 'accent', Active: 'success', Paid: 'success', Settled: 'secondary', Acknowledged: 'success',
  Rejected: 'destructive', Cancelled: 'outline', Requested: 'warning', Accepted: 'accent', Declined: 'destructive', Terminated: 'outline', Suspended: 'warning',
}
export const StatusBadge = ({ status }: { status: string }) => <Badge variant={V[status] ?? 'outline'}>{status}</Badge>

/** A QR code as an SVG data URL (for badges). */
export function qrSvg(text: string, cell = 4) {
  const q = qrcode(0, 'M'); q.addData(text); q.make()
  return q.createSvgTag({ cellSize: cell, margin: 2, scalable: true })
}

export function QrImage({ text, className }: { text: string; className?: string }) {
  return <div className={cn('[&>svg]:h-full [&>svg]:w-full', className)} dangerouslySetInnerHTML={{ __html: qrSvg(text) }} />
}

/** Prints badges (name, number, QR) on A4, eight per page. */
export function printBadges(list: { name: string; number: string; position: string; qrToken: string }[], company = 'Osampim POS') {
  const html = `<!doctype html><html><head><meta charset="utf-8"><title>Staff badges</title><style>
    @page { size: A4; margin: 10mm } body { font: 11pt system-ui, sans-serif; display: grid; grid-template-columns: 1fr 1fr; gap: 8mm }
    .b { border: 1px solid #333; border-radius: 4mm; padding: 5mm; display: flex; gap: 5mm; align-items: center; height: 55mm; page-break-inside: avoid }
    .q { width: 40mm; height: 40mm } .q svg { width: 100%; height: 100% } .n { font-size: 14pt; font-weight: 700 } .s { color: #555 } .c { font-size: 8pt; color: #777; margin-top: 3mm }
  </style></head><body>${list.map((e) => `<div class="b"><div class="q">${qrSvg(e.qrToken)}</div><div><div class="n">${esc(e.name)}</div><div class="s">${esc(e.position)}</div><div class="s">${esc(e.number)}</div><div class="c">${esc(company)} · scan to clock in</div></div></div>`).join('')}</body></html>`
  const w = window.open('', '_blank'); if (!w) return
  w.document.write(html); w.document.close(); w.focus(); setTimeout(() => w.print(), 300)
}
const esc = (s: string) => s.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]!))

/** Prints payslips, one per page. */
export function printPayslips(slips: Payslip[], company = 'Osampim POS') {
  const row = (l: string, v: number) => `<tr><td>${esc(l)}</td><td class="n">${formatMoney(v)}</td></tr>`
  const html = `<!doctype html><html><head><meta charset="utf-8"><title>Payslips</title><style>
    @page { size: A5; margin: 10mm } body { font: 10pt system-ui, sans-serif; color: #111 } .p { page-break-after: always }
    h1 { font-size: 13pt; margin: 0 } .s { color: #555 } table { width: 100%; border-collapse: collapse; margin-top: 4mm } td, th { padding: 2px 4px; border-bottom: 1px solid #ddd; text-align: left }
    .n { text-align: right; font-variant-numeric: tabular-nums } .t td { font-weight: 700; border-top: 1.5px solid #111 } .g { display: grid; grid-template-columns: 1fr 1fr; gap: 2mm 6mm; margin-top: 3mm }
  </style></head><body>${slips.map((p) => `<div class="p"><h1>${esc(company)} — payslip</h1><div class="s">${esc(new Date(p.year, p.month - 1, 1).toLocaleString('en-GB', { month: 'long', year: 'numeric' }))}</div>
    <div class="g"><div><b>${esc(p.employeeName)}</b><br>${esc(p.employeeNumber)} · ${esc(p.position)}<br>${esc(p.department)}</div><div>SSNIT ${esc(p.ssnitNumber ?? '—')}<br>Ghana Card ${esc(p.ghanaCard ?? '—')}<br>Paid to ${esc(p.payTo ?? p.payMethod)}</div></div>
    <table><tr><th>Earnings</th><th class="n">GH₵</th></tr>${p.lines.filter((l) => l.kind === 'Earning').map((l) => row(l.name, l.amount)).join('')}<tr class="t"><td>Gross pay</td><td class="n">${formatMoney(p.gross)}</td></tr></table>
    <table><tr><th>Deductions</th><th class="n">GH₵</th></tr>${p.lines.filter((l) => l.kind === 'Statutory' || l.kind === 'Deduction').map((l) => row(l.name, l.amount)).join('')}<tr class="t"><td>Net pay</td><td class="n">${formatMoney(p.net)}</td></tr></table>
    <div class="s" style="margin-top:3mm">Taxable income ${formatMoney(p.taxableIncome)} · employer SSNIT ${formatMoney(p.ssnitEmployer)}${p.unpaidLeaveDays ? ` · unpaid leave ${p.unpaidLeaveDays} day(s)` : ''}${p.overtimeHours ? ` · overtime ${p.overtimeHours} h` : ''}</div></div>`).join('')}</body></html>`
  const w = window.open('', '_blank'); if (!w) return
  w.document.write(html); w.document.close(); w.focus(); setTimeout(() => w.print(), 300)
}
