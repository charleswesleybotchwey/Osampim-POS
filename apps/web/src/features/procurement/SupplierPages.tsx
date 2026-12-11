import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Star, Ban, LineChart } from 'lucide-react'
import { get, post, put, del } from '@/lib/api'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { DepartmentSelect, money, useItems, useSuppliers } from './shared'
import type { Budget, PricePoint, SupplierProfile } from './types'
import { CustomFieldsPanel } from '@/features/automation/FieldsPage'

// ================= suppliers =================

export function SuppliersPage() {
  const has = useSession((s) => s.has)
  const suppliers = useSuppliers()
  const [edit, setEdit] = useState<SupplierProfile | 'new' | null>(null)
  const [history, setHistory] = useState<{ supplierId?: string; title: string } | null>(null)
  const [search, setSearch] = useState('')
  const list = (suppliers.data ?? []).filter((s) => !search || `${s.name} ${s.code} ${s.categories ?? ''}`.toLowerCase().includes(search.toLowerCase()))
  return (
    <>
      <PageHeader title="Suppliers" description="Who you buy from: contacts, terms, what they supply, rating and how they deliver. Blocked suppliers cannot receive new orders."
        actions={<>
          <Button variant="outline" onClick={() => setHistory({ title: 'Price history' })}><LineChart /> Price history</Button>
          {has('procurement.suppliers.manage') && <Button onClick={() => setEdit('new')}><Plus /> Supplier</Button>}
        </>} />
      <Input className="mb-3 h-9 w-64" placeholder="Search name, code or category" value={search} onChange={(e) => setSearch(e.target.value)} />
      {suppliers.isLoading ? <Loading /> : suppliers.error ? <ErrorBox error={suppliers.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Supplier</TH><TH>Supplies</TH><TH className="text-right">Orders</TH><TH className="text-right">Spend this year</TH><TH className="text-right">On time</TH><TH className="text-right">Lead time</TH><TH className="text-right">Returns</TH><TH className="text-right">Owed</TH></TR></THead>
            <TBody>
              {list.length === 0 && <EmptyRow colSpan={8}>No suppliers.</EmptyRow>}
              {list.map((s) => (
                <TR key={s.supplierId} className={cn('cursor-pointer', !s.isActive && 'opacity-60')} onClick={() => setEdit(s)}>
                  <TD><div className="flex items-center gap-1 font-medium">{s.name}{s.isPreferred && <Star className="h-3.5 w-3.5 fill-current text-warning" />}{s.isBlocked && <Badge variant="destructive"><Ban className="mr-1 h-3 w-3" />Blocked</Badge>}</div>
                    <div className="text-xs text-muted-foreground">{s.code}{s.phone && ` · ${s.phone}`}{s.rating > 0 && ` · ${'★'.repeat(s.rating)}${'☆'.repeat(5 - s.rating)}`}</div></TD>
                  <TD className="text-sm">{s.categories ?? '—'}</TD>
                  <TD className="text-right tabular-nums">{s.orders}</TD><TD className="text-right tabular-nums">{money(s.spendThisYear)}</TD>
                  <TD className={cn('text-right tabular-nums', s.onTimePercent !== null && s.onTimePercent < 80 && 'text-destructive')}>{s.onTimePercent === null ? '—' : `${s.onTimePercent}%`}</TD>
                  <TD className="text-right tabular-nums">{s.averageDeliveryDays === null ? '—' : `${s.averageDeliveryDays} d`}</TD>
                  <TD className="text-right tabular-nums">{s.returnRatePercent === null ? '—' : `${s.returnRatePercent}%`}</TD>
                  <TD className="text-right tabular-nums">{money(s.balance)}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      {edit && <SupplierDialog s={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onHistory={(s) => { setEdit(null); setHistory({ supplierId: s.supplierId, title: `Prices from ${s.name}` }) }} />}
      {history && <PriceHistoryDialog supplierId={history.supplierId} title={history.title} onClose={() => setHistory(null)} />}
    </>
  )
}

function SupplierDialog({ s, onClose, onHistory }: { s: SupplierProfile | null; onClose: () => void; onHistory: (s: SupplierProfile) => void }) {
  const qc = useQueryClient()
  const can = useSession((x) => x.has)('procurement.suppliers.manage')
  const [f, setF] = useState({ code: s?.code ?? '', name: s?.name ?? '', contactName: s?.contactName ?? '', phone: s?.phone ?? '', email: s?.email ?? '', paymentTermsDays: String(s?.paymentTermsDays ?? 30),
    isActive: s?.isActive ?? true, categories: s?.categories ?? '', leadTimeDays: String(s?.leadTimeDays ?? 0), rating: String(s?.rating ?? 0), isPreferred: s?.isPreferred ?? false,
    isBlocked: s?.isBlocked ?? false, blockReason: s?.blockReason ?? '', notes: s?.notes ?? '' })
  const set = (patch: Partial<typeof f>) => setF({ ...f, ...patch })
  const save = useMutation({
    mutationFn: async () => {
      const body = { code: f.code, name: f.name, tin: null, contactName: f.contactName || null, phone: f.phone || null, email: f.email || null, address: null, momoNumber: null, bankDetails: null,
        paymentTermsDays: Number(f.paymentTermsDays) || 0, isActive: f.isActive, notes: null }
      const saved = s ? await put<{ id: string }>(`/api/procurement/suppliers/${s.supplierId}`, body) : await post<{ id: string }>('/api/procurement/suppliers', body)
      return put<SupplierProfile>(`/api/procurement/suppliers/${saved.id}/profile`, { categories: f.categories || null, leadTimeDays: Number(f.leadTimeDays) || 0, rating: Number(f.rating) || 0,
        isPreferred: f.isPreferred, isBlocked: f.isBlocked, blockReason: f.isBlocked ? f.blockReason : null, notes: f.notes || null })
    },
    onSuccess: (p) => { toast.success(`${p.name} saved`); qc.invalidateQueries({ queryKey: ['proc-suppliers'] }); onClose() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={s ? s.name : 'New supplier'} className="max-w-2xl">
        <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <fieldset disabled={!can} className="space-y-3">
            <div className="grid gap-3 sm:grid-cols-3">
              <Field label="Code"><Input placeholder="Automatic" value={f.code} onChange={(e) => set({ code: e.target.value.toUpperCase() })} maxLength={16} /></Field>
              <Field label="Name" className="sm:col-span-2"><Input value={f.name} onChange={(e) => set({ name: e.target.value })} required /></Field>
              <Field label="Contact"><Input value={f.contactName} onChange={(e) => set({ contactName: e.target.value })} /></Field>
              <Field label="Phone"><Input value={f.phone} onChange={(e) => set({ phone: e.target.value })} /></Field>
              <Field label="Email"><Input type="email" value={f.email} onChange={(e) => set({ email: e.target.value })} /></Field>
              <Field label="Pays in (days)"><Input type="number" min={0} value={f.paymentTermsDays} onChange={(e) => set({ paymentTermsDays: e.target.value })} /></Field>
              <Field label="Lead time (days)"><Input type="number" min={0} value={f.leadTimeDays} onChange={(e) => set({ leadTimeDays: e.target.value })} /></Field>
              <Field label="Rating"><Select value={f.rating} onChange={(e) => set({ rating: e.target.value })}><option value="0">Not rated</option>{[1, 2, 3, 4, 5].map((r) => <option key={r} value={r}>{'★'.repeat(r)}</option>)}</Select></Field>
            </div>
            <Field label="Supplies"><Input value={f.categories} onChange={(e) => set({ categories: e.target.value })} placeholder="Dry goods, drinks, cleaning…" /></Field>
            <div className="flex flex-wrap gap-4 text-sm">
              <label className="flex items-center gap-2"><input type="checkbox" checked={f.isActive} onChange={(e) => set({ isActive: e.target.checked })} /> Active</label>
              <label className="flex items-center gap-2"><input type="checkbox" checked={f.isPreferred} onChange={(e) => set({ isPreferred: e.target.checked })} /> Preferred</label>
              <label className="flex items-center gap-2"><input type="checkbox" checked={f.isBlocked} onChange={(e) => set({ isBlocked: e.target.checked })} /> Blocked</label>
            </div>
            {f.isBlocked && <Field label="Why blocked"><Input value={f.blockReason} onChange={(e) => set({ blockReason: e.target.value })} required /></Field>}
            <Field label="Notes"><Textarea rows={2} value={f.notes} onChange={(e) => set({ notes: e.target.value })} /></Field>
          </fieldset>
          {s && <CustomFieldsPanel entity="supplier" recordId={s.supplierId} />}
          <DialogFooter>
            {s && <Button type="button" variant="outline" onClick={() => onHistory(s)}><LineChart /> Prices</Button>}
            {can && <Button type="submit" loading={save.isPending}>Save</Button>}
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function PriceHistoryDialog({ supplierId, title, onClose }: { supplierId?: string; title: string; onClose: () => void }) {
  const items = useItems()
  const [itemId, setItemId] = useState(''); const [search, setSearch] = useState('')
  const enabled = !!(supplierId || itemId || search.trim().length >= 2)
  const q = useQuery({ queryKey: ['proc-prices', supplierId, itemId, search], enabled,
    queryFn: () => get<PricePoint[]>('/api/procurement/price-history', { supplierId, itemId: itemId || undefined, search: search.trim() || undefined }) })
  const rows = q.data ?? []
  const orders = rows.filter((r) => r.source !== 'Quote').map((r) => r.unitPrice)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={title} className="max-w-3xl">
        <div className="flex flex-wrap gap-2">
          <Select className="h-9 w-64" value={itemId} onChange={(e) => setItemId(e.target.value)}><option value="">Any item</option>{(items.data ?? []).map((i) => <option key={i.id} value={i.id}>{i.name}</option>)}</Select>
          <Input className="h-9 w-56" placeholder="…or search a description" value={search} onChange={(e) => setSearch(e.target.value)} />
        </div>
        {!enabled ? <p className="text-sm text-muted-foreground">Choose an item or type a description.</p> : q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
          <>
            {orders.length > 1 && <p className="text-sm text-muted-foreground">Paid between {money(Math.min(...orders))} and {money(Math.max(...orders))}; latest {money(orders[0])}.</p>}
            <div className="max-h-[55dvh] overflow-y-auto">
              <Table>
                <THead><TR><TH>Date</TH><TH>From</TH><TH>Item</TH><TH>Source</TH><TH className="text-right">Unit price</TH></TR></THead>
                <TBody>
                  {rows.length === 0 && <EmptyRow colSpan={5}>No prices yet.</EmptyRow>}
                  {rows.map((r, i) => (
                    <TR key={i}><TD className="whitespace-nowrap">{r.date}</TD><TD>{r.supplierName}</TD><TD>{r.description}<span className="text-xs text-muted-foreground"> / {r.unit}</span></TD>
                      <TD><Badge variant={r.source === 'Quote' ? 'outline' : r.source === 'Invoice' ? 'success' : 'secondary'}>{r.source}</Badge> <span className="font-mono text-xs">{r.documentNumber}</span></TD>
                      <TD className="text-right tabular-nums">{money(r.unitPrice)}</TD></TR>
                  ))}
                </TBody>
              </Table>
            </div>
          </>
        )}
      </DialogContent>
    </Dialog>
  )
}

// ================= budgets =================

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']

export function BudgetsPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [year, setYear] = useState(new Date().getFullYear())
  const q = useQuery({ queryKey: ['proc-budgets', year], queryFn: () => get<Budget[]>('/api/procurement/budgets', { year }) })
  const [edit, setEdit] = useState<Budget | 'new' | null>(null)
  const remove = useMutation({ mutationFn: (b: Budget) => del(`/api/procurement/budgets/${b.id}`), onSuccess: () => qc.invalidateQueries({ queryKey: ['proc-budgets'] }), onError: (e) => toast.error(e.message) })
  return (
    <>
      <PageHeader title="Budgets" description="Spending limits per department for a month or the whole year. Approved requisitions and open orders count as committed; matched invoices as spent (before recoverable tax)."
        actions={has('accounting.budgets.manage') && <Button onClick={() => setEdit('new')}><Plus /> Budget</Button>} />
      <Select className="mb-3 h-9 w-28" value={year} onChange={(e) => setYear(Number(e.target.value))}>{[-1, 0, 1].map((d) => <option key={d} value={new Date().getFullYear() + d}>{new Date().getFullYear() + d}</option>)}</Select>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>Department</TH><TH>Period</TH><TH className="text-right">Budget</TH><TH className="text-right">Committed</TH><TH className="text-right">Spent</TH><TH className="text-right">Left</TH><TH className="w-48">Used</TH><TH /></TR></THead>
          <TBody>
            {q.data!.length === 0 && <EmptyRow colSpan={8}>No budgets for {year}.</EmptyRow>}
            {q.data!.map((b) => (
              <TR key={b.id}>
                <TD className="font-medium">{b.department}{b.notes && <div className="text-xs font-normal text-muted-foreground">{b.notes}</div>}</TD>
                <TD>{b.month ? `${MONTHS[b.month - 1]} ${b.year}` : `All of ${b.year}`}</TD>
                <TD className="text-right tabular-nums">{money(b.amount)}</TD><TD className="text-right tabular-nums">{money(b.committed)}</TD><TD className="text-right tabular-nums">{money(b.spent)}</TD>
                <TD className={cn('text-right tabular-nums', b.over && 'font-medium text-destructive')}>{money(b.remaining)}</TD>
                <TD><div className="h-2 overflow-hidden rounded-full bg-muted"><div className={cn('h-full', b.over ? 'bg-destructive' : b.usedPercent > 80 ? 'bg-warning' : 'bg-success')} style={{ width: `${Math.min(100, b.usedPercent)}%` }} /></div>
                  <div className="text-xs text-muted-foreground">{b.usedPercent}%</div></TD>
                <TD className="whitespace-nowrap text-right">{has('accounting.budgets.manage') && <>
                  <Button size="sm" variant="ghost" onClick={() => setEdit(b)}>Edit</Button>
                  <Button size="sm" variant="ghost" onClick={() => confirm(`Delete the ${b.department} budget?`) && remove.mutate(b)}>Delete</Button></>}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {edit && <BudgetDialog b={edit === 'new' ? null : edit} year={year} onClose={() => setEdit(null)} onDone={() => { setEdit(null); qc.invalidateQueries({ queryKey: ['proc-budgets'] }) }} />}
    </>
  )
}

function BudgetDialog({ b, year, onClose, onDone }: { b: Budget | null; year: number; onClose: () => void; onDone: () => void }) {
  const [dept, setDept] = useState(b?.department ?? ''); const [y, setY] = useState(String(b?.year ?? year)); const [m, setM] = useState(b?.month ? String(b.month) : '')
  const [amount, setAmount] = useState(b ? String(b.amount) : ''); const [notes, setNotes] = useState(b?.notes ?? '')
  const save = useMutation({
    mutationFn: () => { const body = { department: dept, year: Number(y), month: m ? Number(m) : null, amount: Number(amount), notes: notes || null }; return b ? put(`/api/procurement/budgets/${b.id}`, body) : post('/api/procurement/budgets', body) },
    onSuccess: () => { toast.success('Budget saved'); onDone() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={b ? `${b.department} budget` : 'New budget'}>
        <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="Department"><DepartmentSelect value={dept} onChange={setDept} /></Field>
          <div className="grid grid-cols-3 gap-3">
            <Field label="Year"><Input type="number" value={y} onChange={(e) => setY(e.target.value)} required /></Field>
            <Field label="Month"><Select value={m} onChange={(e) => setM(e.target.value)}><option value="">Whole year</option>{MONTHS.map((x, i) => <option key={x} value={i + 1}>{x}</option>)}</Select></Field>
            <Field label="Amount"><Input type="number" step="0.01" min={0.01} value={amount} onChange={(e) => setAmount(e.target.value)} required /></Field>
          </div>
          <Field label="Notes"><Input value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending} disabled={!dept}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
