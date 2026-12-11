import { SetupLink } from '@/components/SetupLink'
import { useRef, useState } from 'react'
import { Link, Navigate, NavLink, Outlet, useNavigate, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ArrowLeft, Ban, CheckCircle2, CreditCard, IdCard, Pencil, Plus, Printer, RefreshCw, ScanLine, Ticket, UserPlus, XCircle } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { cn, formatDateTime, uuid } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { brand } from '@/lib/branding'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Card, CardContent } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { GatewayPrompt, useGateway } from '@/features/payments/gateway'
import { qrSvg } from '@/features/hr/shared'
import { PERIOD_LABEL, STATUS_LABEL, type CheckInResult, type Invoice, type MemberDetail, type MemberRow, type MemberStatus, type MoneyAccount, type Plan, type Summary } from './types'
import { CustomFieldsPanel } from '@/features/automation/FieldsPage'
import { PlanFacilities, SellPassDialog, TodaysPasses, printPass, useDesk, useFacilities } from './FacilityPages'
import { RemoveButton } from '@/components/RemoveButton'
import type { DayPass } from './types'

// Members, plans and facilities are for the office; the desk is for whoever checks people in (a gym attendant sees only the desk).
const TABS = [
  { to: 'members', label: 'Members', permission: 'memberships.view' },
  { to: 'check-in', label: 'Facility desk', permission: 'memberships.checkin|memberships.daypass' },
  { to: 'plans', label: 'Plans', permission: 'memberships.view' },
  { to: 'facilities', label: 'Facilities', permission: 'memberships.view' },
]

export function MembershipsHome() {
  const has = useSession((s) => s.has)
  return <Navigate to={has('memberships.view') ? 'members' : 'check-in'} replace />
}

export function MembershipsLayout() {
  const has = useSession((s) => s.has)
  const tabs = TABS.filter((t) => has(t.permission))
  return (
    <div className="space-y-5">
      <nav className={cn('-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0', tabs.length < 2 && 'hidden')}>
        {tabs.map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>{t.label}</NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

const VARIANT: Record<MemberStatus, 'success' | 'warning' | 'destructive' | 'secondary' | 'outline'> = { Active: 'success', PastDue: 'warning', Pending: 'secondary', Lapsed: 'destructive', Cancelled: 'outline' }
export const StatusBadge = ({ s }: { s: MemberStatus }) => <Badge variant={VARIANT[s]}>{STATUS_LABEL[s]}</Badge>
const day = (iso: string | null) => (iso ? new Date(iso + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }) : '—')
const usePlans = () => useQuery({ queryKey: ['mship-plans'], queryFn: () => get<Plan[]>('/api/memberships/plans') })

// ===================== members =====================

export function MembersPage() {
  const has = useSession((s) => s.has)
  const navigate = useNavigate()
  const [search, setSearch] = useState('')
  const [status, setStatus] = useState<MemberStatus | ''>('')
  const [joining, setJoining] = useState(false)
  const summary = useQuery({ queryKey: ['mship-summary'], queryFn: () => get<Summary>('/api/memberships/summary') })
  const q = useQuery({ queryKey: ['members', search, status], queryFn: () => get<MemberRow[]>('/api/memberships/members', { search: search || undefined, status: status || undefined }) })
  const s = summary.data
  return (
    <>
      <PageHeader title="Members" description="Gym, pool, spa and club memberships: renewals are invoiced and reminded by SMS before they fall due."
        actions={has('memberships.manage') && <Button onClick={() => setJoining(true)}><UserPlus /> New member</Button>} />
      {s && (
        <dl className="mb-5 flex flex-wrap gap-x-8 gap-y-2 text-sm">
          <div><dt className="text-muted-foreground">Active</dt><dd className="text-xl font-semibold tabular-nums">{s.active}</dd></div>
          <div><dt className="text-muted-foreground">Renewal due</dt><dd className="text-xl font-semibold tabular-nums">{s.pastDue}</dd></div>
          <div><dt className="text-muted-foreground">Renewing this week</dt><dd className="text-xl font-semibold tabular-nums">{s.dueThisWeek}</dd></div>
          <div><dt className="text-muted-foreground">Unpaid invoices</dt><dd className="text-xl font-semibold tabular-nums">{formatMoney(s.outstanding)}</dd></div>
          <div><dt className="text-muted-foreground">Collected this month</dt><dd className="text-xl font-semibold tabular-nums">{formatMoney(s.collectedThisMonth)}</dd></div>
          <div><dt className="text-muted-foreground">Visits today</dt><dd className="text-xl font-semibold tabular-nums">{s.visitsToday}</dd></div>
        </dl>
      )}
      <div className="mb-3 flex flex-wrap gap-2">
        <Input className="max-w-xs" placeholder="Name, number, card code or phone" value={search} onChange={(e) => setSearch(e.target.value)} />
        <Select className="w-44" value={status} onChange={(e) => setStatus(e.target.value as MemberStatus | '')}>
          <option value="">All</option>
          {(Object.keys(STATUS_LABEL) as MemberStatus[]).map((k) => <option key={k} value={k}>{STATUS_LABEL[k]}</option>)}
        </Select>
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>Member</TH><TH>Plan</TH><TH>Status</TH><TH>Paid until</TH><TH className="text-right">Owes</TH></TR></THead>
          <TBody>
            {q.data!.length === 0 && <EmptyRow colSpan={5}>{search || status ? 'Nobody matches.' : 'No members yet.'}</EmptyRow>}
            {q.data!.map((m) => (
              <TR key={m.id} className="cursor-pointer hover:bg-secondary/50" onClick={() => navigate(`/memberships/members/${m.id}`)}>
                <TD><div className="font-medium">{m.fullName}</div><div className="text-xs text-muted-foreground">{m.number} · {m.phone ?? m.email ?? ''}</div></TD>
                <TD>{m.planName}</TD>
                <TD><StatusBadge s={m.status} />{!m.autoRenew && m.status !== 'Cancelled' && <span className="ml-1 text-xs text-muted-foreground">no auto-renew</span>}</TD>
                <TD>{day(m.paidThrough)}</TD>
                <TD className="text-right tabular-nums">{m.balance > 0 ? formatMoney(m.balance) : ''}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {joining && <JoinDialog onClose={() => setJoining(false)} onDone={(id) => navigate(`/memberships/members/${id}`)} />}
    </>
  )
}

function JoinDialog({ onClose, onDone }: { onClose: () => void; onDone: (id: string) => void }) {
  const qc = useQueryClient()
  const plans = usePlans()
  const [f, setF] = useState({ id: uuid(), planId: '', fullName: '', phone: '', email: '', startOn: '', autoRenew: true, notes: '' })
  const join = useMutation({
    mutationFn: () => post<MemberDetail>('/api/memberships/members', { ...f, planId: f.planId || plans.data?.find((p) => p.isActive)?.id, startOn: f.startOn || null, guestId: null }),
    onSuccess: (m) => { qc.invalidateQueries({ queryKey: ['members'] }); qc.invalidateQueries({ queryKey: ['mship-summary'] }); toast.success(`${m.member.fullName} joined as ${m.member.number}`); onDone(m.member.id) },
    onError: (e) => toast.error(e.message),
  })
  const onSale = plans.data?.filter((p) => p.isActive) ?? []
  const plan = onSale.find((p) => p.id === f.planId) ?? onSale[0]
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="New member" description="The membership starts when the first invoice is paid. The member is also added to the guest list, or linked to the guest with the same phone or e-mail.">
        {onSale.length === 0 && !plans.isLoading ? <p className="text-sm">Set up a plan under Plans first.</p> : (
          <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); join.mutate() }}>
            <Field label="Plan" action={<SetupLink to="/memberships/plans" permission="memberships.manage" missing={onSale.length === 0}>{onSale.length === 0 ? 'Add a plan first' : 'Add a plan'}</SetupLink>}>
              <Select value={plan?.id ?? ''} onChange={(e) => setF({ ...f, planId: e.target.value })}>
                {onSale.map((p) => <option key={p.id} value={p.id}>{p.name} — {formatMoney(p.price)} {PERIOD_LABEL[p.periodMonths]?.toLowerCase()}</option>)}
              </Select>
            </Field>
            <Field label="Full name"><Input required autoFocus maxLength={128} value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} /></Field>
            <div className="grid gap-3 sm:grid-cols-2">
              <Field label="Phone" hint="Renewal reminders go here"><Input inputMode="tel" maxLength={32} value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} /></Field>
              <Field label="E-mail"><Input type="email" maxLength={128} value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} /></Field>
            </div>
            <Field label="Starts on" hint="Empty: today"><Input type="date" value={f.startOn} onChange={(e) => setF({ ...f, startOn: e.target.value })} /></Field>
            <SwitchField label="Renew automatically" hint="Invoice and SMS reminder before each period ends" checked={f.autoRenew} onCheckedChange={(v) => setF({ ...f, autoRenew: v })} />
            {plan && <p className="text-sm">First invoice: <b>{formatMoney(plan.price + plan.joiningFee)}</b>{plan.joiningFee > 0 && <span className="text-muted-foreground"> (includes joining fee {formatMoney(plan.joiningFee)})</span>}</p>}
            <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Cancel</Button><Button type="submit" loading={join.isPending}><UserPlus /> Sign up</Button></DialogFooter>
          </form>
        )}
      </DialogContent>
    </Dialog>
  )
}

// ===================== one member =====================

function printCard(m: MemberRow, plan: string) {
  const esc = (s: string) => s.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]!))
  const w = window.open('', '_blank', 'width=420,height=320')
  if (!w) return
  w.document.write(`<!doctype html><html><head><meta charset="utf-8"><title>${esc(m.number)}</title><style>
    @page { size: 85.6mm 54mm; margin: 0 } body { margin: 0; font-family: system-ui, sans-serif }
    .c { width: 85.6mm; height: 54mm; box-sizing: border-box; padding: 4.5mm; border-radius: 3mm; background: #14213d; color: #fff; display: grid; grid-template-columns: 1fr 22mm; gap: 3mm }
    .h { font-size: 10.5pt; font-weight: 700 } .t { font-size: 8pt; opacity: .8; margin-top: 1mm } .n { font: 600 13pt ui-monospace, monospace; letter-spacing: .1em; margin-top: 9mm }
    .g { font-size: 9.5pt; margin-top: 1mm } .q { background: #fff; border-radius: 1.5mm; padding: 1mm; align-self: end } .q svg { width: 100%; height: auto; display: block }
  </style></head><body><div class="c"><div><div class="h">${esc(useSession.getState().user?.branchName ?? brand().productName)}</div><div class="t">${esc(plan)} member</div>
  <div class="n">${esc(m.code)}</div><div class="g">${esc(m.fullName)} · ${esc(m.number)}</div></div><div class="q">${qrSvg(m.code, 3)}</div></div>
  <script>window.onload=()=>{window.print()}</script></body></html>`)
  w.document.close()
}

export function MemberPage() {
  const { id } = useParams()
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const manage = has('memberships.manage')
  const q = useQuery({ queryKey: ['member', id], queryFn: () => get<MemberDetail>(`/api/memberships/members/${id}`) })
  const [paying, setPaying] = useState<Invoice | null>(null)
  const [editing, setEditing] = useState(false)
  const [cancelling, setCancelling] = useState(false)
  const set = (d: MemberDetail) => { qc.setQueryData(['member', id], d); qc.invalidateQueries({ queryKey: ['members'] }); qc.invalidateQueries({ queryKey: ['mship-summary'] }) }
  const renew = useMutation({ mutationFn: () => post<MemberDetail>(`/api/memberships/members/${id}/renew`), onSuccess: (d) => { set(d); toast.success('Renewal invoice raised') }, onError: (e) => toast.error(e.message) })
  const voidInv = useMutation({ mutationFn: (inv: string) => post<MemberDetail>(`/api/memberships/invoices/${inv}/void`), onSuccess: set, onError: (e) => toast.error(e.message) })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const d = q.data!
  const m = d.member
  const open = d.invoices.find((i) => i.status === 'Open')
  return (
    <>
      <Link to="/memberships/members" className="mb-3 inline-flex items-center gap-1 text-sm text-muted-foreground hover:text-foreground"><ArrowLeft className="h-4 w-4" /> Members</Link>
      <PageHeader title={m.fullName} description={`${m.number} · ${m.planName} · card ${m.code}`}
        actions={<>
          <Button variant="outline" onClick={() => printCard(m, m.planName)}><IdCard /> Print card</Button>
          {manage && !open && <Button variant="outline" loading={renew.isPending} onClick={() => renew.mutate()}><RefreshCw /> {m.status === 'Cancelled' || m.status === 'Lapsed' ? 'Rejoin' : 'Renew now'}</Button>}
          {manage && <Button variant="ghost" onClick={() => setEditing(true)}><Pencil /> Edit</Button>}
          {manage && m.status !== 'Cancelled' && <Button variant="ghost" className="text-destructive" onClick={() => setCancelling(true)}><Ban /> Cancel</Button>}
        </>} />
      <div className="grid gap-4 lg:grid-cols-[minmax(0,1fr)_320px]">
        <div className="space-y-6">
          <section>
            <h2 className="mb-2 font-semibold">Invoices</h2>
            <Table>
              <THead><TR><TH>Invoice</TH><TH>Period</TH><TH className="text-right">Total</TH><TH className="text-right">Paid</TH><TH /></TR></THead>
              <TBody>
                {d.invoices.length === 0 && <EmptyRow colSpan={5} />}
                {d.invoices.map((i) => (
                  <TR key={i.id} className={i.status === 'Void' ? 'opacity-50' : ''}>
                    <TD><div className="font-medium">{i.number}</div><div className="text-xs text-muted-foreground">due {day(i.dueOn)}{i.reminderSentAt ? ' · reminded' : ''}</div></TD>
                    <TD className="text-sm">{day(i.periodFrom)} – {day(i.periodTo)}</TD>
                    <TD className="text-right tabular-nums">{formatMoney(i.total)}{i.joiningFee > 0 && <div className="text-xs text-muted-foreground">incl. joining {formatMoney(i.joiningFee)}</div>}</TD>
                    <TD className="text-right tabular-nums">{i.status === 'Void' ? 'Void' : formatMoney(i.paid)}</TD>
                    <TD className="whitespace-nowrap text-right">
                      {manage && i.status === 'Open' && <Button size="sm" onClick={() => setPaying(i)}><CreditCard /> Take payment</Button>}
                      {manage && i.status === 'Open' && i.paid === 0 && <Button size="sm" variant="ghost" loading={voidInv.isPending} onClick={() => voidInv.mutate(i.id)}>Void</Button>}
                      {i.status === 'Paid' && <Badge variant="success">Paid</Badge>}
                    </TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          </section>
          <section>
            <h2 className="mb-2 font-semibold">Payments</h2>
            <Table>
              <THead><TR><TH>Receipt</TH><TH>Date</TH><TH>How</TH><TH className="text-right">Amount</TH></TR></THead>
              <TBody>
                {d.payments.length === 0 && <EmptyRow colSpan={4}>No payments yet.</EmptyRow>}
                {d.payments.map((p) => (
                  <TR key={p.id}>
                    <TD className="font-medium">{p.number}<div className="text-xs font-normal text-muted-foreground">{p.recordedByName}</div></TD>
                    <TD>{day(p.date)}</TD>
                    <TD className="text-sm">{p.method === 'MobileMoney' ? 'Mobile money' : p.method}{p.reference && <div className="text-xs text-muted-foreground">{p.reference}</div>}</TD>
                    <TD className="text-right tabular-nums">{formatMoney(p.amount)}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          </section>
        </div>
        <aside className="space-y-4">
          <Card>
            <CardContent className="space-y-2 pt-5 text-sm">
              <div className="flex items-center justify-between"><StatusBadge s={m.status} />{m.autoRenew && m.status !== 'Cancelled' && <span className="text-xs text-muted-foreground">renews automatically</span>}</div>
              <div><span className="text-muted-foreground">Paid until</span> {day(m.paidThrough)}</div>
              <div><span className="text-muted-foreground">Visits this period</span> {d.visitsUsed}{d.visitsLeft !== null && ` · ${d.visitsLeft} left`}</div>
              <div><span className="text-muted-foreground">Member since</span> {day(d.joinedOn)}</div>
              {m.phone && <div><span className="text-muted-foreground">Phone</span> {m.phone}</div>}
              {m.email && <div><span className="text-muted-foreground">E-mail</span> {m.email}</div>}
              {d.cancelledAt && <div className="text-destructive">Cancelled {formatDateTime(d.cancelledAt)}: {d.cancelReason}</div>}
              {d.notes && <p className="whitespace-pre-wrap border-t pt-2">{d.notes}</p>}
              <div className="mx-auto w-28 rounded bg-white p-1.5 [&>svg]:h-auto [&>svg]:w-full" dangerouslySetInnerHTML={{ __html: qrSvg(m.code, 4) }} />
            </CardContent>
          </Card>
          <section>
            <h2 className="mb-2 font-semibold">Recent visits</h2>
            {d.visits.length === 0 ? <p className="text-sm text-muted-foreground">None yet.</p> : (
              <ul className="space-y-1 text-sm">{d.visits.map((v) => <li key={v.id} className="flex justify-between gap-2"><span>{formatDateTime(v.at)}</span><span className="text-muted-foreground">{v.facility ?? ''}</span></li>)}</ul>
            )}
          </section>
        </aside>
      </div>
      {paying && <PayDialog member={m} invoice={paying} onClose={() => setPaying(null)} onDone={(x) => { set(x); setPaying(null) }} />}
      {editing && <EditDialog d={d} onClose={() => setEditing(false)} onDone={(x) => { set(x); setEditing(false) }} />}
      {cancelling && <CancelDialog member={m} onClose={() => setCancelling(false)} onDone={(x) => { set(x); setCancelling(false) }} />}
    </>
  )
}

function PayDialog({ member, invoice, onClose, onDone }: { member: MemberRow; invoice: Invoice; onClose: () => void; onDone: (d: MemberDetail) => void }) {
  const owed = Math.round((invoice.total - invoice.paid) * 100) / 100
  const gw = useGateway()
  const accounts = useQuery({ queryKey: ['mship-accounts'], queryFn: () => get<MoneyAccount[]>('/api/memberships/accounts') })
  const [mode, setMode] = useState<'desk' | 'MobileMoney' | 'Link'>('desk')
  const [f, setF] = useState({ id: uuid(), amount: String(owed), accountId: '', reference: '' })
  const account = f.accountId || accounts.data?.find((a) => a.subType === 'Cash')?.id || accounts.data?.[0]?.id || ''
  const pay = useMutation({
    mutationFn: () => post<MemberDetail>('/api/memberships/payments', { id: f.id, invoiceId: invoice.id, amount: Number(f.amount), accountId: account, reference: f.reference || null, date: null }),
    onSuccess: (d) => { toast.success('Payment recorded'); onDone(d) }, onError: (e) => toast.error(e.message),
  })
  const claim = useMutation({
    mutationFn: (chargeId: string) => post<MemberDetail>(`/api/memberships/invoices/${invoice.id}/charges/${chargeId}/check`),
    onSuccess: (d) => { toast.success('Paid online'); onDone(d) }, onError: (e) => toast.error(e.message),
  })
  const online = gw.data?.enabled
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Take payment — ${invoice.number}`} description={`${member.fullName} owes ${formatMoney(owed)}.`}>
        {online && (
          <div className="mb-3 flex gap-1 rounded-lg bg-secondary p-1 text-sm">
            {([['desk', 'Cash, bank or MoMo by hand'], ['MobileMoney', 'MoMo prompt'], ['Link', 'Payment QR']] as const).map(([k, label]) => (
              <button key={k} type="button" onClick={() => setMode(k)} className={cn('flex-1 rounded-md px-2 py-1.5', mode === k ? 'bg-background font-medium shadow-sm' : 'text-muted-foreground')}>{label}</button>
            ))}
          </div>
        )}
        {mode === 'desk' ? (
          <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); pay.mutate() }}>
            <div className="grid gap-3 sm:grid-cols-2">
              <Field label="Amount"><Input required inputMode="decimal" className="tabular-nums" value={f.amount} onChange={(e) => setF({ ...f, amount: e.target.value })} /></Field>
              <Field label="Into">
                <Select value={account} onChange={(e) => setF({ ...f, accountId: e.target.value })}>
                  {accounts.data?.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}
                </Select>
              </Field>
            </div>
            <Field label="Reference" hint="MoMo or transfer reference"><Input maxLength={64} value={f.reference} onChange={(e) => setF({ ...f, reference: e.target.value })} /></Field>
            <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Cancel</Button><Button type="submit" loading={pay.isPending} disabled={!account || !(Number(f.amount) > 0)}>Record {formatMoney(Number(f.amount) || 0)}</Button></DialogFooter>
          </form>
        ) : (
          <GatewayPrompt purpose="Membership" purposeId={invoice.id} purposeRef={invoice.number} amount={owed} channel={mode} defaultPhone={member.phone} busy={claim.isPending}
            onPaid={(c) => claim.mutate(c.id)} />
        )}
      </DialogContent>
    </Dialog>
  )
}

function EditDialog({ d, onClose, onDone }: { d: MemberDetail; onClose: () => void; onDone: (d: MemberDetail) => void }) {
  const plans = usePlans()
  const m = d.member
  const [f, setF] = useState({ fullName: m.fullName, phone: m.phone ?? '', email: m.email ?? '', planId: m.planId, autoRenew: m.autoRenew, notes: d.notes ?? '' })
  const save = useMutation({ mutationFn: () => put<MemberDetail>(`/api/memberships/members/${m.id}`, f), onSuccess: onDone, onError: (e) => toast.error(e.message) })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Edit ${m.fullName}`}>
        <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="Full name"><Input required maxLength={128} value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} /></Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Phone"><Input inputMode="tel" maxLength={32} value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} /></Field>
            <Field label="E-mail"><Input type="email" maxLength={128} value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} /></Field>
          </div>
          <Field label="Plan" hint="A change applies from the next invoice">
            <Select value={f.planId} onChange={(e) => setF({ ...f, planId: e.target.value })}>
              {plans.data?.filter((p) => p.isActive || p.id === m.planId).map((p) => <option key={p.id} value={p.id}>{p.name} — {formatMoney(p.price)}</option>)}
            </Select>
          </Field>
          <SwitchField label="Renew automatically" checked={f.autoRenew} onCheckedChange={(v) => setF({ ...f, autoRenew: v })} />
          <Field label="Notes"><Textarea rows={3} maxLength={512} value={f.notes} onChange={(e) => setF({ ...f, notes: e.target.value })} /></Field>
          <CustomFieldsPanel entity="member" recordId={m.id} />
          <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Cancel</Button><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function CancelDialog({ member, onClose, onDone }: { member: MemberRow; onClose: () => void; onDone: (d: MemberDetail) => void }) {
  const [reason, setReason] = useState('')
  const cancel = useMutation({ mutationFn: () => post<MemberDetail>(`/api/memberships/members/${member.id}/cancel`, { reason }), onSuccess: onDone, onError: (e) => toast.error(e.message) })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Cancel ${member.fullName}'s membership?`} description="It ends now: the card stops working and unpaid invoices are voided. Payments already made stay recorded.">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); cancel.mutate() }}>
          <Field label="Reason"><Input required autoFocus maxLength={256} value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
          <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Keep membership</Button><Button type="submit" variant="destructive" loading={cancel.isPending}>Cancel membership</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ===================== the door =====================

export function CheckInPage() {
  const desk = useDesk()
  const qc = useQueryClient()
  const [code, setCode] = useState('')
  const [facilityId, setFacilityId] = useState(() => localStorage.getItem('osampim.mship-facility-id') ?? '')
  const [result, setResult] = useState<CheckInResult | null>(null)
  const [selling, setSelling] = useState(false)
  const [sold, setSold] = useState<DayPass | null>(null)
  const input = useRef<HTMLInputElement>(null)
  const facilities = desk.data?.facilities ?? []
  const current = facilities.find((f) => f.id === facilityId) ?? (facilities.length === 1 ? facilities[0] : undefined)
  const choose = (id: string) => { setFacilityId(id); localStorage.setItem('osampim.mship-facility-id', id); setResult(null); input.current?.focus() }
  const scan = useMutation({
    mutationFn: () => post<CheckInResult>('/api/memberships/check-in', { code, facility: null, facilityId: current?.id ?? null }),
    onSuccess: (r) => { setResult(r); setCode(''); if (r.dayPass) qc.invalidateQueries({ queryKey: ['mship-passes'] }) },
    onError: (e) => { toast.error(e.message.includes('not found') ? `No member or day pass with code ${code}` : e.message); setResult(null); setCode('') },
    onSettled: () => input.current?.focus(),
  })
  if (desk.isLoading) return <Loading />
  if (desk.error) return <ErrorBox error={desk.error} />
  const d = desk.data!
  const who = result?.member?.fullName ?? result?.dayPass?.fullName ?? ''
  return (
    <>
      <PageHeader title={current ? `${current.name} desk` : 'Facility desk'}
        description="Scan a member card or a day pass (or type the code on it). A scanner that types and presses Enter works here."
        actions={d.canSell && current?.dayPassEnabled && <Button onClick={() => setSelling(true)}><Ticket /> Sell a day pass</Button>} />
      {facilities.length > 1 && (
        <div className="mb-4 flex flex-wrap gap-2" role="radiogroup" aria-label="Facility">
          {facilities.map((f) => (
            <button key={f.id} role="radio" aria-checked={current?.id === f.id} onClick={() => choose(f.id)}
              className={cn('rounded-xl border px-4 py-2.5 text-sm font-semibold', current?.id === f.id ? 'border-primary bg-primary text-primary-foreground' : 'bg-card hover:border-primary/60')}>
              {f.name}<span className="ml-2 text-xs font-normal opacity-80">{f.visitsToday} in</span>
            </button>
          ))}
        </div>
      )}
      {facilities.length > 1 && !current && <p className="mb-4 text-sm text-muted-foreground">Choose the facility you are at.</p>}
      {facilities.length === 0 && d.restricted && <p className="mb-4 text-sm text-destructive">The facilities you work at are closed. Ask a manager.</p>}
      <form className="flex max-w-2xl flex-wrap gap-2" onSubmit={(e) => { e.preventDefault(); if (code.trim()) scan.mutate() }}>
        <Input ref={input} autoFocus className="h-12 min-w-[14rem] flex-1 font-mono text-lg uppercase tracking-widest" placeholder="Card or pass code" value={code} onChange={(e) => setCode(e.target.value)} autoComplete="off"
          disabled={facilities.length > 1 && !current} />
        <Button type="submit" className="h-12" loading={scan.isPending} disabled={facilities.length > 1 && !current}><ScanLine /> Check in</Button>
      </form>
      {result && (
        <div role="status" className={cn('mt-6 flex max-w-2xl items-start gap-4 rounded-xl border-2 p-5', result.allowed ? 'border-success bg-success/10' : 'border-destructive bg-destructive/10')}>
          {result.allowed ? <CheckCircle2 className="h-10 w-10 shrink-0 text-success" /> : <XCircle className="h-10 w-10 shrink-0 text-destructive" />}
          <div className="min-w-0 flex-1 space-y-1">
            <div className="text-xl font-semibold">{result.allowed ? 'Welcome' : 'Not allowed in'}: {who}</div>
            {result.member ? (
              <div className="text-sm">{result.planName} · {result.member.number} · <StatusBadge s={result.member.status} /></div>
            ) : result.dayPass && (
              <div className="text-sm">Day pass {result.dayPass.number} · {result.dayPass.facilityName} · {day(result.dayPass.validOn)}</div>
            )}
            {result.reason && <div className="font-medium text-destructive">{result.reason}</div>}
            {result.warning && <div className="font-medium">{result.warning}</div>}
            {result.member && <div className="text-sm text-muted-foreground">Paid until {day(result.member.paidThrough)}{result.visitsLeft !== null && ` · ${result.visitsLeft} visit${result.visitsLeft === 1 ? '' : 's'} left this period`}</div>}
            {result.member && d.canManage && <Link to={`/memberships/members/${result.member.id}`} className="text-sm underline underline-offset-2">Open member</Link>}
          </div>
        </div>
      )}
      {sold && (
        <div className="mt-6 flex max-w-2xl items-center gap-4 rounded-xl border bg-card p-5">
          <Ticket className="h-8 w-8 shrink-0 text-primary" />
          <div className="min-w-0 flex-1"><div className="font-semibold">Day pass {sold.number} for {sold.fullName}</div><div className="font-mono text-sm tracking-widest">{sold.code}</div></div>
          <Button variant="outline" onClick={() => printPass(sold)}><Printer /> Print</Button>
          <Button onClick={() => { setCode(sold.code); setSold(null); setTimeout(() => scan.mutate(), 0) }}>Check in now</Button>
        </div>
      )}
      {(d.canSell || d.canManage) && <TodaysPasses facilityId={current?.id ?? ''} canManage={d.canManage} />}
      {selling && current && <SellPassDialog desk={d} facilityId={current.id} onClose={() => setSelling(false)} onSold={(p) => { setSelling(false); setSold(p); qc.invalidateQueries({ queryKey: ['mship-passes'] }) }} />}
    </>
  )
}

// ===================== plans =====================

function PlanCovers({ ids }: { ids: string[] }) {
  const list = useFacilities()
  if (!list.data?.length) return null
  const names = ids.length ? list.data.filter((f) => ids.includes(f.id)).map((f) => f.name) : ['All facilities']
  return <div className="flex flex-wrap gap-1.5">{names.map((n) => <Badge key={n} variant="accent">{n}</Badge>)}</div>
}

interface PlanForm { id?: string; code: string; name: string; description: string; price: string; joiningFee: string; periodMonths: number; visitsPerPeriod: string; benefits: string; isActive: boolean; sortOrder: number; facilityIds: string[] }

export function PlansPage() {
  const qc = useQueryClient()
  const manage = useSession((s) => s.has)('memberships.manage')
  const plans = usePlans()
  const [f, setF] = useState<PlanForm | null>(null)
  const save = useMutation({
    mutationFn: () => {
      const body = { code: f!.code, name: f!.name, description: f!.description || null, price: Number(f!.price), joiningFee: Number(f!.joiningFee || 0), periodMonths: f!.periodMonths,
        visitsPerPeriod: Number(f!.visitsPerPeriod || 0), benefits: f!.benefits.split('\n'), isActive: f!.isActive, sortOrder: f!.sortOrder, facilityIds: f!.facilityIds }
      return f!.id ? put<Plan>(`/api/memberships/plans/${f!.id}`, body) : post<Plan>('/api/memberships/plans', body)
    },
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['mship-plans'] }); setF(null); toast.success('Plan saved') },
    onError: (e) => toast.error(e.message),
  })
  const edit = (p?: Plan) => setF(p
    ? { id: p.id, code: p.code, name: p.name, description: p.description ?? '', price: String(p.price), joiningFee: String(p.joiningFee), periodMonths: p.periodMonths, visitsPerPeriod: String(p.visitsPerPeriod), benefits: p.benefits.join('\n'), isActive: p.isActive, sortOrder: p.sortOrder, facilityIds: p.facilityIds ?? [] }
    : { code: '', name: '', description: '', price: '', joiningFee: '0', periodMonths: 1, visitsPerPeriod: '0', benefits: '', isActive: true, sortOrder: (plans.data?.length ?? 0) * 10, facilityIds: [] })
  return (
    <>
      <PageHeader title="Plans" description="What members can buy, and which facilities each covers (a gym-only plan, a pool-only plan, everything). Members do not need to be hotel guests. Price changes apply to the next invoice."
        actions={manage && <Button onClick={() => edit()}><Plus /> New plan</Button>} />
      {plans.isLoading ? <Loading /> : plans.error ? <ErrorBox error={plans.error} /> : plans.data!.length === 0 ? <p className="text-sm text-muted-foreground">No plans yet. Add one to start signing up members.</p> : (
        <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
          {plans.data!.map((p) => (
            <Card key={p.id} className={p.isActive ? '' : 'opacity-60'}>
              <CardContent className="space-y-2 pt-5">
                <div className="flex items-start justify-between gap-2">
                  <div><div className="font-semibold">{p.name}</div><div className="font-mono text-xs text-muted-foreground">{p.code}</div></div>
                  {manage && <Button size="sm" variant="ghost" onClick={() => edit(p)}><Pencil /></Button>}
                </div>
                <div className="text-2xl font-semibold tabular-nums">{formatMoney(p.price)}<span className="text-sm font-normal text-muted-foreground"> {PERIOD_LABEL[p.periodMonths]?.toLowerCase()}</span></div>
                <div className="text-sm text-muted-foreground">
                  {p.visitsPerPeriod > 0 ? `${p.visitsPerPeriod} visits per period` : 'Unlimited visits'}{p.joiningFee > 0 && ` · joining fee ${formatMoney(p.joiningFee)}`}
                </div>
                <PlanCovers ids={p.facilityIds ?? []} />
                {p.benefits.length > 0 && <ul className="list-inside list-disc text-sm">{p.benefits.map((b) => <li key={b}>{b}</li>)}</ul>}
                <div className="text-sm">{p.members} current member{p.members === 1 ? '' : 's'}{!p.isActive && ' · off sale'}</div>
              </CardContent>
            </Card>
          ))}
        </div>
      )}
      {f && (
        <Dialog open onOpenChange={(o) => !o && setF(null)}>
          <DialogContent title={f.id ? `Edit ${f.name}` : 'New plan'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
              <div className="grid gap-3 sm:grid-cols-[1fr_8rem]">
                <Field label="Name"><Input required autoFocus maxLength={128} placeholder="e.g. Gym monthly" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
                <Field label="Code"><Input placeholder="Automatic" maxLength={16} className="font-mono uppercase" value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} /></Field>
              </div>
              <div className="grid gap-3 sm:grid-cols-3">
                <Field label="Price"><Input required inputMode="decimal" value={f.price} onChange={(e) => setF({ ...f, price: e.target.value })} /></Field>
                <Field label="Every">
                  <Select value={f.periodMonths} onChange={(e) => setF({ ...f, periodMonths: Number(e.target.value) })}>
                    {[1, 3, 6, 12].map((n) => <option key={n} value={n}>{n === 1 ? 'month' : `${n} months`}</option>)}
                  </Select>
                </Field>
                <Field label="Joining fee"><Input inputMode="decimal" value={f.joiningFee} onChange={(e) => setF({ ...f, joiningFee: e.target.value })} /></Field>
              </div>
              <PlanFacilities value={f.facilityIds} onChange={(v) => setF({ ...f, facilityIds: v })} />
              <Field label="Visits per period" hint="0 for unlimited"><Input inputMode="numeric" value={f.visitsPerPeriod} onChange={(e) => setF({ ...f, visitsPerPeriod: e.target.value })} /></Field>
              <Field label="Benefits" hint="One per line"><Textarea rows={3} value={f.benefits} onChange={(e) => setF({ ...f, benefits: e.target.value })} /></Field>
              <Field label="Description"><Textarea rows={2} maxLength={1024} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} /></Field>
              <SwitchField label="On sale" checked={f.isActive} onCheckedChange={(v) => setF({ ...f, isActive: v })} />
              <DialogFooter>
                {f.id && <RemoveButton kind="membership-plan" id={f.id} name={f.name} invalidate={[['mship-plans']]} onDone={() => setF(null)} />}
                <Button type="button" variant="ghost" onClick={() => setF(null)}>Cancel</Button><Button type="submit" loading={save.isPending}>Save plan</Button>
              </DialogFooter>
            </form>
          </DialogContent>
        </Dialog>
      )}
    </>
  )
}
