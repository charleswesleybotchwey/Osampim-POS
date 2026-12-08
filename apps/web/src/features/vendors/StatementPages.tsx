import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Printer, Trash2, TrendingDown, TrendingUp } from 'lucide-react'
import { del, get, post } from '@/lib/api'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { BalanceText, StatusBadge, VendorSelect, addDays, fmtDate, lastMonth, money, monthStart, printStatement, todayIso, useMoneyAccounts, useVendors } from './shared'
import type { Charge, Meter, Performance, Portal, Reading, Statement } from './types'

// ================= statements =================

export function StatementsPage() {
  const has = useSession((s) => s.has)
  const [vendorId, setVendorId] = useState(''); const [status, setStatus] = useState('')
  const q = useQuery({ queryKey: ['vendor-statements', vendorId, status], queryFn: () => get<Statement[]>('/api/vendors/statements', { vendorId: vendorId || undefined, status: status || undefined }) })
  const [prepare, setPrepare] = useState(false)
  const [open, setOpen] = useState<string | null>(null)
  const rows = q.data ?? []
  const owed = rows.filter((s) => s.status === 'Issued').reduce((a, s) => a + s.outstanding, 0)
  return (
    <>
      <PageHeader title="Statements" description="Each period: sales collected for the vendor, less the hotel's commission, rent, utilities and charges. Issuing posts it to the ledger; settling pays the vendor (or receives what they owe)."
        actions={has('vendors.settle') && <Button onClick={() => setPrepare(true)}><Plus /> Prepare statement</Button>} />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <VendorSelect all className="h-9 w-56" value={vendorId} onChange={setVendorId} />
        <Select className="h-9 w-40" value={status} onChange={(e) => setStatus(e.target.value)}><option value="">Any status</option><option>Draft</option><option>Issued</option><option>Settled</option></Select>
        {owed !== 0 && <span className="text-sm">Outstanding on issued statements: <BalanceText value={owed} /></span>}
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Statement</TH><TH>Vendor</TH><TH>Period</TH><TH className="text-right">Sales</TH><TH className="text-right">Hotel's take</TH><TH className="text-right">Net</TH><TH>Status</TH></TR></THead>
            <TBody>
              {rows.length === 0 && <EmptyRow colSpan={7}>No statements.</EmptyRow>}
              {rows.map((s) => (
                <TR key={s.id} className="cursor-pointer" onClick={() => setOpen(s.id)}>
                  <TD className="font-mono text-xs">{s.number}</TD>
                  <TD>{s.vendorName}</TD>
                  <TD className="whitespace-nowrap text-sm">{fmtDate(s.periodFrom)} – {fmtDate(s.periodTo)}</TD>
                  <TD className="text-right tabular-nums">{money(s.sales - s.refunds)}</TD>
                  <TD className="text-right tabular-nums">{money(s.commission + s.rent + s.utilities + s.otherCharges)}</TD>
                  <TD className={cn('text-right tabular-nums', s.net < 0 && 'text-destructive')}>{money(s.net)}</TD>
                  <TD><StatusBadge status={s.status} />{s.status === 'Issued' && s.settled !== 0 && <div className="text-xs text-muted-foreground">{money(Math.abs(s.outstanding))} left</div>}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      {prepare && <PrepareDialog onClose={() => setPrepare(false)} onPrepared={(id) => { setPrepare(false); setOpen(id) }} />}
      {open && <StatementDialog id={open} onClose={() => setOpen(null)} />}
    </>
  )
}

function PrepareDialog({ onClose, onPrepared }: { onClose: () => void; onPrepared: (id: string) => void }) {
  const qc = useQueryClient()
  const lm = lastMonth()
  const [vendorId, setVendorId] = useState(''); const [from, setFrom] = useState(lm.from); const [to, setTo] = useState(lm.to)
  const prep = useMutation({
    mutationFn: () => post<Statement>('/api/vendors/statements', { vendorId, periodFrom: from, periodTo: to }),
    onSuccess: (s) => { qc.invalidateQueries({ queryKey: ['vendor-statements'] }); onPrepared(s.id) },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Prepare a statement">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); prep.mutate() }}>
          <Field label="Vendor"><VendorSelect value={vendorId} onChange={setVendorId} /></Field>
          <div className="grid grid-cols-2 gap-3">
            <Field label="From"><Input type="date" value={from} onChange={(e) => setFrom(e.target.value)} required /></Field>
            <Field label="To"><Input type="date" value={to} onChange={(e) => setTo(e.target.value)} required /></Field>
          </div>
          <p className="text-xs text-muted-foreground">Preparing again recalculates the draft. Unbilled meter readings and charges up to the end date are included.</p>
          <DialogFooter><Button type="submit" loading={prep.isPending}>Prepare</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export function StatementView({ s }: { s: Statement }) {
  return (
    <div className="space-y-3">
      <div className="text-sm text-muted-foreground">{fmtDate(s.periodFrom)} – {fmtDate(s.periodTo)} · {s.bills} bills · prepared by {s.preparedByName}{s.issuedByName && ` · issued by ${s.issuedByName} ${fmtDate(s.issuedAt)}`}</div>
      <Table>
        <TBody>
          {s.lines.map((l, i) => (
            <TR key={i}><TD className="text-sm">{l.description}</TD><TD className={cn('text-right tabular-nums', l.amount < 0 && 'text-muted-foreground')}>{money(l.amount)}</TD></TR>
          ))}
          <TR className="font-semibold"><TD>{s.net >= 0 ? 'Due to the vendor' : 'Owed by the vendor'}</TD><TD className="text-right tabular-nums">{money(Math.abs(s.net))}</TD></TR>
        </TBody>
      </Table>
      {s.settlements.length > 0 && (
        <Table>
          <THead><TR><TH>Settled</TH><TH>Reference</TH><TH>By</TH><TH className="text-right">Amount</TH></TR></THead>
          <TBody>{s.settlements.map((x) => <TR key={x.id}><TD className="text-sm">{fmtDate(x.date)} <span className="font-mono text-xs">{x.number}</span></TD><TD className="text-sm">{x.reference ?? '—'}</TD><TD className="text-sm">{x.recordedByName}</TD><TD className="text-right tabular-nums">{money(Math.abs(x.amount))}</TD></TR>)}</TBody>
        </Table>
      )}
    </div>
  )
}

function StatementDialog({ id, onClose }: { id: string; onClose: () => void }) {
  const qc = useQueryClient()
  const can = useSession((s) => s.has)('vendors.settle')
  const q = useQuery({ queryKey: ['vendor-statement', id], queryFn: () => get<Statement>(`/api/vendors/statements/${id}`) })
  const accounts = useMoneyAccounts(can)
  const [pay, setPay] = useState({ amount: '', accountId: '', date: todayIso(), reference: '' })
  const done = (s?: Statement) => { qc.invalidateQueries({ queryKey: ['vendor-statements'] }); qc.invalidateQueries({ queryKey: ['vendor-statement', id] }); qc.invalidateQueries({ queryKey: ['vendors'] }); return s }
  const issue = useMutation({ mutationFn: () => post<Statement>(`/api/vendors/statements/${id}/issue`), onSuccess: (s) => { toast.success(`${s.number} issued and posted`); done() }, onError: (e) => toast.error(e.message) })
  const recalc = useMutation({ mutationFn: (s: Statement) => post<Statement>('/api/vendors/statements', { vendorId: s.vendorId, periodFrom: s.periodFrom, periodTo: s.periodTo }), onSuccess: () => { toast.success('Recalculated'); done() }, onError: (e) => toast.error(e.message) })
  const remove = useMutation({ mutationFn: () => del(`/api/vendors/statements/${id}`), onSuccess: () => { done(); onClose() }, onError: (e) => toast.error(e.message) })
  const settle = useMutation({
    mutationFn: () => post<Statement>(`/api/vendors/statements/${id}/settle`, { id: crypto.randomUUID(), amount: Number(pay.amount), accountId: pay.accountId, date: pay.date || null, reference: pay.reference.trim() || null }),
    onSuccess: (s) => { toast.success(s.status === 'Settled' ? `${s.number} settled` : 'Part settlement recorded'); setPay({ ...pay, amount: '', reference: '' }); done() },
    onError: (e) => toast.error(e.message),
  })
  const s = q.data
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={s ? `${s.number} · ${s.vendorName}` : 'Statement'} className="max-w-2xl">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : s && (
          <div className="space-y-4">
            <div className="flex items-center gap-2"><StatusBadge status={s.status} />{s.status === 'Issued' && <span className="text-sm">Outstanding <b className="tabular-nums">{money(Math.abs(s.outstanding))}</b> {s.outstanding > 0 ? 'to pay' : 'to collect'}</span>}</div>
            <StatementView s={s} />
            {can && s.status === 'Issued' && (
              <form className="grid gap-2 rounded-lg border p-3 sm:grid-cols-5" onSubmit={(e) => { e.preventDefault(); settle.mutate() }}>
                <div className="text-sm font-medium sm:col-span-5">{s.outstanding > 0 ? 'Pay the vendor' : 'Receive from the vendor'}</div>
                <Input className="h-9" type="number" step="0.01" min={0.01} placeholder={Math.abs(s.outstanding).toFixed(2)} value={pay.amount} onChange={(e) => setPay({ ...pay, amount: e.target.value })} required />
                <Select className="h-9" value={pay.accountId} onChange={(e) => setPay({ ...pay, accountId: e.target.value })} required>
                  <option value="">{s.outstanding > 0 ? 'Pay from…' : 'Into…'}</option>
                  {(accounts.data ?? []).map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}
                </Select>
                <Input className="h-9" type="date" value={pay.date} onChange={(e) => setPay({ ...pay, date: e.target.value })} />
                <Input className="h-9" placeholder="Reference" value={pay.reference} onChange={(e) => setPay({ ...pay, reference: e.target.value })} />
                <Button type="submit" size="sm" className="h-9" loading={settle.isPending}>Record</Button>
              </form>
            )}
            <DialogFooter>
              <Button variant="outline" onClick={() => printStatement(s)}><Printer /> Print</Button>
              {can && s.status === 'Draft' && <>
                <Button variant="ghost" onClick={() => remove.mutate()} loading={remove.isPending}><Trash2 /> Delete draft</Button>
                <Button variant="outline" onClick={() => recalc.mutate(s)} loading={recalc.isPending}>Recalculate</Button>
                <Button onClick={() => issue.mutate()} loading={issue.isPending}>Issue and post</Button>
              </>}
            </DialogFooter>
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}

// ================= utilities and charges =================

export function UtilitiesPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [vendorId, setVendorId] = useState('')
  const meters = useQuery({ queryKey: ['vendor-meters', vendorId], queryFn: () => get<Meter[]>('/api/vendors/meters', { vendorId: vendorId || undefined }) })
  const readings = useQuery({ queryKey: ['vendor-readings', vendorId], queryFn: () => get<Reading[]>('/api/vendors/readings', { vendorId: vendorId || undefined }) })
  const charges = useQuery({ queryKey: ['vendor-charges', vendorId], queryFn: () => get<Charge[]>('/api/vendors/charges', { vendorId: vendorId || undefined }) })
  const vendors = useVendors()
  const vname = (id: string) => vendors.data?.find((v) => v.id === id)?.name ?? ''
  const [entry, setEntry] = useState<Record<string, string>>({})
  const [rollover, setRollover] = useState<Record<string, string>>({})
  const [date, setDate] = useState(todayIso())
  const refresh = () => { qc.invalidateQueries({ queryKey: ['vendor-meters'] }); qc.invalidateQueries({ queryKey: ['vendor-readings'] }); qc.invalidateQueries({ queryKey: ['vendor-charges'] }) }
  const record = useMutation({
    mutationFn: (m: Meter) => post<Reading>('/api/vendors/readings', { id: crypto.randomUUID(), meterId: m.id, date, reading: Number(entry[m.id]), rollover: rollover[m.id] ? Number(rollover[m.id]) : null, note: null }),
    onSuccess: (r) => { toast.success(`${r.serial}: ${r.units} units, ${money(r.amount)}`); setEntry((e) => ({ ...e, [r.meterId]: '' })); refresh() },
    onError: (e) => toast.error(e.message),
  })
  const dropReading = useMutation({ mutationFn: (id: string) => del(`/api/vendors/readings/${id}`), onSuccess: refresh, onError: (e) => toast.error(e.message) })
  const [ch, setCh] = useState({ vendorId: '', date: todayIso(), description: '', amount: '' })
  const addCharge = useMutation({
    mutationFn: () => post('/api/vendors/charges', { id: crypto.randomUUID(), vendorId: ch.vendorId, date: ch.date, description: ch.description, amount: Number(ch.amount) }),
    onSuccess: () => { toast.success('Charge added to the next statement'); setCh({ ...ch, description: '', amount: '' }); refresh() },
    onError: (e) => toast.error(e.message),
  })
  const dropCharge = useMutation({ mutationFn: (id: string) => del(`/api/vendors/charges/${id}`), onSuccess: refresh, onError: (e) => toast.error(e.message) })
  const active = (meters.data ?? []).filter((m) => m.isActive)
  return (
    <>
      <PageHeader title="Utilities and charges" description="Read the sub-meters (units since the last reading × the meter's rate) and add one-off charges or credits. Unbilled items go on the vendor's next statement." />
      <div className="mb-3"><VendorSelect all className="h-9 w-56" value={vendorId} onChange={setVendorId} /></div>
      <div className="grid gap-5 xl:grid-cols-2">
        <Card className="min-w-0 space-y-3 p-4">
          <div className="flex flex-wrap items-center justify-between gap-2"><h2 className="font-semibold">Meter readings</h2>
            {has('vendors.utilities') && <Input className="h-9 w-40" type="date" value={date} onChange={(e) => setDate(e.target.value)} />}</div>
          {meters.isLoading ? <Loading /> : meters.error ? <ErrorBox error={meters.error} /> : (
            <Table>
              <THead><TR><TH>Meter</TH><TH className="text-right">Last</TH>{has('vendors.utilities') && <TH>New reading</TH>}</TR></THead>
              <TBody>
                {active.length === 0 && <EmptyRow colSpan={3}>No meters (add them on the vendor).</EmptyRow>}
                {active.map((m) => (
                  <TR key={m.id}>
                    <TD><span className="font-mono text-sm">{m.serial}</span><div className="text-xs text-muted-foreground">{vname(m.vendorId)} · {m.kind} · {money(m.rate)}/{m.unit}</div></TD>
                    <TD className="text-right tabular-nums">{m.lastReading ?? m.initialReading}<div className="text-xs text-muted-foreground">{m.lastReadingDate ? fmtDate(m.lastReadingDate) : 'start'}</div></TD>
                    {has('vendors.utilities') && (
                      <TD>
                        <form className="flex gap-1" onSubmit={(e) => { e.preventDefault(); record.mutate(m) }}>
                          <Input className="h-8 w-28" type="number" step="0.01" min={0} value={entry[m.id] ?? ''} onChange={(e) => setEntry({ ...entry, [m.id]: e.target.value })} required />
                          {entry[m.id] && Number(entry[m.id]) < (m.lastReading ?? m.initialReading) &&
                            <Input className="h-8 w-28" type="number" placeholder="Rolls over at" value={rollover[m.id] ?? ''} onChange={(e) => setRollover({ ...rollover, [m.id]: e.target.value })} />}
                          <Button size="sm" className="h-8" type="submit">Save</Button>
                        </form>
                      </TD>
                    )}
                  </TR>
                ))}
              </TBody>
            </Table>
          )}
          <Table>
            <THead><TR><TH>Date</TH><TH>Meter</TH><TH className="text-right">Units</TH><TH className="text-right">Amount</TH><TH /></TR></THead>
            <TBody>
              {(readings.data ?? []).length === 0 && <EmptyRow colSpan={5}>No readings.</EmptyRow>}
              {(readings.data ?? []).slice(0, 50).map((r) => (
                <TR key={r.id}>
                  <TD className="whitespace-nowrap text-sm">{fmtDate(r.date)}</TD>
                  <TD className="text-sm">{r.serial}<div className="text-xs text-muted-foreground">{r.vendorName} · {r.previous} → {r.reading}</div></TD>
                  <TD className="text-right tabular-nums">{r.units}</TD>
                  <TD className="text-right tabular-nums">{money(r.amount)}{r.billed && <div className="text-xs text-muted-foreground">billed</div>}</TD>
                  <TD className="text-right">{!r.billed && has('vendors.utilities') && <Button size="sm" variant="ghost" onClick={() => dropReading.mutate(r.id)}><Trash2 /></Button>}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </Card>
        <Card className="min-w-0 space-y-3 p-4">
          <h2 className="font-semibold">Charges and credits</h2>
          {has('vendors.manage') && (
            <form className="grid gap-2 sm:grid-cols-2" onSubmit={(e) => { e.preventDefault(); addCharge.mutate() }}>
              <VendorSelect className="h-9" value={ch.vendorId} onChange={(id) => setCh({ ...ch, vendorId: id })} />
              <Input className="h-9" type="date" value={ch.date} onChange={(e) => setCh({ ...ch, date: e.target.value })} required />
              <Input className="h-9" placeholder="Description (marketing levy, damage, credit…)" value={ch.description} onChange={(e) => setCh({ ...ch, description: e.target.value })} required />
              <div className="flex gap-2"><Input className="h-9" type="number" step="0.01" placeholder="Amount (− for a credit)" value={ch.amount} onChange={(e) => setCh({ ...ch, amount: e.target.value })} required />
                <Button type="submit" size="sm" className="h-9" loading={addCharge.isPending}><Plus /> Add</Button></div>
            </form>
          )}
          <Table>
            <THead><TR><TH>Date</TH><TH>Charge</TH><TH className="text-right">Amount</TH><TH /></TR></THead>
            <TBody>
              {(charges.data ?? []).length === 0 && <EmptyRow colSpan={4}>No charges.</EmptyRow>}
              {(charges.data ?? []).map((c) => (
                <TR key={c.id}>
                  <TD className="whitespace-nowrap text-sm">{fmtDate(c.date)}</TD>
                  <TD className="text-sm">{c.description}<div className="text-xs text-muted-foreground">{c.vendorName}{c.billed && ' · billed'}</div></TD>
                  <TD className={cn('text-right tabular-nums', c.amount < 0 && 'text-success')}>{money(c.amount)}</TD>
                  <TD className="text-right">{!c.billed && has('vendors.manage') && <Button size="sm" variant="ghost" onClick={() => dropCharge.mutate(c.id)}><Trash2 /></Button>}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </Card>
      </div>
    </>
  )
}

// ================= performance =================

export function PerformancePage() {
  const lm = lastMonth()
  const [from, setFrom] = useState(lm.from); const [to, setTo] = useState(lm.to)
  const q = useQuery({ queryKey: ['vendor-performance', from, to], queryFn: () => get<Performance[]>('/api/vendors/performance', { from, to }) })
  const rows = q.data ?? []
  const total = (k: keyof Performance) => rows.reduce((a, r) => a + (r[k] as number), 0)
  return (
    <>
      <PageHeader title="Vendor performance" description="Sales in each vendor's outlets against the previous period of the same length, and what the hotel earned from them on issued statements." />
      <div className="mb-3 flex flex-wrap gap-2">
        <Input className="h-9 w-40" type="date" value={from} onChange={(e) => setFrom(e.target.value)} />
        <Input className="h-9 w-40" type="date" value={to} onChange={(e) => setTo(e.target.value)} />
        <Button size="sm" variant="outline" className="h-9" onClick={() => { const t = todayIso(); setFrom(monthStart(t)); setTo(t) }}>This month</Button>
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Vendor</TH><TH className="text-right">Bills</TH><TH className="text-right">Sales</TH><TH className="text-right">Avg bill</TH><TH className="text-right">vs before</TH><TH className="text-right">Commission</TH><TH className="text-right">Rent</TH><TH className="text-right">Utilities</TH><TH className="text-right">Hotel income</TH><TH className="text-right">Balance</TH></TR></THead>
            <TBody>
              {rows.length === 0 && <EmptyRow colSpan={10}>No vendors.</EmptyRow>}
              {rows.map((r) => (
                <TR key={r.vendorId}>
                  <TD><div className="font-medium">{r.name}</div><div className="text-xs text-muted-foreground">{r.businessType}</div></TD>
                  <TD className="text-right tabular-nums">{r.bills}</TD>
                  <TD className="text-right tabular-nums">{money(r.sales)}</TD>
                  <TD className="text-right tabular-nums">{money(r.averageBill)}</TD>
                  <TD className={cn('text-right tabular-nums', r.growthPercent !== null && r.growthPercent < 0 && 'text-destructive')}>
                    {r.growthPercent === null ? '—' : <span className="inline-flex items-center gap-1">{r.growthPercent < 0 ? <TrendingDown className="h-3.5 w-3.5" /> : <TrendingUp className="h-3.5 w-3.5" />}{r.growthPercent}%</span>}
                  </TD>
                  <TD className="text-right tabular-nums">{money(r.commission)}</TD>
                  <TD className="text-right tabular-nums">{money(r.rent)}</TD>
                  <TD className="text-right tabular-nums">{money(r.utilities)}</TD>
                  <TD className="text-right font-medium tabular-nums">{money(r.hotelIncome)}</TD>
                  <TD className="text-right text-sm"><BalanceText value={r.balance} /></TD>
                </TR>
              ))}
              {rows.length > 1 && (
                <TR className="font-semibold"><TD>Total</TD><TD className="text-right tabular-nums">{total('bills')}</TD><TD className="text-right tabular-nums">{money(total('sales'))}</TD><TD /><TD />
                  <TD className="text-right tabular-nums">{money(total('commission'))}</TD><TD className="text-right tabular-nums">{money(total('rent'))}</TD><TD className="text-right tabular-nums">{money(total('utilities'))}</TD>
                  <TD className="text-right tabular-nums">{money(total('hotelIncome'))}</TD><TD /></TR>
              )}
            </TBody>
          </Table>
        </div>
      )}
    </>
  )
}

// ================= vendor portal =================

export function VendorPortalPage() {
  const [from, setFrom] = useState(monthStart(todayIso())); const [to, setTo] = useState(todayIso())
  const q = useQuery({ queryKey: ['vendor-portal', from, to], queryFn: () => get<Portal>('/api/vendors/portal', { from, to }) })
  const [open, setOpen] = useState<Statement | null>(null)
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const p = q.data!
  const sales = p.sales.reduce((a, d) => a + d.sales - d.refunds, 0)
  const bills = p.sales.reduce((a, d) => a + d.bills, 0)
  const c = p.vendor.contracts.find((x) => x.currentlyActive)
  return (
    <>
      <PageHeader title={p.vendor.name} description="Your sales collected by the hotel, your statements and settlements, and your meter readings." />
      <div className="mb-4 grid gap-3 sm:grid-cols-4">
        <Card className="p-4"><div className="text-xs text-muted-foreground">Sales {fmtDate(from)} – {fmtDate(to)}</div><div className="text-2xl font-semibold tabular-nums">{money(sales)}</div><div className="text-xs text-muted-foreground">{bills} bills</div></Card>
        <Card className="p-4"><div className="text-xs text-muted-foreground">Balance with the hotel</div><div className="text-lg font-semibold"><BalanceText value={p.vendor.balance} /></div></Card>
        <Card className="p-4 sm:col-span-2"><div className="text-xs text-muted-foreground">Your contract</div>
          {c ? <div className="text-sm">{c.number}: {[c.monthlyRent > 0 && `rent ${money(c.monthlyRent)} a month`, c.revenueSharePercent > 0 && `${c.revenueSharePercent}% of sales${c.commissionOnNetSales ? ' before tax' : ''}`, c.minimumMonthlyCommission > 0 && `at least ${money(c.minimumMonthlyCommission)} a month`].filter(Boolean).join(', ')}{c.endDate && `, until ${fmtDate(c.endDate)}`}</div> : <div className="text-sm text-muted-foreground">No active contract.</div>}</Card>
      </div>
      <div className="mb-3 flex flex-wrap gap-2">
        <Input className="h-9 w-40" type="date" value={from} onChange={(e) => setFrom(e.target.value)} />
        <Input className="h-9 w-40" type="date" value={to} onChange={(e) => setTo(e.target.value)} />
        <Button size="sm" variant="outline" className="h-9" onClick={() => { setFrom(addDays(todayIso(), -6)); setTo(todayIso()) }}>Last 7 days</Button>
      </div>
      <div className="grid gap-5 xl:grid-cols-2">
        <Card className="min-w-0 p-4">
          <h2 className="mb-2 font-semibold">Daily sales</h2>
          <Table>
            <THead><TR><TH>Day</TH><TH>Outlet</TH><TH className="text-right">Bills</TH><TH className="text-right">Sales</TH></TR></THead>
            <TBody>
              {p.sales.length === 0 && <EmptyRow colSpan={4}>No sales in this period.</EmptyRow>}
              {p.sales.map((d) => <TR key={d.date + d.outletId}><TD className="text-sm">{fmtDate(d.date)}</TD><TD className="text-sm">{d.outlet}</TD><TD className="text-right tabular-nums">{d.bills}</TD><TD className="text-right tabular-nums">{money(d.sales - d.refunds)}</TD></TR>)}
            </TBody>
          </Table>
        </Card>
        <Card className="min-w-0 p-4">
          <h2 className="mb-2 font-semibold">Statements</h2>
          <Table>
            <THead><TR><TH>Period</TH><TH className="text-right">Net</TH><TH>Status</TH></TR></THead>
            <TBody>
              {p.statements.length === 0 && <EmptyRow colSpan={3}>No statements yet.</EmptyRow>}
              {p.statements.map((s) => (
                <TR key={s.id} className="cursor-pointer" onClick={() => setOpen(s)}>
                  <TD className="text-sm">{fmtDate(s.periodFrom)} – {fmtDate(s.periodTo)}<div className="font-mono text-xs text-muted-foreground">{s.number}</div></TD>
                  <TD className={cn('text-right tabular-nums', s.net < 0 && 'text-destructive')}>{money(s.net)}</TD>
                  <TD><StatusBadge status={s.status} /></TD>
                </TR>
              ))}
            </TBody>
          </Table>
          {p.readings.length > 0 && <>
            <h2 className="mb-2 mt-4 font-semibold">Meter readings</h2>
            <Table>
              <TBody>{p.readings.slice(0, 12).map((r) => <TR key={r.id}><TD className="text-sm">{fmtDate(r.date)} · {r.serial}</TD><TD className="text-right text-sm tabular-nums">{r.previous} → {r.reading} = {r.units}</TD><TD className="text-right tabular-nums">{money(r.amount)}</TD></TR>)}</TBody>
            </Table>
          </>}
        </Card>
      </div>
      {open && (
        <Dialog open onOpenChange={(o) => !o && setOpen(null)}>
          <DialogContent title={open.number} className="max-w-2xl">
            <StatementView s={open} />
            <DialogFooter><Button variant="outline" onClick={() => printStatement(open)}><Printer /> Print</Button></DialogFooter>
          </DialogContent>
        </Dialog>
      )}
    </>
  )
}
