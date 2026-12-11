import { useEffect, useMemo, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Pencil, Lock, Unlock } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { cn, formatDateTime } from '@/lib/utils'
import type { ReportTable } from '@/lib/export'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { ExportButtons } from '@/features/reports/shared'
import { AccountSelect, money, monthStart, signed, todayIso, useAccounts } from './shared'
import type { Account, AccountSubType, AccountType, Ledger, Mapping, Period, TrialBalance } from './types'
import { SOURCE_LABEL, TYPE_ORDER } from './types'

// ================= chart of accounts =================

type AccForm = { code: string; name: string; type: AccountType; subType: AccountSubType; parentId: string; isGroup: boolean; isActive: boolean; description: string }
const SUBTYPES: AccountSubType[] = ['None', 'Cash', 'Bank', 'MobileMoney', 'PettyCash', 'Receivable', 'Payable', 'Tax', 'Inventory', 'CostOfSales']

export function ChartPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('accounting.chart.manage'))
  const accounts = useAccounts()
  const [edit, setEdit] = useState<{ id?: string; form: AccForm } | null>(null)
  const [showInactive, setShowInactive] = useState(false)
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: AccForm }) => {
      const body = { ...form, parentId: form.parentId || null, description: form.description || null }
      return id ? put(`/api/accounting/accounts/${id}`, body) : post('/api/accounting/accounts', body)
    },
    onSuccess: () => { toast.success('Account saved'); qc.invalidateQueries({ queryKey: ['acc-accounts'] }); setEdit(null) },
    onError: (e) => toast.error(e.message),
  })
  if (accounts.isLoading) return <Loading />
  if (accounts.error) return <ErrorBox error={accounts.error} />
  const all = accounts.data!
  const depth = (a: Account): number => (a.parentId ? 1 + depth(all.find((p) => p.id === a.parentId) ?? a) : 0)
  const f = <K extends keyof AccForm>(k: K, v: AccForm[K]) => edit && setEdit({ ...edit, form: { ...edit.form, [k]: v } })
  return (
    <>
      <PageHeader title="Chart of accounts" description="Balances include every posted journal. Headings group accounts; post to the accounts under them."
        actions={<div className="flex items-center gap-3"><label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} />Inactive</label>
          {can && <Button onClick={() => setEdit({ form: { code: '', name: '', type: 'Expense', subType: 'None', parentId: all.find((a) => a.isGroup && a.type === 'Expense' && a.code.startsWith('6'))?.id ?? '', isGroup: false, isActive: true, description: '' } })}><Plus /> Account</Button>}</div>} />
      {TYPE_ORDER.map((t) => {
        const rows = all.filter((a) => a.type === t && (showInactive || a.isActive))
        if (rows.length === 0) return null
        return (
          <section key={t} className="mb-5">
            <h3 className="mb-2 text-xs font-semibold uppercase tracking-wide text-muted-foreground">{t === 'Asset' ? 'Assets' : t === 'Liability' ? 'Liabilities' : t === 'Equity' ? 'Equity' : t === 'Revenue' ? 'Revenue' : 'Expenses'}</h3>
            <Table>
              <TBody>
                {rows.map((a) => (
                  <TR key={a.id} className={cn(!a.isActive && 'opacity-50')}>
                    <TD className="w-24 font-mono text-xs">{a.code}</TD>
                    <TD className={cn(a.isGroup && 'font-semibold')} style={{ paddingLeft: `${0.75 + depth(a) * 1.25}rem` }}>
                      {a.isGroup ? a.name : <Link className="hover:underline" to={`../ledger?account=${a.id}`}>{a.name}</Link>}
                      {a.subType !== 'None' && <Badge variant="outline" className="ml-2 text-[10px]">{a.subType}</Badge>}
                    </TD>
                    <TD className={cn('text-right tabular-nums', a.isGroup && 'font-semibold')}>{a.balance ? signed(a.balance) : '—'}</TD>
                    <TD className="w-12 text-right">{can && <Button variant="ghost" size="sm" onClick={() => setEdit({ id: a.id, form: { code: a.code, name: a.name, type: a.type, subType: a.subType, parentId: a.parentId ?? '', isGroup: a.isGroup, isActive: a.isActive, description: a.description ?? '' } })}><Pencil /></Button>}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          </section>
        )
      })}
      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit account' : 'New account'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <div className="grid grid-cols-[8rem_1fr] gap-3">
                <Field label="Code"><Input placeholder="Automatic" value={edit.form.code} onChange={(e) => f('code', e.target.value)} maxLength={16} /></Field>
                <Field label="Name"><Input value={edit.form.name} onChange={(e) => f('name', e.target.value)} required maxLength={128} autoFocus /></Field>
              </div>
              <div className="grid grid-cols-2 gap-3">
                <Field label="Type"><Select value={edit.form.type} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, type: e.target.value as AccountType, parentId: '' } })}>{TYPE_ORDER.map((t) => <option key={t}>{t}</option>)}</Select></Field>
                <Field label="Kind" hint="Bank, MoMo and petty cash accounts appear in payments and reconciliation"><Select value={edit.form.subType} onChange={(e) => f('subType', e.target.value as AccountSubType)}>{SUBTYPES.map((s) => <option key={s}>{s}</option>)}</Select></Field>
              </div>
              <Field label="Under heading"><Select value={edit.form.parentId} onChange={(e) => f('parentId', e.target.value)}><option value="">(top level)</option>{all.filter((a) => a.isGroup && a.type === edit.form.type && a.id !== edit.id).map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</Select></Field>
              <Field label="Description"><Input value={edit.form.description} onChange={(e) => f('description', e.target.value)} maxLength={256} /></Field>
              <SwitchField label="Heading (groups other accounts, no postings)" checked={edit.form.isGroup} onCheckedChange={(v) => f('isGroup', v)} />
              <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => f('isActive', v)} />
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}

// ================= account ledger =================

export function LedgerPage() {
  const [params, setParams] = useSearchParams()
  const account = params.get('account') ?? ''; const from = params.get('from') ?? monthStart(); const to = params.get('to') ?? todayIso()
  const set = (k: string, v: string) => { const p = new URLSearchParams(params); if (v) p.set(k, v); else p.delete(k); setParams(p, { replace: true }) }
  const accounts = useAccounts()
  const q = useQuery({ queryKey: ['acc-ledger', account, from, to], enabled: !!account, queryFn: () => get<Ledger>(`/api/accounting/reports/ledger/${account}`, { from, to }) })
  const groupOptions = (accounts.data ?? []).filter((a) => a.isGroup)
  const table: ReportTable<Ledger['rows'][number]> | null = q.data ? {
    name: `${q.data.code} ${q.data.name}`, rows: q.data.rows, showTotals: true,
    columns: [
      { header: 'Date', kind: 'date', value: (r) => r.date }, { header: 'Journal', kind: 'text', value: (r) => r.number }, { header: 'Description', kind: 'text', value: (r) => [r.description, r.lineDescription, r.partyName].filter(Boolean).join(' · ') },
      { header: 'Debit', kind: 'money', value: (r) => r.debit, total: q.data.rows.reduce((s, r) => s + r.debit, 0) }, { header: 'Credit', kind: 'money', value: (r) => r.credit, total: q.data.rows.reduce((s, r) => s + r.credit, 0) },
      { header: 'Balance', kind: 'money', value: (r) => r.balance, total: q.data.closing },
    ],
  } : null
  return (
    <>
      <PageHeader title="Account ledger" description="Every posting to an account (or a heading and all accounts under it) with the running balance." />
      <div className="mb-4 flex flex-wrap items-end gap-2">
        <Field label="Account" className="min-w-[18rem] flex-1">
          <Select value={account} onChange={(e) => set('account', e.target.value)}>
            <option value="">Choose…</option>
            {TYPE_ORDER.map((t) => <optgroup key={t} label={t}>{(accounts.data ?? []).filter((a) => a.type === t).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}{a.isGroup ? ' (all)' : ''}</option>)}</optgroup>)}
          </Select>
        </Field>
        <Field label="From"><Input type="date" value={from} onChange={(e) => set('from', e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={to} onChange={(e) => set('to', e.target.value)} /></Field>
        {table && <ExportButtons meta={{ title: table.name, subtitle: `${from} to ${to}` }} tables={[table]} csv={table} />}
      </div>
      {!account ? <p className="text-sm text-muted-foreground">{groupOptions.length ? 'Choose an account, or a heading to see everything under it.' : ''}</p> : q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Date</TH><TH>Journal</TH><TH>Description</TH><TH className="text-right">Debit</TH><TH className="text-right">Credit</TH><TH className="text-right">Balance</TH></TR></THead>
            <TBody>
              <TR className="bg-secondary/40"><TD colSpan={5} className="font-medium">Opening balance</TD><TD className="text-right font-medium tabular-nums">{signed(q.data!.opening)}</TD></TR>
              {q.data!.rows.length === 0 && <EmptyRow colSpan={6}>No postings in this period.</EmptyRow>}
              {q.data!.rows.map((r, i) => (
                <TR key={i}>
                  <TD className="whitespace-nowrap">{r.date}</TD><TD className="whitespace-nowrap font-mono text-xs">{r.number}<div className="font-sans text-muted-foreground">{SOURCE_LABEL[r.source] ?? r.source}</div></TD>
                  <TD className="max-w-md text-sm">{r.description}{(r.lineDescription || r.partyName) && <div className="text-xs text-muted-foreground">{[r.lineDescription, r.partyName].filter(Boolean).join(' · ')}</div>}</TD>
                  <TD className="text-right tabular-nums">{money(r.debit)}</TD><TD className="text-right tabular-nums">{money(r.credit)}</TD><TD className="text-right tabular-nums">{signed(r.balance)}</TD>
                </TR>
              ))}
              <TR className="bg-secondary/40 font-semibold"><TD colSpan={5}>Closing balance</TD><TD className="text-right tabular-nums">{signed(q.data!.closing)}</TD></TR>
            </TBody>
          </Table>
        </div>
      )}
    </>
  )
}

// ================= trial balance =================

export function TrialBalancePage() {
  const [from, setFrom] = useState(''); const [to, setTo] = useState(todayIso())
  const q = useQuery({ queryKey: ['acc-tb', from, to], queryFn: () => get<TrialBalance>('/api/accounting/reports/trial-balance', { from: from || undefined, to }) })
  const table: ReportTable<TrialBalance['rows'][number]> | null = q.data ? {
    name: 'Trial balance', rows: q.data.rows, showTotals: true,
    columns: [{ header: 'Code', kind: 'text', value: (r) => r.code }, { header: 'Account', kind: 'text', value: (r) => r.name }, { header: 'Type', kind: 'text', value: (r) => r.type },
      { header: 'Debit', kind: 'money', value: (r) => r.debit, total: q.data.totalDebit }, { header: 'Credit', kind: 'money', value: (r) => r.credit, total: q.data.totalCredit }],
  } : null
  return (
    <>
      <PageHeader title="Trial balance" description="Balance-sheet accounts as at the end date; income and expenses for the period when a start date is given (earlier results shown under retained earnings)." />
      <div className="mb-4 flex flex-wrap items-end gap-2">
        <Field label="From (optional)"><Input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        {table && <ExportButtons meta={{ title: 'Trial balance', subtitle: `${from || 'Start'} to ${to}` }} tables={[table]} csv={table} />}
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Code</TH><TH>Account</TH><TH className="text-right">Debit</TH><TH className="text-right">Credit</TH></TR></THead>
            <TBody>
              {q.data!.rows.length === 0 && <EmptyRow colSpan={4}>Nothing posted yet.</EmptyRow>}
              {q.data!.rows.map((r) => <TR key={r.accountId + r.name}><TD className="font-mono text-xs">{r.code}</TD><TD><Link className="hover:underline" to={`../ledger?account=${r.accountId}&to=${to}${from ? `&from=${from}` : ''}`}>{r.name}</Link></TD><TD className="text-right tabular-nums">{money(r.debit)}</TD><TD className="text-right tabular-nums">{money(r.credit)}</TD></TR>)}
              <TR className="font-semibold"><TD colSpan={2}>Total {Math.abs(q.data!.totalDebit - q.data!.totalCredit) < 0.005 ? '· balanced' : '· OUT OF BALANCE'}</TD><TD className="text-right tabular-nums">{formatMoney(q.data!.totalDebit)}</TD><TD className="text-right tabular-nums">{formatMoney(q.data!.totalCredit)}</TD></TR>
            </TBody>
          </Table>
        </div>
      )}
    </>
  )
}

// ================= periods =================

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']

export function PeriodsPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('accounting.periods.manage'))
  const q = useQuery({ queryKey: ['acc-periods'], queryFn: () => get<Period[]>('/api/accounting/periods') })
  const lock = useMutation({
    mutationFn: ({ p, locked, note }: { p: Period; locked: boolean; note: string | null }) => put<Period>(`/api/accounting/periods/${p.year}/${p.month}`, { locked, note }),
    onSuccess: (p) => { toast.success(`${MONTHS[p.month - 1]} ${p.year} ${p.status === 'Locked' ? 'locked' : 'reopened'}`); qc.invalidateQueries({ queryKey: ['acc-periods'] }) },
    onError: (e) => toast.error(e.message),
  })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  return (
    <>
      <PageHeader title="Periods" description="Lock a month once it is closed: nothing can be posted into it by hand. Automatic journals dated in a locked month land on the first day of the next open month." />
      <Table>
        <THead><TR><TH>Month</TH><TH className="text-right">Journals</TH><TH>Status</TH><TH>Note</TH><TH /></TR></THead>
        <TBody>
          {q.data!.map((p) => (
            <TR key={`${p.year}-${p.month}`}>
              <TD className="font-medium">{MONTHS[p.month - 1]} {p.year}</TD><TD className="text-right">{p.journals}</TD>
              <TD>{p.status === 'Locked' ? <Badge variant="secondary"><Lock className="mr-1 h-3 w-3" />Locked {p.lockedByName && `by ${p.lockedByName}`} {p.lockedAt && formatDateTime(p.lockedAt)}</Badge> : <Badge variant="success">Open</Badge>}</TD>
              <TD className="text-sm text-muted-foreground">{p.note}</TD>
              <TD className="text-right">{can && (p.status === 'Open'
                ? <Button size="sm" variant="outline" onClick={() => { if (confirm(`Lock ${MONTHS[p.month - 1]} ${p.year}?`)) lock.mutate({ p, locked: true, note: null }) }}><Lock /> Lock</Button>
                : <Button size="sm" variant="ghost" onClick={() => { const note = prompt('Why reopen this month?'); if (note?.trim()) lock.mutate({ p, locked: false, note: note.trim() }) }}><Unlock /> Reopen</Button>)}</TD>
            </TR>
          ))}
        </TBody>
      </Table>
    </>
  )
}

// ================= posting map =================

interface Category { id: string; name: string; isActive: boolean }

export function PostingMapPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('accounting.chart.manage'))
  const q = useQuery({ queryKey: ['acc-mappings'], queryFn: () => get<Mapping[]>('/api/accounting/mappings') })
  const cats = useQuery({ queryKey: ['categories'], queryFn: () => get<Category[]>('/api/catalogue/categories', { includeInactive: true }) })
  const taxes = useQuery({ queryKey: ['taxes'], queryFn: () => get<{ code: string; name: string; isActive: boolean }[]>('/api/taxes') })
  const [draft, setDraft] = useState<Record<string, string>>({})
  useEffect(() => { if (q.data) setDraft(Object.fromEntries(q.data.map((m) => [m.key, m.accountId ?? '']))) }, [q.data])
  const rows = useMemo(() => {
    const list = [...(q.data ?? [])]
    for (const t of taxes.data ?? []) if (!list.some((m) => m.key === `tax.${t.code}`)) list.push({ key: `tax.${t.code}`, label: t.name, group: 'Taxes' })
    for (const c of cats.data ?? []) if (!list.some((m) => m.key === `revenue.category.${c.id}`)) list.push({ key: `revenue.category.${c.id}`, label: c.name, group: 'Revenue' })
    return list.map((m) => m.key.startsWith('revenue.category.') ? { ...m, label: `${cats.data?.find((c) => `revenue.category.${c.id}` === m.key)?.name ?? 'Category'} sales (else outlet sales)` }
      : m.key.startsWith('tax.') && !['tax.default', 'tax.input'].includes(m.key) ? { ...m, label: `${taxes.data?.find((t) => `tax.${t.code}` === m.key)?.name ?? m.key.slice(4)} collected` } : m)
  }, [q.data, cats.data, taxes.data])
  const save = useMutation({
    mutationFn: () => put('/api/accounting/mappings', { mappings: Object.fromEntries(Object.entries(draft).filter(([k, v]) => (q.data?.find((m) => m.key === k)?.accountId ?? '') !== v).map(([k, v]) => [k, v || null])) }),
    onSuccess: () => { toast.success('Posting map saved; new journals use it'); qc.invalidateQueries({ queryKey: ['acc-mappings'] }) },
    onError: (e) => toast.error(e.message),
  })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const dirty = rows.some((m) => (m.accountId ?? '') !== (draft[m.key] ?? ''))
  const groups = [...new Set(rows.map((m) => m.group))]
  return (
    <>
      <PageHeader title="Posting map" description="Which account each automatic posting goes to. Anything without an account lands in suspense, marked [unmapped], until you map it."
        actions={can && <Button disabled={!dirty} loading={save.isPending} onClick={() => save.mutate()}>Save</Button>} />
      <div className="grid gap-5 lg:grid-cols-2">
        {groups.map((g) => (
          <section key={g} className="rounded-xl border bg-card p-3">
            <h3 className="mb-2 text-xs font-semibold uppercase tracking-wide text-muted-foreground">{g}</h3>
            <div className="space-y-2">
              {rows.filter((m) => m.group === g).map((m) => (
                <div key={m.key} className="grid grid-cols-[1fr_minmax(0,1.3fr)] items-center gap-2 text-sm">
                  <span className="min-w-0 truncate" title={m.key}>{m.label}</span>
                  {can ? <AccountSelect value={draft[m.key] ?? ''} onChange={(v) => setDraft({ ...draft, [m.key]: v })} placeholder={m.key.startsWith('revenue.category.') ? 'Use outlet sales' : m.key.startsWith('tax.') ? 'Use other taxes' : 'Not mapped'} className="h-9" />
                    : <span className="text-muted-foreground">{m.accountCode ? `${m.accountCode} ${m.accountName}` : '—'}</span>}
                </div>
              ))}
            </div>
          </section>
        ))}
      </div>
    </>
  )
}
