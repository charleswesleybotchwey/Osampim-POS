import { useState } from 'react'
import { Link, NavLink, Outlet } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { CheckCircle2, Circle, RotateCw, Undo2 } from 'lucide-react'
import { get, post } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { cn, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Card } from '@/components/ui/card'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { useAccounts } from '@/features/accounting/shared'
import { NETWORK_LABEL } from './gateway'
import { CHARGE_LABEL, CHARGE_VARIANT, type Callback, type Charge, type EInvoice, type EInvoiceDetail, type GatewayRefund, type PaymentsOverview, type Settlement, type SettlementPreview } from './types'

const TABS = [
  { to: 'overview', label: 'Overview', permission: 'payments.view' },
  { to: 'charges', label: 'Gateway payments', permission: 'payments.view' },
  { to: 'refunds', label: 'Refunds', permission: 'payments.view' },
  { to: 'settlements', label: 'Payouts', permission: 'payments.view' },
  { to: 'evat', label: 'GRA E-VAT', permission: 'payments.view' },
  { to: 'callbacks', label: 'Callback log', permission: 'payments.manage' },
]

export function PaymentsLayout() {
  const has = useSession((s) => s.has)
  return (
    <div className="space-y-5">
      <nav className="-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0">
        {TABS.filter((t) => has(t.permission)).map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>{t.label}</NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

const when = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) : '—')
const today = () => { const d = new Date(); d.setMinutes(d.getMinutes() - d.getTimezoneOffset()); return d.toISOString().slice(0, 10) }
const PURPOSE: Record<string, string> = { Order: 'Bill', Deposit: 'Booking deposit', Folio: 'Folio', OnlineBooking: 'Online deposit', Event: 'Event', Invoice: 'Company invoice' }

function Stat({ label, value, to, warn }: { label: string; value: string | number; to: string; warn?: boolean }) {
  return <Link to={to}><Card className={cn('p-4 transition-colors hover:bg-secondary/50', warn && 'border-warning')}><div className="text-xs text-muted-foreground">{label}</div><div className="text-2xl font-semibold tabular-nums">{value}</div></Card></Link>
}

export function PaymentsOverviewPage() {
  const has = useSession((s) => s.has)
  const qc = useQueryClient()
  const o = useQuery({ queryKey: ['pay-overview'], queryFn: () => get<PaymentsOverview>('/api/payments/overview'), refetchInterval: 60_000 })
  const run = useMutation({ mutationFn: () => post('/api/payments/run-now'), onSuccess: () => { qc.invalidateQueries({ queryKey: ['pay-overview'] }); toast.success('Checked with the gateway and GRA') }, onError: (e) => toast.error(e.message) })
  if (o.isLoading) return <Loading />
  if (o.error) return <ErrorBox error={o.error} />
  const d = o.data!
  const steps = [
    { done: !!d.provider, text: d.provider ? `Gateway: ${d.provider}${d.provider === 'Simulated' ? ' (training — no money moves)' : ''}` : 'Set up the payment gateway on the server (Payments:Provider with the Paystack or Hubtel keys — see the deployment guide)' },
    { done: d.evatMode !== 'off', text: d.evatMode === 'off' ? 'GRA E-VAT signing is off. Turn it on in Settings (gra.evat.mode) once GRA has given you access' : `GRA E-VAT: ${d.evatMode}${d.evatMode === 'simulate' ? ' (training stamp, not sent to GRA)' : ''}` },
  ]
  return (
    <>
      <PageHeader title="Payments" description="Mobile money and card payments taken through the gateway and verified with it, refunds, payouts to the bank, and receipts signed by GRA."
        actions={has('payments.manage') && <Button variant="outline" loading={run.isPending} onClick={() => run.mutate()}><RotateCw /> Check now</Button>} />
      <div className="mb-5 grid grid-cols-2 gap-3 md:grid-cols-5">
        <Stat label="Collected today" value={formatMoney(d.collectedToday)} to="../charges" />
        <Stat label="Waiting for payers" value={d.pending} to="../charges?status=Pending" />
        <Stat label="Paid but not recorded" value={d.unapplied} to="../charges?status=Unapplied" warn={d.unapplied > 0} />
        <Stat label="Refunds to finish" value={d.refundsToFinish} to="../refunds" warn={d.refundsToFinish > 0} />
        <Stat label="Receipts waiting for GRA" value={d.invoicesWaiting} to="../evat" warn={d.invoicesWaiting > 0} />
      </div>
      <div className="grid gap-4 lg:grid-cols-[2fr_1fr]">
        <Card className="p-5">
          <h2 className="mb-3 font-semibold">Set-up</h2>
          <ul className="space-y-2 text-sm">
            {steps.map((x) => <li key={x.text} className="flex gap-2">{x.done ? <CheckCircle2 className="h-5 w-5 shrink-0 text-success" /> : <Circle className="h-5 w-5 shrink-0 text-muted-foreground" />}<span>{x.text}</span></li>)}
          </ul>
          <p className="mt-4 text-sm text-muted-foreground">Mobile money is only marked paid when {d.provider ?? 'the gateway'} confirms it — never from the payer's message or screenshot. To make staff use the prompt for every mobile money payment, set <code>payments.require_gateway_momo</code> to true; supervisors with "manual verify" can still record by hand.</p>
        </Card>
        <Card className="p-5">
          <h2 className="mb-2 font-semibold">Waiting for payout</h2>
          <div className="text-3xl font-semibold tabular-nums">{formatMoney(d.unsettledGross - d.unsettledFees)}</div>
          <div className="text-sm text-muted-foreground">{d.unsettled} payments, {formatMoney(d.unsettledGross)} less {formatMoney(d.unsettledFees)} fees</div>
          <Button className="mt-3" variant="outline" asChild><Link to="../settlements">Record a payout</Link></Button>
          <div className="mt-4 text-sm text-muted-foreground">{d.invoicesSignedToday} receipts signed by GRA today.</div>
        </Card>
      </div>
    </>
  )
}

export function ChargesPage() {
  const has = useSession((s) => s.has)
  const qc = useQueryClient()
  const [status, setStatus] = useState(() => new URLSearchParams(window.location.search).get('status') ?? '')
  const [from, setFrom] = useState('')
  const [search, setSearch] = useState('')
  const [refund, setRefund] = useState<Charge | null>(null)
  const [reason, setReason] = useState('')
  const q = useQuery({ queryKey: ['pay-charges', status, from, search], queryFn: () => get<Charge[]>('/api/payments/charges', { status: status || undefined, from: from || undefined, q: search || undefined }) })
  const check = useMutation({ mutationFn: (id: string) => get<Charge>(`/api/payments/charges/${id}`), onSuccess: () => qc.invalidateQueries({ queryKey: ['pay-charges'] }), onError: (e) => toast.error(e.message) })
  const send = useMutation({
    mutationFn: () => post(`/api/payments/charges/${refund!.id}/refund`, { amount: refund!.amount - refund!.refunded, reason, refundId: uuid() }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['pay-charges'] }); qc.invalidateQueries({ queryKey: ['pay-refunds'] }); setRefund(null); setReason(''); toast.success('Refund sent') },
  })
  return (
    <>
      <PageHeader title="Gateway payments" description="Every prompt and payment link: who paid, what for, and whether the gateway confirmed it. Payments marked “not recorded” reached us but are not on a bill, deposit or folio yet — record them from the till or desk, or send them back." />
      <div className="mb-3 flex flex-wrap gap-2">
        <Select className="w-48" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Status">
          <option value="">All</option><option value="Unapplied">Paid, not recorded</option><option value="Pending">Waiting</option><option value="Succeeded">Paid</option>
          <option value="Failed">Failed</option><option value="Expired">Lapsed</option><option value="PartRefunded">Part refunded</option><option value="Refunded">Refunded</option>
        </Select>
        <Input className="w-40" type="date" value={from} onChange={(e) => setFrom(e.target.value)} aria-label="From" />
        <Input className="w-64" placeholder="Reference, bill number or phone" value={search} onChange={(e) => setSearch(e.target.value)} />
      </div>
      {q.error && <ErrorBox error={q.error} />}
      <Table>
        <THead><TR><TH>When</TH><TH>For</TH><TH>Payer</TH><TH>Reference</TH><TH>Status</TH><TH className="text-right">Amount</TH><TH className="text-right">Fee</TH><TH /></TR></THead>
        <TBody>
          {q.isLoading && <TR><TD colSpan={8}><Loading /></TD></TR>}
          {q.data?.length === 0 && <EmptyRow colSpan={8}>No gateway payments match.</EmptyRow>}
          {q.data?.map((c) => {
            const unapplied = c.status === 'Succeeded' && !c.claimedBy
            return (
              <TR key={c.id}>
                <TD className="whitespace-nowrap">{when(c.createdAt)}</TD>
                <TD>{PURPOSE[c.purpose] ?? c.purpose} {c.purposeRef}</TD>
                <TD>{c.channel === 'Link' ? 'Payment page' : `${c.phoneMasked} · ${NETWORK_LABEL[c.network ?? ''] ?? c.network}`}</TD>
                <TD className="font-mono text-xs">{c.providerReference}</TD>
                <TD><Badge variant={unapplied ? 'warning' : CHARGE_VARIANT[c.status] ?? 'outline'}>{unapplied ? 'Paid, not recorded' : CHARGE_LABEL[c.status] ?? c.status}</Badge>{c.message && c.status !== 'Succeeded' && <div className="max-w-xs text-xs text-muted-foreground">{c.message}</div>}</TD>
                <TD className="text-right tabular-nums">{formatMoney(c.amount)}{c.refunded > 0 && <div className="text-xs text-destructive">−{formatMoney(c.refunded)}</div>}</TD>
                <TD className="text-right tabular-nums text-muted-foreground">{c.fee ? formatMoney(c.fee) : '—'}</TD>
                <TD className="whitespace-nowrap text-right">
                  {(c.status === 'Pending' || c.status === 'Expired') && <Button size="sm" variant="ghost" loading={check.isPending && check.variables === c.id} onClick={() => check.mutate(c.id)}>Check</Button>}
                  {unapplied && has('payments.manage') && <Button size="sm" variant="outline" onClick={() => setRefund(c)}><Undo2 /> Send back</Button>}
                </TD>
              </TR>
            )
          })}
        </TBody>
      </Table>
      <Dialog open={!!refund} onOpenChange={(o) => !o && setRefund(null)}>
        <DialogContent title="Send the money back" description={refund ? `${formatMoney(refund.amount - refund.refunded)} to ${refund.phoneMasked || 'the payer'} through ${refund.provider}.` : ''}>
          <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); send.mutate() }}>
            <Field label="Reason"><Input required autoFocus value={reason} placeholder="e.g. paid twice, bill settled in cash" onChange={(e) => setReason(e.target.value)} /></Field>
            {send.error && <ErrorBox error={send.error} />}
            <DialogFooter><Button type="submit" variant="destructive" loading={send.isPending}>Send back</Button></DialogFooter>
          </form>
        </DialogContent>
      </Dialog>
    </>
  )
}

export function RefundsPage() {
  const has = useSession((s) => s.has)
  const qc = useQueryClient()
  const [status, setStatus] = useState('')
  const [finish, setFinish] = useState<GatewayRefund | null>(null)
  const [reference, setReference] = useState('')
  const q = useQuery({ queryKey: ['pay-refunds', status], queryFn: () => get<GatewayRefund[]>('/api/payments/refunds', { status: status || undefined }) })
  const done = useMutation({
    mutationFn: () => post(`/api/payments/refunds/${finish!.id}/complete`, { reference }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['pay-refunds'] }); setFinish(null); setReference(''); toast.success('Refund marked done') },
  })
  return (
    <>
      <PageHeader title="Refunds" description="Money sent back through the gateway. Gateways without a refund service (Hubtel) list the refund here to send by hand; mark it done with the reference once sent." />
      <Select className="mb-3 w-48" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Status">
        <option value="">All</option><option value="Manual">To send by hand</option><option value="Pending">With the gateway</option><option value="Processed">Done</option><option value="Failed">Failed</option>
      </Select>
      {q.error && <ErrorBox error={q.error} />}
      <Table>
        <THead><TR><TH>When</TH><TH>For</TH><TH>To</TH><TH>Reason</TH><TH>Status</TH><TH className="text-right">Amount</TH><TH /></TR></THead>
        <TBody>
          {q.isLoading && <TR><TD colSpan={7}><Loading /></TD></TR>}
          {q.data?.length === 0 && <EmptyRow colSpan={7}>No refunds.</EmptyRow>}
          {q.data?.map((r) => (
            <TR key={r.id}>
              <TD className="whitespace-nowrap">{when(r.createdAt)}<div className="text-xs text-muted-foreground">{r.requestedByName}</div></TD>
              <TD>{r.purposeRef}</TD>
              <TD>{r.phoneMasked || r.provider}{r.network ? ` · ${NETWORK_LABEL[r.network] ?? r.network}` : ''}</TD>
              <TD className="max-w-xs">{r.reason}</TD>
              <TD><Badge variant={CHARGE_VARIANT[r.status] ?? 'outline'}>{r.status === 'Manual' ? 'Send by hand' : r.status === 'Pending' ? 'With gateway' : r.status === 'Processed' ? 'Done' : r.status}</Badge>
                {r.providerReference && <div className="font-mono text-xs">{r.providerReference}</div>}{r.status !== 'Processed' && r.message && <div className="max-w-xs text-xs text-muted-foreground">{r.message}</div>}</TD>
              <TD className="text-right tabular-nums">{formatMoney(r.amount)}</TD>
              <TD className="text-right">{(r.status === 'Manual' || r.status === 'Pending') && has('payments.manage') && <Button size="sm" variant="outline" onClick={() => setFinish(r)}>Mark done</Button>}</TD>
            </TR>
          ))}
        </TBody>
      </Table>
      <Dialog open={!!finish} onOpenChange={(o) => !o && setFinish(null)}>
        <DialogContent title="Refund sent" description={finish ? `${formatMoney(finish.amount)} to ${finish.phoneMasked || 'the payer'}.` : ''}>
          <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); done.mutate() }}>
            <Field label="Reference of the money sent"><Input required autoFocus value={reference} onChange={(e) => setReference(e.target.value)} /></Field>
            {done.error && <ErrorBox error={done.error} />}
            <DialogFooter><Button type="submit" loading={done.isPending}>Mark done</Button></DialogFooter>
          </form>
        </DialogContent>
      </Dialog>
    </>
  )
}

export function SettlementsPage() {
  const has = useSession((s) => s.has)
  const qc = useQueryClient()
  const accounts = useAccounts()
  const [upTo, setUpTo] = useState(today())
  const [form, setForm] = useState({ date: today(), bank: '', net: '', reference: '' })
  const list = useQuery({ queryKey: ['pay-settlements'], queryFn: () => get<Settlement[]>('/api/payments/settlements') })
  const preview = useQuery({ queryKey: ['pay-settle-preview', upTo], queryFn: () => get<SettlementPreview>('/api/payments/settlements/preview', { upTo }) })
  const record = useMutation({
    mutationFn: () => post<Settlement>('/api/payments/settlements', { date: form.date, upTo, bankAccountId: form.bank, netReceived: form.net ? Number(form.net) : null, reference: form.reference || null }),
    onSuccess: (s) => { ['pay-settlements', 'pay-settle-preview', 'pay-overview'].forEach((k) => qc.invalidateQueries({ queryKey: [k] })); setForm({ date: today(), bank: '', net: '', reference: '' }); toast.success(`Payout of ${formatMoney(s.net)} posted to the ledger`) },
  })
  const banks = (accounts.data ?? []).filter((a) => !a.isGroup && a.isActive && a.subType === 'Bank')
  const names = Object.fromEntries((accounts.data ?? []).map((a) => [a.id, `${a.code} ${a.name}`]))
  const p = preview.data
  const fees = p && form.net ? Math.max(0, p.gross - Number(form.net)) : p?.fees ?? 0
  return (
    <>
      <PageHeader title="Payouts" description="When the gateway pays collected money into the bank, record it here: the bank is debited with what arrived, the fees go to expenses, and the gateway clearing account is emptied." />
      {has('payments.manage') && (
        <Card className="mb-5 p-5">
          <h2 className="mb-3 font-semibold">Record a payout</h2>
          <form className="grid gap-3 md:grid-cols-5" onSubmit={(e) => { e.preventDefault(); record.mutate() }}>
            <Field label="Payments up to"><Input type="date" required value={upTo} max={today()} onChange={(e) => setUpTo(e.target.value)} /></Field>
            <Field label="Paid into"><Select required value={form.bank} onChange={(e) => setForm({ ...form, bank: e.target.value })}><option value="">Bank account…</option>{banks.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</Select></Field>
            <Field label="Date received"><Input type="date" required value={form.date} max={today()} onChange={(e) => setForm({ ...form, date: e.target.value })} /></Field>
            <Field label="Amount received"><Input type="number" step="0.01" min={0} placeholder={p ? p.net.toFixed(2) : ''} value={form.net} onChange={(e) => setForm({ ...form, net: e.target.value })} /></Field>
            <Field label="Bank reference"><Input value={form.reference} onChange={(e) => setForm({ ...form, reference: e.target.value })} /></Field>
            <div className="text-sm md:col-span-4">
              {preview.isLoading ? 'Working out…' : p && p.count > 0
                ? <>{p.count} {p.provider} payments: <b>{formatMoney(p.gross)}</b> collected, fees <b>{formatMoney(fees)}</b>, payout <b>{formatMoney(p.gross - fees)}</b>.{form.net && Math.abs(fees - p.fees) > 0.004 && <span className="text-muted-foreground"> (The gateway reported {formatMoney(p.fees)} in fees; the difference is booked as fees.)</span>}</>
                : 'No recorded payments are waiting for a payout up to that date.'}
            </div>
            <div className="flex items-end justify-end"><Button type="submit" loading={record.isPending} disabled={!p || p.count === 0 || !form.bank}>Post payout</Button></div>
          </form>
          {record.error && <div className="mt-3"><ErrorBox error={record.error} /></div>}
        </Card>
      )}
      <Table>
        <THead><TR><TH>Date</TH><TH>Gateway</TH><TH>Bank</TH><TH>Reference</TH><TH className="text-right">Payments</TH><TH className="text-right">Collected</TH><TH className="text-right">Fees</TH><TH className="text-right">Received</TH></TR></THead>
        <TBody>
          {list.isLoading && <TR><TD colSpan={8}><Loading /></TD></TR>}
          {list.data?.length === 0 && <EmptyRow colSpan={8}>No payouts recorded yet.</EmptyRow>}
          {list.data?.map((s) => (
            <TR key={s.id}>
              <TD>{new Date(s.date + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })}<div className="text-xs text-muted-foreground">{s.recordedByName}</div></TD>
              <TD>{s.provider}</TD><TD>{names[s.bankAccountId] ?? '—'}</TD><TD>{s.reference ?? '—'}</TD>
              <TD className="text-right tabular-nums">{s.charges}</TD><TD className="text-right tabular-nums">{formatMoney(s.gross)}</TD>
              <TD className="text-right tabular-nums text-muted-foreground">{formatMoney(s.fees)}</TD><TD className="text-right font-medium tabular-nums">{formatMoney(s.net)}</TD>
            </TR>
          ))}
        </TBody>
      </Table>
    </>
  )
}

export function EvatPage() {
  const has = useSession((s) => s.has)
  const qc = useQueryClient()
  const [status, setStatus] = useState('')
  const [open, setOpen] = useState<string | null>(null)
  const q = useQuery({ queryKey: ['pay-evat', status], queryFn: () => get<EInvoice[]>('/api/payments/einvoices', { status: status || undefined }), refetchInterval: 30_000 })
  const detail = useQuery({ queryKey: ['pay-evat-detail', open], enabled: !!open, queryFn: () => get<EInvoiceDetail>(`/api/payments/einvoices/${open}`) })
  const retry = useMutation({ mutationFn: (id: string) => post(`/api/payments/einvoices/${id}/retry`), onSuccess: () => { qc.invalidateQueries({ queryKey: ['pay-evat'] }); toast.success('Sent to GRA again') }, onError: (e) => toast.error(e.message) })
  const pretty = (json?: string | null) => { if (!json) return '—'; try { return JSON.stringify(JSON.parse(json), null, 2) } catch { return json } }
  return (
    <>
      <PageHeader title="GRA E-VAT" description="Each closed bill and refund is sent to GRA's E-VAT system; the SDC id, signature and QR code GRA returns are printed on the receipt. When GRA cannot be reached, receipts print with “signature pending” and are sent again automatically." />
      <Select className="mb-3 w-48" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Status">
        <option value="">All</option><option value="Pending">Waiting</option><option value="Failed">Failed</option><option value="Signed">Signed</option><option value="Skipped">Skipped</option>
      </Select>
      {q.error && <ErrorBox error={q.error} />}
      <Table>
        <THead><TR><TH>When</TH><TH>Document</TH><TH>Status</TH><TH>SDC</TH><TH className="text-right">Total</TH><TH /></TR></THead>
        <TBody>
          {q.isLoading && <TR><TD colSpan={6}><Loading /></TD></TR>}
          {q.data?.length === 0 && <EmptyRow colSpan={6}>Nothing sent to GRA yet. Signing starts when gra.evat.mode is set in Settings.</EmptyRow>}
          {q.data?.map((e) => (
            <TR key={e.id}>
              <TD className="whitespace-nowrap">{when(e.createdAt)}</TD>
              <TD>{e.sourceType === 'Refund' ? 'Refund' : 'Bill'} {e.number}</TD>
              <TD><Badge variant={CHARGE_VARIANT[e.status] ?? 'outline'}>{e.status === 'Pending' ? `Waiting (try ${e.attempts})` : e.status}</Badge>{e.error && e.status !== 'Signed' && <div className="max-w-sm text-xs text-muted-foreground">{e.error}</div>}</TD>
              <TD className="font-mono text-xs">{e.sdcId ? <>{e.sdcId}<div>{e.receiptNumber}</div></> : '—'}</TD>
              <TD className="text-right tabular-nums">{formatMoney(e.total)}</TD>
              <TD className="whitespace-nowrap text-right">
                {has('payments.einvoice.manage') && <Button size="sm" variant="ghost" onClick={() => setOpen(e.id)}>Details</Button>}
                {has('payments.einvoice.manage') && e.status !== 'Signed' && <Button size="sm" variant="outline" loading={retry.isPending && retry.variables === e.id} onClick={() => retry.mutate(e.id)}>Send again</Button>}
              </TD>
            </TR>
          ))}
        </TBody>
      </Table>
      <Dialog open={!!open} onOpenChange={(o) => !o && setOpen(null)}>
        <DialogContent title={detail.data ? `E-VAT ${detail.data.number}` : 'E-VAT'} className="max-w-3xl">
          {detail.isLoading && <Loading />}
          {detail.data && (
            <div className="grid gap-3 md:grid-cols-2">
              <div><div className="mb-1 text-sm font-medium">Sent to GRA</div><pre className="max-h-96 overflow-auto rounded-md bg-muted p-2 text-xs">{pretty(detail.data.requestJson)}</pre></div>
              <div><div className="mb-1 text-sm font-medium">GRA's answer</div><pre className="max-h-96 overflow-auto rounded-md bg-muted p-2 text-xs">{pretty(detail.data.responseJson)}</pre>{detail.data.error && <p className="mt-2 text-sm text-destructive">{detail.data.error}</p>}</div>
            </div>
          )}
        </DialogContent>
      </Dialog>
    </>
  )
}

export function CallbacksPage() {
  const q = useQuery({ queryKey: ['pay-callbacks'], queryFn: () => get<Callback[]>('/api/payments/callbacks'), refetchInterval: 30_000 })
  return (
    <>
      <PageHeader title="Callback log" description="What the gateway sent this server, and what was done. A callback only triggers a check with the gateway; it never marks a payment paid on its own." />
      {q.error && <ErrorBox error={q.error} />}
      <Table>
        <THead><TR><TH>When</TH><TH>Gateway</TH><TH>Event</TH><TH>Reference</TH><TH>Signed</TH><TH>Outcome</TH></TR></THead>
        <TBody>
          {q.isLoading && <TR><TD colSpan={6}><Loading /></TD></TR>}
          {q.data?.length === 0 && <EmptyRow colSpan={6}>No callbacks received yet.</EmptyRow>}
          {q.data?.map((c) => (
            <TR key={c.id}>
              <TD className="whitespace-nowrap">{when(c.receivedAt)}</TD><TD>{c.provider}</TD><TD>{c.eventType}</TD><TD className="font-mono text-xs">{c.reference ?? '—'}</TD>
              <TD>{c.provider === 'Paystack' ? (c.signatureValid ? <Badge variant="success">Valid</Badge> : <Badge variant="destructive">Wrong</Badge>) : <span className="text-muted-foreground">n/a</span>}</TD>
              <TD className="max-w-md text-sm">{c.outcome}</TD>
            </TR>
          ))}
        </TBody>
      </Table>
    </>
  )
}
