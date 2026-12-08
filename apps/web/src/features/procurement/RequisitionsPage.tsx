import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, FileQuestion, ShoppingBag } from 'lucide-react'
import { get, post } from '@/lib/api'
import { formatDateTime, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { BudgetNote, DepartmentSelect, LineEditor, LocationSelect, StatusBadge, blankLine, money, qty, useMe, type EditLine } from './shared'
import { OrderEditor } from './OrdersPage'
import type { Requisition, RequisitionStatus, Rfq } from './types'

export function RequisitionsPage() {
  const has = useSession((s) => s.has)
  const [status, setStatus] = useState<RequisitionStatus | ''>('')
  const [mine, setMine] = useState(false)
  const list = useQuery({ queryKey: ['proc-reqs', status, mine], queryFn: () => get<Requisition[]>('/api/procurement/requisitions', { status: status || undefined, mine: mine || undefined }) })
  const [edit, setEdit] = useState<Requisition | 'new' | null>(null)
  const [open, setOpen] = useState<string | null>(null)
  return (
    <>
      <PageHeader title="Requisitions" description="Departments ask for what they need; someone other than the requester approves it against the department budget, then it is quoted or ordered."
        actions={has('procurement.requisition.create') && <Button onClick={() => setEdit('new')}><Plus /> Requisition</Button>} />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <Select className="h-9 w-44" value={status} onChange={(e) => setStatus(e.target.value as RequisitionStatus | '')}>
          <option value="">All statuses</option>{['Draft', 'Submitted', 'Approved', 'Ordered', 'Rejected', 'Cancelled'].map((s) => <option key={s} value={s}>{s === 'Submitted' ? 'Awaiting approval' : s}</option>)}
        </Select>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={mine} onChange={(e) => setMine(e.target.checked)} /> Mine only</label>
      </div>
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Requisition</TH><TH>Department</TH><TH>For</TH><TH>Requested by</TH><TH className="text-right">Estimate</TH><TH>Status</TH></TR></THead>
            <TBody>
              {list.data!.length === 0 && <EmptyRow colSpan={6}>No requisitions.</EmptyRow>}
              {list.data!.map((r) => (
                <TR key={r.id} className="cursor-pointer" onClick={() => setOpen(r.id)}>
                  <TD className="whitespace-nowrap font-mono text-xs">{r.number}<div className="font-sans text-muted-foreground">{formatDateTime(r.createdAt)}</div></TD>
                  <TD>{r.department}</TD><TD className="text-sm">{r.purpose}<div className="text-xs text-muted-foreground">{r.lines.length} line{r.lines.length === 1 ? '' : 's'}{r.neededBy && ` · needed by ${r.neededBy}`}</div></TD>
                  <TD className="text-sm">{r.requestedByName}</TD>
                  <TD className="text-right tabular-nums">{money(r.estimatedTotal)}</TD>
                  <TD><StatusBadge status={r.status} /></TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      {edit && <RequisitionEditor req={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onSaved={(r) => { setEdit(null); setOpen(r.id) }} />}
      {open && <RequisitionDetail id={open} onClose={() => setOpen(null)} onEdit={(r) => { setOpen(null); setEdit(r) }} />}
    </>
  )
}

function RequisitionEditor({ req, onClose, onSaved }: { req: Requisition | null; onClose: () => void; onSaved: (r: Requisition) => void }) {
  const qc = useQueryClient()
  const [id] = useState(() => req?.id ?? uuid())
  const [dept, setDept] = useState(req?.department ?? ''); const [purpose, setPurpose] = useState(req?.purpose ?? '')
  const [neededBy, setNeededBy] = useState(req?.neededBy ?? ''); const [loc, setLoc] = useState(req?.deliverToLocationId ?? '')
  const [lines, setLines] = useState<EditLine[]>(req ? req.lines.map((l) => ({ ...blankLine(), itemId: l.itemId ?? '', description: l.itemId ? '' : l.description, unit: l.unit, qty: String(l.qty), price: String(l.estimatedUnitCost), accountId: l.accountId ?? '' })) : [blankLine()])
  const total = lines.reduce((s, l) => s + (Number(l.qty) || 0) * (Number(l.price) || 0), 0)
  const save = useMutation({
    mutationFn: (submit: boolean) => post<Requisition>('/api/procurement/requisitions', {
      id, department: dept, purpose, neededBy: neededBy || null, deliverToLocationId: loc || null,
      lines: lines.map((l) => ({ itemId: l.itemId || null, description: l.description, unit: l.unit || null, qty: Number(l.qty), estimatedUnitCost: Number(l.price) || 0, accountId: l.itemId ? null : l.accountId || null })),
    }).then((r) => (submit ? post<Requisition>(`/api/procurement/requisitions/${r.id}/submit`) : r)),
    onSuccess: (r) => { toast.success(`${r.number} ${r.status === 'Submitted' ? 'sent for approval' : 'saved'}`); qc.invalidateQueries({ queryKey: ['proc-reqs'] }); qc.invalidateQueries({ queryKey: ['proc-dash'] }); onSaved(r) },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={req ? `Edit ${req.number}` : 'New requisition'} className="max-w-3xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(true) }}>
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Department"><DepartmentSelect value={dept} onChange={setDept} /></Field>
            <Field label="Needed by"><Input type="date" value={neededBy} onChange={(e) => setNeededBy(e.target.value)} /></Field>
            <Field label="Deliver to"><LocationSelect value={loc} onChange={setLoc} /></Field>
          </div>
          <Field label="What it is for"><Textarea rows={2} value={purpose} onChange={(e) => setPurpose(e.target.value)} required placeholder="Weekend banquet for 120 guests" /></Field>
          <LineEditor lines={lines} setLines={setLines} priceLabel="Est. cost" />
          <div className="text-right text-sm">Estimated total <span className="font-semibold tabular-nums">{money(total)}</span></div>
          <DialogFooter>
            <Button type="button" variant="outline" loading={save.isPending} disabled={!dept} onClick={() => save.mutate(false)}>Save draft</Button>
            <Button type="submit" loading={save.isPending} disabled={!dept || lines.length === 0}>Send for approval</Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function RequisitionDetail({ id, onClose, onEdit }: { id: string; onClose: () => void; onEdit: (r: Requisition) => void }) {
  const qc = useQueryClient(); const nav = useNavigate()
  const has = useSession((s) => s.has); const me = useMe()
  const q = useQuery({ queryKey: ['proc-req', id], queryFn: () => get<Requisition>(`/api/procurement/requisitions/${id}`) })
  const [order, setOrder] = useState(false)
  const done = (msg: string) => { toast.success(msg); qc.invalidateQueries({ queryKey: ['proc-reqs'] }); qc.invalidateQueries({ queryKey: ['proc-req', id] }); qc.invalidateQueries({ queryKey: ['proc-dash'] }) }
  const act = useMutation({
    mutationFn: ({ path, body }: { path: string; body?: unknown }) => post<Requisition>(`/api/procurement/requisitions/${id}/${path}`, body),
    onSuccess: (r) => done(`${r.number}: ${r.status === 'Submitted' ? 'awaiting approval' : r.status.toLowerCase()}`),
    onError: (e) => toast.error(e.message),
  })
  const rfq = useMutation({
    mutationFn: () => post<Rfq>('/api/procurement/rfqs', { id: uuid(), requisitionId: id, title: null, department: null, closesOn: null, deliverToLocationId: null, lines: null }),
    onSuccess: (r) => { done(`${r.number} opened — enter the suppliers' quotes`); nav('/procurement/quotations') },
    onError: (e) => toast.error(e.message),
  })
  const r = q.data
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={r ? `${r.number} · ${r.department}` : 'Requisition'} className="max-w-3xl">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : r && (
          <div className="space-y-3">
            <div className="flex flex-wrap items-center gap-2 text-sm"><StatusBadge status={r.status} /><span>{r.purpose}</span></div>
            <div className="text-xs text-muted-foreground">Requested by {r.requestedByName}{r.neededBy && ` · needed by ${r.neededBy}`}{r.decidedByName && ` · ${r.status === 'Rejected' ? 'rejected' : 'decided'} by ${r.decidedByName}`}{r.decisionNote && ` — ${r.decisionNote}`}</div>
            <Table>
              <THead><TR><TH>Item</TH><TH className="text-right">Qty</TH><TH className="text-right">Est. cost</TH><TH className="text-right">Total</TH></TR></THead>
              <TBody>{r.lines.map((l) => <TR key={l.id}><TD>{l.description}</TD><TD className="text-right tabular-nums">{qty(l.qty)} {l.unit}</TD><TD className="text-right tabular-nums">{money(l.estimatedUnitCost)}</TD><TD className="text-right tabular-nums">{money(l.lineTotal)}</TD></TR>)}
                <TR><TD colSpan={3} className="text-right font-medium">Estimate</TD><TD className="text-right font-semibold tabular-nums">{money(r.estimatedTotal)}</TD></TR></TBody>
            </Table>
            <BudgetNote b={r.budget} />
            {(r.rfqs.length > 0 || r.orders.length > 0) && <div className="text-sm text-muted-foreground">{r.rfqs.map((x) => `${x.number} (${x.status})`).concat(r.orders.map((x) => `${x.number} (${x.status})`)).join(' · ')}</div>}
            <DialogFooter>
              {(r.status === 'Draft' || r.status === 'Rejected') && r.requestedBy === me && <Button variant="outline" onClick={() => onEdit(r)}>Edit</Button>}
              {r.status === 'Draft' && <Button onClick={() => act.mutate({ path: 'submit' })} loading={act.isPending}>Send for approval</Button>}
              {r.status === 'Submitted' && has('procurement.requisition.approve') && r.requestedBy !== me && <>
                <Button variant="outline" onClick={() => { const n = prompt('Why is it rejected?'); if (n?.trim()) act.mutate({ path: 'decide', body: { approve: false, note: n.trim() } }) }}>Reject</Button>
                <Button onClick={() => act.mutate({ path: 'decide', body: { approve: true, note: null } })} loading={act.isPending}>Approve</Button>
              </>}
              {r.status === 'Approved' && has('procurement.po.create') && <>
                <Button variant="outline" onClick={() => rfq.mutate()} loading={rfq.isPending}><FileQuestion /> Ask for quotes</Button>
                <Button onClick={() => setOrder(true)}><ShoppingBag /> Order directly</Button>
              </>}
              {['Draft', 'Submitted', 'Approved', 'Rejected'].includes(r.status) && <Button variant="ghost" onClick={() => { const n = prompt('Why cancel it?'); if (n?.trim()) act.mutate({ path: 'cancel', body: { reason: n.trim() } }) }}>Cancel requisition</Button>}
            </DialogFooter>
          </div>
        )}
        {order && r && <OrderEditor fromRequisition={r} onClose={() => setOrder(false)} onSaved={() => { setOrder(false); done('Draft order created'); nav('/procurement/orders') }} />}
      </DialogContent>
    </Dialog>
  )
}
