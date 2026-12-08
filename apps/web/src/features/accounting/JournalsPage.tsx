import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Trash2, RefreshCw, Search } from 'lucide-react'
import { del, get, post, put } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { cn, formatDateTime } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { AccountSelect, CostCentreSelect, money, todayIso } from './shared'
import type { Journal, JournalStatus, JournalSummary, Paged } from './types'
import { SOURCE_LABEL } from './types'

const STATUS_VARIANT: Record<JournalStatus, 'secondary' | 'success' | 'outline'> = { Draft: 'secondary', Posted: 'success', Reversed: 'outline' }

/** Every journal in the ledger — automatic ones from sales, the front office, stock and payables, and manual ones (draft → post → reverse). */
export function JournalsPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [source, setSource] = useState(''); const [status, setStatus] = useState<JournalStatus | ''>(''); const [search, setSearch] = useState('')
  const [from, setFrom] = useState(''); const [to, setTo] = useState(''); const [page, setPage] = useState(1)
  const q = useQuery({
    queryKey: ['acc-journals', source, status, search, from, to, page],
    queryFn: () => get<Paged<JournalSummary>>('/api/accounting/journals', { source: source || undefined, status: status || undefined, search: search || undefined, from: from || undefined, to: to || undefined, page, pageSize: 50 }),
  })
  const [openId, setOpenId] = useState<string | null>(null)
  const [editor, setEditor] = useState<Journal | 'new' | null>(null)
  const run = useMutation({
    mutationFn: () => post<{ journals: number; notes: string[] }>('/api/accounting/auto-post'),
    onSuccess: (r) => { toast.success(r.journals ? `${r.journals} automatic journal${r.journals === 1 ? '' : 's'} posted` : 'Automatic journals are up to date'); r.notes.filter((n) => n.includes('failed')).forEach((n) => toast.error(n)); qc.invalidateQueries({ queryKey: ['acc-journals'] }) },
    onError: (e) => toast.error(e.message),
  })
  return (
    <>
      <PageHeader title="Journals" description="Sales, refunds and drawer variances post as they happen; stock and night-audited days every ten minutes."
        actions={<div className="flex gap-2">
          {has('accounting.journal.post') && <Button variant="outline" onClick={() => run.mutate()} loading={run.isPending}><RefreshCw /> Post automatic journals now</Button>}
          {has('accounting.journal.post') && <Button onClick={() => setEditor('new')}><Plus /> Journal</Button>}
        </div>} />
      <div className="mb-3 flex flex-wrap items-end gap-2">
        <div className="relative min-w-[12rem] flex-1"><Search className="absolute left-3 top-3 h-4 w-4 text-muted-foreground" /><Input className="pl-9" placeholder="Number, description, reference" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} /></div>
        <Select className="w-44" value={source} onChange={(e) => { setSource(e.target.value); setPage(1) }}><option value="">All sources</option>{Object.entries(SOURCE_LABEL).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
        <Select className="w-32" value={status} onChange={(e) => { setStatus(e.target.value as JournalStatus | ''); setPage(1) }}><option value="">Any status</option><option>Draft</option><option>Posted</option><option>Reversed</option></Select>
        <Input type="date" className="w-40" value={from} onChange={(e) => setFrom(e.target.value)} /><Input type="date" className="w-40" value={to} onChange={(e) => setTo(e.target.value)} />
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <>
          <div className="overflow-x-auto">
            <Table>
              <THead><TR><TH>Date</TH><TH>Number</TH><TH>Source</TH><TH>Description</TH><TH>Status</TH><TH className="text-right">Amount</TH></TR></THead>
              <TBody>
                {q.data!.items.length === 0 && <EmptyRow colSpan={6}>No journals.</EmptyRow>}
                {q.data!.items.map((j) => (
                  <TR key={j.id} className="cursor-pointer" onClick={() => setOpenId(j.id)}>
                    <TD className="whitespace-nowrap">{j.date}</TD><TD className="font-mono text-xs">{j.number}</TD><TD className="text-sm">{SOURCE_LABEL[j.source] ?? j.source}</TD>
                    <TD className="max-w-md truncate">{j.description}{j.reference && <span className="text-muted-foreground"> · {j.reference}</span>}</TD>
                    <TD><Badge variant={STATUS_VARIANT[j.status]}>{j.status}</Badge></TD><TD className="text-right tabular-nums">{formatMoney(j.total)}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          </div>
          <div className="mt-3 flex items-center justify-between text-sm text-muted-foreground">
            <span>{q.data!.total} journal{q.data!.total === 1 ? '' : 's'}</span>
            <div className="flex gap-2"><Button size="sm" variant="outline" disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</Button><Button size="sm" variant="outline" disabled={page * 50 >= q.data!.total} onClick={() => setPage(page + 1)}>Next</Button></div>
          </div>
        </>
      )}
      {openId && <JournalDialog id={openId} onClose={() => setOpenId(null)} onEdit={(j) => { setOpenId(null); setEditor(j) }} onOpen={setOpenId} />}
      {editor && <JournalEditor journal={editor === 'new' ? null : editor} onClose={() => setEditor(null)} onSaved={(j) => { setEditor(null); setOpenId(j.id) }} />}
    </>
  )
}

function JournalDialog({ id, onClose, onEdit, onOpen }: { id: string; onClose: () => void; onEdit: (j: Journal) => void; onOpen: (id: string) => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const q = useQuery({ queryKey: ['acc-journal', id], queryFn: () => get<Journal>(`/api/accounting/journals/${id}`) })
  const [reason, setReason] = useState(''); const [reversing, setReversing] = useState(false)
  const refresh = () => { qc.invalidateQueries({ queryKey: ['acc-journals'] }); qc.invalidateQueries({ queryKey: ['acc-journal'] }); qc.invalidateQueries({ queryKey: ['acc-accounts'] }) }
  const act = useMutation({
    mutationFn: (what: 'post' | 'delete' | 'reverse') => what === 'delete' ? del(`/api/accounting/journals/${id}`) : post<Journal>(`/api/accounting/journals/${id}/${what}`, what === 'reverse' ? { date: null, reason } : undefined),
    onSuccess: (r, what) => { refresh(); toast.success(what === 'delete' ? 'Draft deleted' : what === 'post' ? 'Journal posted' : 'Reversal posted'); if (what === 'delete') onClose(); if (what === 'reverse' && r) onOpen((r as Journal).id); setReversing(false) },
    onError: (e) => toast.error(e.message),
  })
  const j = q.data
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={j ? `${j.number} · ${j.date}` : 'Journal'} className="max-w-3xl">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : j && (
          <div className="space-y-3">
            <div className="flex flex-wrap items-center gap-2 text-sm">
              <Badge variant={STATUS_VARIANT[j.status]}>{j.status}</Badge><span>{SOURCE_LABEL[j.source] ?? j.source}</span>
              <span className="text-muted-foreground">· by {j.createdByName ?? 'System'} {formatDateTime(j.createdAt)}</span>
              {j.originalDate && <Badge variant="warning">Moved from {j.originalDate} (locked month)</Badge>}
            </div>
            <div className="font-medium">{j.description}{j.reference && <span className="font-normal text-muted-foreground"> · {j.reference}</span>}</div>
            <div className="overflow-x-auto">
              <Table>
                <THead><TR><TH>Account</TH><TH>Detail</TH><TH className="text-right">Debit</TH><TH className="text-right">Credit</TH></TR></THead>
                <TBody>
                  {j.lines.map((l) => (
                    <TR key={l.id}>
                      <TD className="whitespace-nowrap"><span className="font-mono text-xs">{l.accountCode}</span> {l.accountName}</TD>
                      <TD className="text-sm text-muted-foreground">{[l.description, l.partyName].filter(Boolean).join(' · ')}{l.matched && ' · reconciled'}</TD>
                      <TD className="text-right tabular-nums">{money(l.debit)}</TD><TD className="text-right tabular-nums">{money(l.credit)}</TD>
                    </TR>
                  ))}
                  <TR className="font-semibold"><TD colSpan={2}>Total</TD><TD className="text-right tabular-nums">{formatMoney(j.lines.reduce((s, l) => s + l.debit, 0))}</TD><TD className="text-right tabular-nums">{formatMoney(j.lines.reduce((s, l) => s + l.credit, 0))}</TD></TR>
                </TBody>
              </Table>
            </div>
            {j.reversalOfId && <Button variant="link" className="h-auto p-0" onClick={() => onOpen(j.reversalOfId!)}>Open the journal it reverses</Button>}
            {j.reversedById && <Button variant="link" className="h-auto p-0" onClick={() => onOpen(j.reversedById!)}>Open its reversal</Button>}
            {reversing && (
              <form className="flex gap-2" onSubmit={(e) => { e.preventDefault(); if (reason.trim()) act.mutate('reverse') }}>
                <Input autoFocus placeholder="Why is it reversed?" value={reason} onChange={(e) => setReason(e.target.value)} />
                <Button type="submit" variant="destructive" disabled={!reason.trim()} loading={act.isPending}>Reverse</Button>
              </form>
            )}
            <DialogFooter>
              {j.status === 'Draft' && has('accounting.journal.post') && <><Button variant="ghost" onClick={() => { if (confirm('Delete this draft?')) act.mutate('delete') }}>Delete</Button><Button variant="outline" onClick={() => onEdit(j)}>Edit</Button></>}
              {j.status === 'Draft' && has('accounting.journal.approve') && <Button onClick={() => act.mutate('post')} loading={act.isPending}>Post</Button>}
              {j.status === 'Posted' && !j.reversalOfId && has('accounting.journal.approve') && !reversing && <Button variant="outline" onClick={() => setReversing(true)}>Reverse…</Button>}
            </DialogFooter>
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}

type Line = { key: number; accountId: string; debit: string; credit: string; description: string; costCentreId: string }

function JournalEditor({ journal, onClose, onSaved }: { journal: Journal | null; onClose: () => void; onSaved: (j: Journal) => void }) {
  const qc = useQueryClient()
  const [date, setDate] = useState(journal?.date ?? todayIso()); const [description, setDescription] = useState(journal?.description ?? ''); const [reference, setReference] = useState(journal?.reference ?? '')
  const [lines, setLines] = useState<Line[]>(() => journal ? journal.lines.map((l, i) => ({ key: i, accountId: l.accountId, debit: l.debit ? String(l.debit) : '', credit: l.credit ? String(l.credit) : '', description: l.description ?? '', costCentreId: l.costCentreId ?? '' }))
    : [0, 1].map((k) => ({ key: k, accountId: '', debit: '', credit: '', description: '', costCentreId: '' })))
  const dr = useMemo(() => lines.reduce((s, l) => s + (Number(l.debit) || 0), 0), [lines]); const cr = useMemo(() => lines.reduce((s, l) => s + (Number(l.credit) || 0), 0), [lines])
  const diff = Math.round((dr - cr) * 100) / 100
  const save = useMutation({
    mutationFn: () => {
      const body = { date, description, reference: reference || null, lines: lines.filter((l) => l.accountId && (Number(l.debit) || Number(l.credit))).map((l) => ({ accountId: l.accountId, debit: Number(l.debit) || 0, credit: Number(l.credit) || 0, description: l.description || null, costCentreId: l.costCentreId || null })) }
      return journal ? put<Journal>(`/api/accounting/journals/${journal.id}`, body) : post<Journal>('/api/accounting/journals', body)
    },
    onSuccess: (j) => { toast.success(`${j.number} saved as a draft`); qc.invalidateQueries({ queryKey: ['acc-journals'] }); qc.invalidateQueries({ queryKey: ['acc-journal'] }); onSaved(j) },
    onError: (e) => toast.error(e.message),
  })
  const set = (key: number, patch: Partial<Line>) => setLines(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)))
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={journal ? `Edit ${journal.number}` : 'New journal'} className="max-w-4xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-[10rem_1fr_12rem]">
            <Field label="Date"><Input type="date" value={date} onChange={(e) => setDate(e.target.value)} required /></Field>
            <Field label="Description"><Input value={description} onChange={(e) => setDescription(e.target.value)} required maxLength={256} placeholder="Accrual for December electricity" /></Field>
            <Field label="Reference"><Input value={reference} onChange={(e) => setReference(e.target.value)} maxLength={64} /></Field>
          </div>
          <div className="space-y-1.5">
            <div className="hidden grid-cols-[1fr_7rem_7rem_1fr_10rem_2.25rem] gap-2 text-xs font-medium text-muted-foreground md:grid"><span>Account</span><span className="text-right">Debit</span><span className="text-right">Credit</span><span>Line note</span><span>Cost centre</span><span /></div>
            {lines.map((l) => (
              <div key={l.key} className="grid grid-cols-2 gap-2 md:grid-cols-[1fr_7rem_7rem_1fr_10rem_2.25rem]">
                <AccountSelect className="col-span-2 md:col-span-1" value={l.accountId} onChange={(v) => set(l.key, { accountId: v })} />
                <Input type="number" step="0.01" min={0} className="text-right" placeholder="Debit" value={l.debit} onChange={(e) => set(l.key, { debit: e.target.value, credit: e.target.value ? '' : l.credit })} />
                <Input type="number" step="0.01" min={0} className="text-right" placeholder="Credit" value={l.credit} onChange={(e) => set(l.key, { credit: e.target.value, debit: e.target.value ? '' : l.debit })} />
                <Input className="col-span-2 md:col-span-1" placeholder="Note" value={l.description} onChange={(e) => set(l.key, { description: e.target.value })} />
                <CostCentreSelect className="col-span-2 md:col-span-1" all="—" value={l.costCentreId} onChange={(v) => set(l.key, { costCentreId: v })} />
                <Button type="button" variant="ghost" size="icon" className="hidden md:inline-flex" disabled={lines.length <= 2} onClick={() => setLines(lines.filter((x) => x.key !== l.key))}><Trash2 /></Button>
              </div>
            ))}
            <Button type="button" variant="outline" size="sm" onClick={() => setLines([...lines, { key: Math.max(...lines.map((x) => x.key)) + 1, accountId: '', debit: diff < 0 ? String(-diff) : '', credit: diff > 0 ? String(diff) : '', description: '', costCentreId: '' }])}><Plus /> Line</Button>
          </div>
          <DialogFooter className="items-center sm:justify-between">
            <span className={cn('text-sm tabular-nums', diff !== 0 ? 'font-medium text-destructive' : 'text-muted-foreground')}>Debits {formatMoney(dr)} · Credits {formatMoney(cr)}{diff !== 0 && ` · out by ${formatMoney(Math.abs(diff))}`}</span>
            <Button type="submit" disabled={diff !== 0 || dr === 0} loading={save.isPending}>Save draft</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
