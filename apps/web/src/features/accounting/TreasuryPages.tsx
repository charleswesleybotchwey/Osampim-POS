import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Wand2, Upload, Link2, Unlink, CheckCircle2 } from 'lucide-react'
import { get, post } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { cn, formatDateTime, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { AccountSelect, signed, todayIso, useAccounts } from './shared'
import type { BankWorkspace, Fund, Reconciliation, Voucher, VoucherStatus } from './types'

const V_VARIANT: Record<VoucherStatus, 'warning' | 'success' | 'outline'> = { Pending: 'warning', Approved: 'success', Rejected: 'outline' }

// ================= petty cash =================

export function PettyCashPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const me = useSession((s) => s.user?.fullName)
  const funds = useQuery({ queryKey: ['acc-funds'], queryFn: () => get<Fund[]>('/api/accounting/petty-cash/funds') })
  const [status, setStatus] = useState<VoucherStatus | ''>('Pending')
  const vouchers = useQuery({ queryKey: ['acc-vouchers', status], queryFn: () => get<Voucher[]>('/api/accounting/petty-cash/vouchers', { status: status || undefined }) })
  const [newOpen, setNewOpen] = useState(false); const [topUp, setTopUp] = useState<Fund | null>(null)
  const refresh = () => { qc.invalidateQueries({ queryKey: ['acc-funds'] }); qc.invalidateQueries({ queryKey: ['acc-vouchers'] }); qc.invalidateQueries({ queryKey: ['acc-accounts'] }) }
  const decide = useMutation({
    mutationFn: ({ v, approve, reason }: { v: Voucher; approve: boolean; reason?: string }) => post<Voucher>(`/api/accounting/petty-cash/vouchers/${v.id}/decide`, { approve, reason: reason ?? null }),
    onSuccess: (v) => { toast.success(`${v.number} ${v.status.toLowerCase()}`); refresh() },
    onError: (e) => toast.error(e.message),
  })
  if (funds.isLoading) return <Loading />
  if (funds.error) return <ErrorBox error={funds.error} />
  return (
    <>
      <PageHeader title="Petty cash" description="Small cash spends on a voucher; someone other than the requester approves it, which posts it. Top the fund up from the bank."
        actions={funds.data!.length > 0 && <Button onClick={() => setNewOpen(true)}><Plus /> Voucher</Button>} />
      {funds.data!.length === 0 && <p className="mb-4 text-sm text-muted-foreground">No petty cash fund yet. Add an account of kind PettyCash in the chart of accounts.</p>}
      <div className="mb-5 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
        {funds.data!.map((f) => (
          <div key={f.accountId} className="rounded-xl border bg-card p-4">
            <div className="text-xs text-muted-foreground">{f.code} · {f.name}</div>
            <div className="mt-1 text-2xl font-semibold tabular-nums">{formatMoney(f.balance)}</div>
            <div className="text-xs text-muted-foreground">{f.pendingCount ? `${f.pendingCount} pending · ${formatMoney(f.pending)}` : 'Nothing pending'}</div>
            <Button size="sm" variant="outline" className="mt-2" onClick={() => setTopUp(f)}>Top up</Button>
          </div>
        ))}
      </div>
      <div className="mb-2 flex items-center gap-2"><h3 className="text-sm font-semibold">Vouchers</h3>
        <Select className="h-8 w-36" value={status} onChange={(e) => setStatus(e.target.value as VoucherStatus | '')}><option value="Pending">Pending</option><option value="Approved">Approved</option><option value="Rejected">Rejected</option><option value="">All</option></Select></div>
      {vouchers.isLoading ? <Loading /> : vouchers.error ? <ErrorBox error={vouchers.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Voucher</TH><TH>Paid to</TH><TH>For</TH><TH>Charged to</TH><TH className="text-right">Amount</TH><TH>Status</TH><TH /></TR></THead>
            <TBody>
              {vouchers.data!.length === 0 && <EmptyRow colSpan={7}>No vouchers.</EmptyRow>}
              {vouchers.data!.map((v) => (
                <TR key={v.id}>
                  <TD className="whitespace-nowrap font-mono text-xs">{v.number}<div className="font-sans text-muted-foreground">{v.date} · {v.requestedByName}</div></TD>
                  <TD>{v.payee}</TD><TD className="text-sm">{v.description}{v.receiptRef && <div className="text-xs text-muted-foreground">Receipt {v.receiptRef}</div>}</TD>
                  <TD className="text-sm">{v.expenseAccount}<div className="text-xs text-muted-foreground">from {v.fundName}</div></TD>
                  <TD className="text-right tabular-nums">{formatMoney(v.amount)}</TD>
                  <TD><Badge variant={V_VARIANT[v.status]}>{v.status}</Badge>{v.decidedByName && <div className="text-xs text-muted-foreground">{v.decidedByName}</div>}{v.rejectReason && <div className="text-xs text-muted-foreground">{v.rejectReason}</div>}</TD>
                  <TD className="whitespace-nowrap text-right">{has('accounting.expense.approve') && v.status === 'Pending' && v.requestedByName !== me && <>
                    <Button size="sm" onClick={() => decide.mutate({ v, approve: true })}>Approve</Button>
                    <Button size="sm" variant="ghost" onClick={() => { const r = prompt('Reason for rejecting?'); if (r?.trim()) decide.mutate({ v, approve: false, reason: r.trim() }) }}>Reject</Button>
                  </>}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      {newOpen && <VoucherDialog funds={funds.data!} onClose={() => setNewOpen(false)} onDone={() => { setNewOpen(false); refresh() }} />}
      {topUp && <TopUpDialog fund={topUp} onClose={() => setTopUp(null)} onDone={() => { setTopUp(null); refresh() }} />}
    </>
  )
}

function VoucherDialog({ funds, onClose, onDone }: { funds: Fund[]; onClose: () => void; onDone: () => void }) {
  const [fund, setFund] = useState(funds[0]?.accountId ?? ''); const [payee, setPayee] = useState(''); const [desc, setDesc] = useState(''); const [exp, setExp] = useState('')
  const [amount, setAmount] = useState(''); const [receipt, setReceipt] = useState(''); const [date, setDate] = useState(todayIso()); const [id] = useState(uuid)
  const save = useMutation({
    mutationFn: () => post<Voucher>('/api/accounting/petty-cash/vouchers', { id, fundAccountId: fund, date, payee, description: desc, expenseAccountId: exp, amount: Number(amount), receiptRef: receipt || null }),
    onSuccess: (v) => { toast.success(`${v.number} waiting for approval`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Petty cash voucher">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid grid-cols-2 gap-3">
            <Field label="Fund"><Select value={fund} onChange={(e) => setFund(e.target.value)}>{funds.map((f) => <option key={f.accountId} value={f.accountId}>{f.name} · {formatMoney(f.balance)}</option>)}</Select></Field>
            <Field label="Date"><Input type="date" value={date} onChange={(e) => setDate(e.target.value)} /></Field>
            <Field label="Paid to"><Input value={payee} onChange={(e) => setPayee(e.target.value)} required placeholder="Okada rider, Makola vendor…" /></Field>
            <Field label="Amount"><Input type="number" step="0.01" min={0.01} value={amount} onChange={(e) => setAmount(e.target.value)} required /></Field>
          </div>
          <Field label="What for"><Textarea rows={2} value={desc} onChange={(e) => setDesc(e.target.value)} required /></Field>
          <Field label="Charge to"><AccountSelect value={exp} onChange={setExp} types={['Expense', 'Asset']} required /></Field>
          <Field label="Receipt number"><Input value={receipt} onChange={(e) => setReceipt(e.target.value)} /></Field>
          <DialogFooter><Button type="submit" disabled={!exp || !fund} loading={save.isPending}>Submit for approval</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function TopUpDialog({ fund, onClose, onDone }: { fund: Fund; onClose: () => void; onDone: () => void }) {
  const [from, setFrom] = useState(''); const [amount, setAmount] = useState(''); const [ref, setRef] = useState(''); const [id] = useState(uuid)
  const save = useMutation({
    mutationFn: () => post<Fund>('/api/accounting/petty-cash/top-ups', { id, fundAccountId: fund.accountId, fromAccountId: from, amount: Number(amount), date: null, reference: ref || null }),
    onSuccess: (f) => { toast.success(`${f.name} now holds ${formatMoney(f.balance)}`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Top up ${fund.name}`}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="From"><AccountSelect value={from} onChange={setFrom} subTypes={['Bank', 'Cash', 'MobileMoney']} required /></Field>
          <div className="grid grid-cols-2 gap-3"><Field label="Amount"><Input type="number" step="0.01" min={0.01} value={amount} onChange={(e) => setAmount(e.target.value)} required /></Field><Field label="Reference"><Input value={ref} onChange={(e) => setRef(e.target.value)} placeholder="Cheque number" /></Field></div>
          <DialogFooter><Button type="submit" disabled={!from} loading={save.isPending}>Top up</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

// ================= bank reconciliation =================

/** Reads a pasted statement: date, description, reference, amount (or money in / money out). CSV or tab-separated, header row optional. */
function parseStatement(text: string) {
  const rows = text.split(/\r?\n/).map((l) => l.trim()).filter(Boolean).map((l) => (l.includes('\t') ? l.split('\t') : l.split(/,(?=(?:[^"]*"[^"]*")*[^"]*$)/)).map((c) => c.replace(/^"|"$/g, '').trim()))
  const num = (s?: string) => { const v = Number((s ?? '').replace(/[^0-9.-]/g, '')); return Number.isFinite(v) ? v : 0 }
  const date = (s: string) => {
    const m = s.match(/^(\d{1,2})[/.-](\d{1,2})[/.-](\d{4})$/)   // dd/mm/yyyy (Ghana banks)
    if (m) return `${m[3]}-${m[2].padStart(2, '0')}-${m[1].padStart(2, '0')}`
    const d = new Date(s); return Number.isNaN(d.getTime()) ? null : d.toLocaleDateString('en-CA')
  }
  const out: { date: string; description: string; reference: string | null; amount: number }[] = []
  for (const r of rows) {
    const d = date(r[0] ?? ''); if (!d || r.length < 3) continue
    // 4 columns: date, description, reference, amount · 5 columns: date, description, reference, money out, money in
    const amount = r.length >= 5 ? num(r[4]) - num(r[3]) : num(r[r.length - 1])
    if (!amount) continue
    out.push({ date: d, description: r[1] || 'Statement line', reference: r.length >= 4 ? r[2] || null : null, amount })
  }
  return out
}

export function BankPage() {
  const qc = useQueryClient()
  const accounts = useAccounts()
  const banks = (accounts.data ?? []).filter((a) => !a.isGroup && a.isActive && ['Bank', 'MobileMoney', 'Cash'].includes(a.subType))
  const [accountId, setAccountId] = useState('')
  const id = accountId || banks.find((b) => b.subType === 'Bank')?.id || ''
  const ws = useQuery({ queryKey: ['acc-bank', id], enabled: !!id, queryFn: () => get<BankWorkspace>(`/api/accounting/bank/${id}`) })
  const recs = useQuery({ queryKey: ['acc-recs', id], enabled: !!id, queryFn: () => get<Reconciliation[]>(`/api/accounting/bank/${id}/reconciliations`) })
  const [pick, setPick] = useState<string | null>(null); const [bookPick, setBookPick] = useState<string[]>([])
  const [importOpen, setImportOpen] = useState(false); const [postLine, setPostLine] = useState<string | null>(null); const [recOpen, setRecOpen] = useState(false)
  const refresh = () => { qc.invalidateQueries({ queryKey: ['acc-bank'] }); qc.invalidateQueries({ queryKey: ['acc-recs'] }); qc.invalidateQueries({ queryKey: ['acc-accounts'] }); setPick(null); setBookPick([]) }
  const act = useMutation({
    mutationFn: (a: { kind: 'auto' } | { kind: 'match' } | { kind: 'unmatch'; line: string }) =>
      a.kind === 'auto' ? post<{ matched: number }>(`/api/accounting/bank/${id}/auto-match`)
        : a.kind === 'match' ? post(`/api/accounting/bank/${id}/match`, { statementLineId: pick, bookLineIds: bookPick })
          : post(`/api/accounting/bank/${id}/unmatch/${a.line}`),
    onSuccess: (r, a) => { if (a.kind === 'auto') toast.success(`${(r as { matched: number }).matched} line(s) matched`); refresh() },
    onError: (e) => toast.error(e.message),
  })
  const data = ws.data
  const picked = data?.statement.find((s) => s.id === pick)
  const pickedSum = useMemo(() => (data?.book ?? []).filter((b) => bookPick.includes(b.id)).reduce((s, b) => s + b.amount, 0), [data, bookPick])
  return (
    <>
      <PageHeader title="Bank reconciliation" description="Paste the statement, match it to the books (automatically where the amount and date agree), post bank charges, then sign off at the statement balance."
        actions={<div className="flex gap-2">
          <Select className="w-64" value={id} onChange={(e) => { setAccountId(e.target.value); setPick(null); setBookPick([]) }}>{banks.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}</Select>
        </div>} />
      {!id ? <p className="text-sm text-muted-foreground">No bank or mobile money account in the chart.</p> : ws.isLoading ? <Loading /> : ws.error ? <ErrorBox error={ws.error} /> : data && (
        <>
          <div className="mb-4 flex flex-wrap items-center gap-2">
            <div className="mr-auto text-sm">Book balance <b className="tabular-nums">{signed(data.bookBalance)}</b>{data.lastReconciled && <span className="text-muted-foreground"> · last reconciled {data.lastReconciled} at {signed(data.lastStatementBalance ?? 0)}</span>}</div>
            <Button variant="outline" onClick={() => setImportOpen(true)}><Upload /> Paste statement</Button>
            <Button variant="outline" onClick={() => act.mutate({ kind: 'auto' })} loading={act.isPending}><Wand2 /> Auto-match</Button>
            <Button onClick={() => setRecOpen(true)}><CheckCircle2 /> Reconcile</Button>
          </div>
          {picked && (
            <div className="mb-3 flex flex-wrap items-center gap-2 rounded-lg border border-primary bg-primary/5 px-3 py-2 text-sm">
              <span>Statement {picked.date} · {picked.description} · <b>{signed(picked.amount)}</b> — tick book lines adding up to it ({signed(pickedSum)} picked).</span>
              <Button size="sm" className="ml-auto" disabled={Math.abs(pickedSum - picked.amount) > 0.004} onClick={() => act.mutate({ kind: 'match' })}><Link2 /> Match</Button>
              <Button size="sm" variant="outline" onClick={() => setPostLine(picked.id)}>Post as new entry…</Button>
              <Button size="sm" variant="ghost" onClick={() => { setPick(null); setBookPick([]) }}>Cancel</Button>
            </div>
          )}
          <div className="grid gap-4 lg:grid-cols-2">
            <section>
              <h3 className="mb-2 text-sm font-semibold">Statement ({data.statement.filter((s) => !s.matched).length} unmatched)</h3>
              <Table>
                <TBody>
                  {data.statement.length === 0 && <EmptyRow colSpan={3}>Paste a statement to start.</EmptyRow>}
                  {data.statement.map((s) => (
                    <TR key={s.id} className={cn(s.matched ? 'opacity-60' : 'cursor-pointer', pick === s.id && 'bg-primary/10')} onClick={() => !s.matched && (setPick(s.id), setBookPick([]))}>
                      <TD className="whitespace-nowrap text-xs">{s.date}</TD><TD className="text-sm">{s.description}{s.reference && <div className="text-xs text-muted-foreground">{s.reference}</div>}</TD>
                      <TD className="whitespace-nowrap text-right tabular-nums">{signed(s.amount)}{s.matched && <Button size="sm" variant="ghost" className="ml-1 h-6 px-1" title="Unmatch" onClick={(e) => { e.stopPropagation(); act.mutate({ kind: 'unmatch', line: s.id }) }}><Unlink className="h-3.5 w-3.5" /></Button>}</TD>
                    </TR>
                  ))}
                </TBody>
              </Table>
            </section>
            <section>
              <h3 className="mb-2 text-sm font-semibold">Books ({data.book.filter((b) => !b.bankLineId).length} not on the statement yet)</h3>
              <Table>
                <TBody>
                  {data.book.length === 0 && <EmptyRow colSpan={3}>Nothing in the books.</EmptyRow>}
                  {data.book.map((b) => (
                    <TR key={b.id} className={cn(b.bankLineId && 'opacity-60')}>
                      <TD className="w-8">{!b.bankLineId && pick && <input type="checkbox" className="h-4 w-4" checked={bookPick.includes(b.id)} onChange={(e) => setBookPick(e.target.checked ? [...bookPick, b.id] : bookPick.filter((x) => x !== b.id))} />}</TD>
                      <TD className="text-sm"><span className="text-xs text-muted-foreground">{b.date} · {b.number}</span><div>{b.description}</div></TD>
                      <TD className="whitespace-nowrap text-right tabular-nums">{signed(b.amount)}</TD>
                    </TR>
                  ))}
                </TBody>
              </Table>
            </section>
          </div>
          {(recs.data ?? []).length > 0 && (
            <>
              <h3 className="mb-2 mt-6 text-sm font-semibold">Reconciliations</h3>
              <Table>
                <THead><TR><TH>Statement date</TH><TH className="text-right">Statement</TH><TH className="text-right">Books</TH><TH className="text-right">Unpresented payments</TH><TH className="text-right">Uncredited receipts</TH><TH>By</TH></TR></THead>
                <TBody>{recs.data!.map((r) => <TR key={r.id}><TD>{r.statementDate}</TD><TD className="text-right tabular-nums">{signed(r.statementBalance)}</TD><TD className="text-right tabular-nums">{signed(r.bookBalance)}</TD><TD className="text-right tabular-nums">{formatMoney(r.unpresentedPayments)}</TD><TD className="text-right tabular-nums">{formatMoney(r.uncreditedReceipts)}</TD><TD className="text-sm">{r.completedByName} · {formatDateTime(r.completedAt)}</TD></TR>)}</TBody>
              </Table>
            </>
          )}
        </>
      )}
      {importOpen && <ImportDialog accountId={id} onClose={() => setImportOpen(false)} onDone={() => { setImportOpen(false); refresh() }} />}
      {postLine && <PostLineDialog accountId={id} lineId={postLine} onClose={() => setPostLine(null)} onDone={() => { setPostLine(null); refresh() }} />}
      {recOpen && <ReconcileDialog accountId={id} onClose={() => setRecOpen(false)} onDone={() => { setRecOpen(false); refresh() }} />}
    </>
  )
}

function ImportDialog({ accountId, onClose, onDone }: { accountId: string; onClose: () => void; onDone: () => void }) {
  const [text, setText] = useState('')
  const lines = useMemo(() => parseStatement(text), [text])
  const save = useMutation({
    mutationFn: () => post<{ added: number }>(`/api/accounting/bank/${accountId}/statement`, { lines }),
    onSuccess: (r) => { toast.success(`${r.added} new line${r.added === 1 ? '' : 's'} (lines already imported are skipped)`); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Paste statement" className="max-w-2xl">
        <p className="text-sm text-muted-foreground">Copy the rows from the bank's Excel or CSV statement. Columns: date, description, reference, amount (− for money out) — or date, description, reference, money out, money in. Dates as dd/mm/yyyy or yyyy-mm-dd.</p>
        <Textarea rows={8} className="font-mono text-xs" value={text} onChange={(e) => setText(e.target.value)} placeholder={'01/12/2026,TRF TO ECG,GCB-TRF-1,-600.00\n02/12/2026,MOMO SETTLEMENT,MTN-8812,2450.00'} />
        <p className="text-sm">{lines.length} line{lines.length === 1 ? '' : 's'} read · in {formatMoney(lines.filter((l) => l.amount > 0).reduce((s, l) => s + l.amount, 0))} · out {formatMoney(-lines.filter((l) => l.amount < 0).reduce((s, l) => s + l.amount, 0))}</p>
        <DialogFooter><Button disabled={lines.length === 0} loading={save.isPending} onClick={() => save.mutate()}>Import</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

function PostLineDialog({ accountId, lineId, onClose, onDone }: { accountId: string; lineId: string; onClose: () => void; onDone: () => void }) {
  const [counter, setCounter] = useState(''); const [desc, setDesc] = useState('')
  const save = useMutation({
    mutationFn: () => post(`/api/accounting/bank/${accountId}/lines/${lineId}/post`, { counterAccountId: counter, description: desc || null }),
    onSuccess: () => { toast.success('Posted and matched'); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Post statement line">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <p className="text-sm text-muted-foreground">For items only the bank knows about: charges, interest, SMS fees, MoMo fees.</p>
          <Field label="Other account"><AccountSelect value={counter} onChange={setCounter} required /></Field>
          <Field label="Description"><Input value={desc} onChange={(e) => setDesc(e.target.value)} placeholder="Bank charges" /></Field>
          <DialogFooter><Button type="submit" disabled={!counter} loading={save.isPending}>Post</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function ReconcileDialog({ accountId, onClose, onDone }: { accountId: string; onClose: () => void; onDone: () => void }) {
  const [date, setDate] = useState(todayIso()); const [balance, setBalance] = useState('')
  const save = useMutation({
    mutationFn: () => post<Reconciliation>(`/api/accounting/bank/${accountId}/reconcile`, { statementDate: date, statementBalance: Number(balance) }),
    onSuccess: () => { toast.success('Reconciled'); onDone() },
    onError: (e) => toast.error(e.message, { duration: 12_000 }),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Reconcile">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <p className="text-sm text-muted-foreground">All statement lines up to this date must be matched. Books minus receipts the bank has not shown, plus payments not yet through, must equal the closing balance on the statement.</p>
          <div className="grid grid-cols-2 gap-3">
            <Field label="Statement date"><Input type="date" value={date} onChange={(e) => setDate(e.target.value)} required /></Field>
            <Field label="Closing balance on statement"><Input type="number" step="0.01" value={balance} onChange={(e) => setBalance(e.target.value)} required /></Field>
          </div>
          <DialogFooter><Button type="submit" loading={save.isPending}>Reconcile</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
