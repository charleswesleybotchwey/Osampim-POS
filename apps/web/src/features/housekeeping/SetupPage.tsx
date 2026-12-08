import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Trash2 } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Card, CardContent, CardHeader, CardTitle, CardDescription } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import type { Checklist, HkTaskKind, LaundryPrice, LinenType, MinibarItem } from './types'
import { KIND_LABEL } from './types'

/** Checklists, minibar items, laundry price list and linen types. */
export function SetupPage() {
  return (
    <div className="space-y-6">
      <ChecklistsCard />
      <MinibarCard />
      <LaundryPricesCard />
      <LinenTypesCard />
    </div>
  )
}

function ChecklistsCard() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['hk-checklists'], queryFn: () => get<Checklist[]>('/api/housekeeping/checklists') })
  const [kind, setKind] = useState<HkTaskKind>('Departure')
  const [items, setItems] = useState<string[]>([])
  useEffect(() => { const c = q.data?.find((x) => x.kind === kind); if (c) setItems([...c.items, '']) }, [q.data, kind])
  const save = useMutation({
    mutationFn: () => put('/api/housekeeping/checklists', { kind, items: items.filter((i) => i.trim()) }),
    onSuccess: () => { toast.success(`${KIND_LABEL[kind]} checklist saved; new jobs use it`); qc.invalidateQueries({ queryKey: ['hk-checklists'] }) },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Card>
      <CardHeader><CardTitle>Checklists</CardTitle><CardDescription>Every step must be ticked before a room can be marked cleaned.</CardDescription></CardHeader>
      <CardContent className="space-y-3">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : <>
          <Select className="w-56" value={kind} onChange={(e) => setKind(e.target.value as HkTaskKind)}>{(Object.keys(KIND_LABEL) as HkTaskKind[]).map((k) => <option key={k} value={k}>{KIND_LABEL[k]}</option>)}</Select>
          <div className="space-y-1.5">
            {items.map((it, i) => (
              <div key={i} className="flex gap-2">
                <Input value={it} maxLength={128} placeholder={i === items.length - 1 ? 'Add a step…' : ''}
                  onChange={(e) => { const next = items.slice(); next[i] = e.target.value; if (i === items.length - 1 && e.target.value) next.push(''); setItems(next) }} />
                {i < items.length - 1 && <Button variant="ghost" size="icon" onClick={() => setItems(items.filter((_, j) => j !== i))}><Trash2 /></Button>}
              </div>
            ))}
          </div>
          <Button onClick={() => save.mutate()} loading={save.isPending}>Save checklist</Button>
        </>}
      </CardContent>
    </Card>
  )
}

/** A small editable price table: one generic card for minibar items, laundry prices and linen types. */
function CrudCard<T extends { id: string; name: string; isActive: boolean; sortOrder: number }, F>({ title, description, queryKey, url, permission, columns, toForm, blank, fields, toBody }: {
  title: string; description: string; queryKey: string; url: string; permission: string
  columns: { header: string; cell: (row: T) => React.ReactNode; right?: boolean }[]
  toForm: (row: T) => F; blank: () => F; fields: (form: F, set: (patch: Partial<F>) => void) => React.ReactNode; toBody: (form: F) => unknown
}) {
  const qc = useQueryClient()
  const can = useSession((s) => s.has(permission))
  const q = useQuery({ queryKey: [queryKey], queryFn: () => get<T[]>(url) })
  const [edit, setEdit] = useState<{ id?: string; form: F } | null>(null)
  const save = useMutation({
    mutationFn: () => (edit!.id ? put(`${url}/${edit!.id}`, toBody(edit!.form)) : post(url, toBody(edit!.form))),
    onSuccess: () => { toast.success('Saved'); qc.invalidateQueries({ queryKey: [queryKey] }); setEdit(null) },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Card>
      <CardHeader className="flex-row items-start justify-between space-y-0">
        <div><CardTitle>{title}</CardTitle><CardDescription>{description}</CardDescription></div>
        {can && <Button size="sm" onClick={() => setEdit({ form: blank() })}><Plus /> Add</Button>}
      </CardHeader>
      <CardContent>
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
          <Table>
            <THead><TR><TH>Name</TH>{columns.map((c) => <TH key={c.header} className={c.right ? 'text-right' : ''}>{c.header}</TH>)}<TH>Status</TH><TH /></TR></THead>
            <TBody>
              {q.data!.length === 0 && <EmptyRow colSpan={columns.length + 3}>Nothing yet.</EmptyRow>}
              {q.data!.map((r) => (
                <TR key={r.id}>
                  <TD className="font-medium">{r.name}</TD>
                  {columns.map((c) => <TD key={c.header} className={c.right ? 'text-right tabular-nums' : ''}>{c.cell(r)}</TD>)}
                  <TD>{r.isActive ? <Badge variant="success">Active</Badge> : <Badge variant="secondary">Off</Badge>}</TD>
                  <TD className="text-right">{can && <Button size="sm" variant="ghost" onClick={() => setEdit({ id: r.id, form: toForm(r) })}>Edit</Button>}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        )}
      </CardContent>
      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={`${edit.id ? 'Edit' : 'Add'} · ${title}`}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
              {fields(edit.form, (patch) => setEdit({ ...edit, form: { ...edit.form, ...patch } }))}
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </Card>
  )
}

const num = (v: string) => (v === '' ? null : Number(v))

function MinibarCard() {
  type F = { name: string; price: number; par: number; sortOrder: number; isActive: boolean }
  return <CrudCard<MinibarItem, F> title="Minibar items" description="Prices charged to the room (tax inclusive) and how many a full minibar holds." queryKey="minibar-items" url="/api/housekeeping/minibar/items" permission="housekeeping.assign"
    columns={[{ header: 'Price', cell: (r) => formatMoney(r.price), right: true }, { header: 'Par', cell: (r) => r.par, right: true }]}
    toForm={(r) => ({ name: r.name, price: r.price, par: r.par, sortOrder: r.sortOrder, isActive: r.isActive })} blank={() => ({ name: '', price: 0, par: 2, sortOrder: 0, isActive: true })} toBody={(f) => f}
    fields={(f, set) => <>
      <Field label="Name"><Input value={f.name} onChange={(e) => set({ name: e.target.value })} required autoFocus /></Field>
      <div className="grid grid-cols-3 gap-3">
        <Field label="Price (GH₵)"><Input type="number" step="0.01" min={0.01} value={f.price} onChange={(e) => set({ price: Number(e.target.value) })} required /></Field>
        <Field label="Par"><Input type="number" min={0} value={f.par} onChange={(e) => set({ par: Number(e.target.value) })} /></Field>
        <Field label="Order"><Input type="number" value={f.sortOrder} onChange={(e) => set({ sortOrder: Number(e.target.value) })} /></Field>
      </div>
      <SwitchField label="Active" checked={f.isActive} onCheckedChange={(v) => set({ isActive: v })} />
    </>} />
}

function LaundryPricesCard() {
  type F = { name: string; washPrice: string; dryCleanPrice: string; pressPrice: string; sortOrder: number; isActive: boolean }
  const m = (v?: number | null) => (v ? formatMoney(v) : '—')
  return <CrudCard<LaundryPrice, F> title="Laundry price list" description="Per piece. Leave a service empty when it is not offered for that garment." queryKey="laundry-prices" url="/api/laundry/prices" permission="laundry.manage"
    columns={[{ header: 'Wash & iron', cell: (r) => m(r.washPrice), right: true }, { header: 'Dry clean', cell: (r) => m(r.dryCleanPrice), right: true }, { header: 'Press', cell: (r) => m(r.pressPrice), right: true }]}
    toForm={(r) => ({ name: r.name, washPrice: r.washPrice?.toString() ?? '', dryCleanPrice: r.dryCleanPrice?.toString() ?? '', pressPrice: r.pressPrice?.toString() ?? '', sortOrder: r.sortOrder, isActive: r.isActive })}
    blank={() => ({ name: '', washPrice: '', dryCleanPrice: '', pressPrice: '', sortOrder: 0, isActive: true })}
    toBody={(f) => ({ name: f.name, washPrice: num(f.washPrice), dryCleanPrice: num(f.dryCleanPrice), pressPrice: num(f.pressPrice), sortOrder: f.sortOrder, isActive: f.isActive })}
    fields={(f, set) => <>
      <Field label="Garment"><Input value={f.name} onChange={(e) => set({ name: e.target.value })} required autoFocus /></Field>
      <div className="grid grid-cols-3 gap-3">
        <Field label="Wash & iron"><Input type="number" step="0.01" min={0} value={f.washPrice} onChange={(e) => set({ washPrice: e.target.value })} /></Field>
        <Field label="Dry clean"><Input type="number" step="0.01" min={0} value={f.dryCleanPrice} onChange={(e) => set({ dryCleanPrice: e.target.value })} /></Field>
        <Field label="Press only"><Input type="number" step="0.01" min={0} value={f.pressPrice} onChange={(e) => set({ pressPrice: e.target.value })} /></Field>
      </div>
      <SwitchField label="Active" checked={f.isActive} onCheckedChange={(v) => set({ isActive: v })} />
    </>} />
}

function LinenTypesCard() {
  type F = { name: string; parPerRoom: number; sortOrder: number; isActive: boolean }
  return <CrudCard<LinenType, F> title="Linen types" description="Pieces per room in use; the linen page compares stock with three sets per room." queryKey="linen-types" url="/api/laundry/linen/types" permission="laundry.manage"
    columns={[{ header: 'Par per room', cell: (r) => r.parPerRoom, right: true }]}
    toForm={(r) => ({ name: r.name, parPerRoom: r.parPerRoom, sortOrder: r.sortOrder, isActive: r.isActive })} blank={() => ({ name: '', parPerRoom: 2, sortOrder: 0, isActive: true })} toBody={(f) => f}
    fields={(f, set) => <>
      <Field label="Name"><Input value={f.name} onChange={(e) => set({ name: e.target.value })} required autoFocus placeholder="King sheet" /></Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Par per room"><Input type="number" step="0.5" min={0} value={f.parPerRoom} onChange={(e) => set({ parPerRoom: Number(e.target.value) })} /></Field>
        <Field label="Order"><Input type="number" value={f.sortOrder} onChange={(e) => set({ sortOrder: Number(e.target.value) })} /></Field>
      </div>
      <SwitchField label="Active" checked={f.isActive} onCheckedChange={(v) => set({ isActive: v })} />
    </>} />
}
