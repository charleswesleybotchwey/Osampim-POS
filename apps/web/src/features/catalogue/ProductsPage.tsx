import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Pencil, Search, X } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { PRICE_LEVELS, PRODUCT_KINDS, type Category, type ModifierGroup, type Price, type PriceLevel, type Product, type ProductKind } from './types'
import type { Outlet, Paged } from '@/features/settings/types'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { SwitchField } from '@/components/ui/switch'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { useSession } from '@/stores/session'
import { formatMoney } from '@/lib/money'
import { ImageField } from '@/features/online/shared'

type Form = {
  sku: string; name: string; shortName: string; kind: ProductKind; categoryId: string; description: string; station: string; imageUrl: string | null
  trackStock: boolean; taxExempt: boolean; isActive: boolean; isSoldOut: boolean; sortOrder: number
  barcodes: string[]; outletIds: string[]; prices: Price[]; modifierGroupIds: string[]
}

export function ProductsPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('catalogue.manage'))
  const [search, setSearch] = useState('')
  const [categoryId, setCategoryId] = useState('')
  const [includeInactive, setIncludeInactive] = useState(false)
  const products = useQuery({ queryKey: ['products', search, categoryId, includeInactive], queryFn: () => get<Paged<Product>>('/api/catalogue/products', { search, categoryId, includeInactive, pageSize: 500 }) })
  const categories = useQuery({ queryKey: ['categories'], queryFn: () => get<Category[]>('/api/catalogue/categories', { includeInactive: true }) })
  const groups = useQuery({ queryKey: ['modifier-groups'], queryFn: () => get<ModifierGroup[]>('/api/catalogue/modifier-groups') })
  const outlets = useQuery({ queryKey: ['outlets'], queryFn: () => get<Outlet[]>('/api/outlets') })
  const [edit, setEdit] = useState<{ id?: string; form: Form } | null>(null)
  const [barcode, setBarcode] = useState('')

  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: Form }) => {
      const body = { ...form, shortName: form.shortName || null, description: form.description || null, station: form.station || null, prices: form.prices.filter((p) => p.amount >= 0) }
      return id ? put(`/api/catalogue/products/${id}`, body) : post('/api/catalogue/products', body)
    },
    onSuccess: () => { toast.success('Product saved'); qc.invalidateQueries({ queryKey: ['products'] }); qc.invalidateQueries({ queryKey: ['categories'] }); qc.invalidateQueries({ queryKey: ['catalogue-snapshot'] }); setEdit(null) },
    onError: (e) => toast.error(e.message),
  })

  if (products.isLoading || categories.isLoading || groups.isLoading) return <Loading />
  if (products.error) return <ErrorBox error={products.error} />

  const blank: Form = { sku: '', name: '', shortName: '', kind: 'Menu', categoryId: categories.data?.[0]?.id ?? '', description: '', station: '', imageUrl: null, trackStock: false, taxExempt: false, isActive: true, isSoldOut: false, sortOrder: 0, barcodes: [], outletIds: [], prices: [{ level: 'Regular', outletId: null, amount: 0 }], modifierGroupIds: [] }
  const setForm = (patch: Partial<Form>) => edit && setEdit({ ...edit, form: { ...edit.form, ...patch } })
  const regular = (p: Product) => p.prices.find((x) => x.level === 'Regular' && !x.outletId)?.amount ?? 0
  const levelPrice = (level: PriceLevel) => edit?.form.prices.find((p) => p.level === level && !p.outletId)
  const setLevelPrice = (level: PriceLevel, amount: number | null) => {
    if (!edit) return
    const others = edit.form.prices.filter((p) => !(p.level === level && !p.outletId))
    setForm({ prices: amount === null ? others : [...others, { ...(levelPrice(level) ?? { level, outletId: null }), amount }] })
  }

  return (
    <>
      <PageHeader title="Products & menu" description="Everything that can be sold: menu items, drinks, retail goods and services." actions={can && <Button onClick={() => setEdit({ form: blank })}><Plus /> Product</Button>} />
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <div className="relative w-full sm:w-72">
          <Search className="absolute left-3 top-3 h-4 w-4 text-muted-foreground" />
          <Input className="pl-9" placeholder="Search name, SKU or barcode" value={search} onChange={(e) => setSearch(e.target.value)} />
        </div>
        <Select className="w-full sm:w-56" value={categoryId} onChange={(e) => setCategoryId(e.target.value)}>
          <option value="">All categories</option>
          {categories.data?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
        </Select>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={includeInactive} onChange={(e) => setIncludeInactive(e.target.checked)} /> Show inactive</label>
      </div>
      <Table>
        <THead><TR><TH>SKU</TH><TH>Name</TH><TH>Category</TH><TH>Kind</TH><TH className="text-right">Regular price</TH><TH>Stock</TH><TH>Status</TH><TH /></TR></THead>
        <TBody>
          {products.data?.items.map((p) => (
            <TR key={p.id}>
              <TD className="font-mono text-xs">{p.sku}</TD>
              <TD className="font-medium">{p.name}{p.modifierGroupIds.length > 0 && <span className="ml-2 text-xs text-muted-foreground">{p.modifierGroupIds.length} option group{p.modifierGroupIds.length > 1 ? 's' : ''}</span>}</TD>
              <TD>{p.categoryName}</TD>
              <TD>{p.kind}</TD>
              <TD className="text-right tabular-nums">{formatMoney(regular(p))}</TD>
              <TD>{p.trackStock ? 'Tracked' : '—'}</TD>
              <TD className="space-x-1">{p.isActive ? <Badge variant="success">Active</Badge> : <Badge variant="secondary">Inactive</Badge>}{p.isSoldOut && <Badge variant="warning">Sold out</Badge>}</TD>
              <TD className="text-right">{can && <Button variant="ghost" size="sm" onClick={() => setEdit({ id: p.id, form: { sku: p.sku, name: p.name, shortName: p.shortName ?? '', kind: p.kind, categoryId: p.categoryId, description: p.description ?? '', station: p.station ?? '', imageUrl: p.imageUrl ?? null, trackStock: p.trackStock, taxExempt: p.taxExempt, isActive: p.isActive, isSoldOut: p.isSoldOut, sortOrder: p.sortOrder, barcodes: p.barcodes, outletIds: p.outletIds, prices: p.prices, modifierGroupIds: p.modifierGroupIds } })}><Pencil /></Button>}</TD>
            </TR>
          ))}
          {products.data?.items.length === 0 && <EmptyRow colSpan={8}>No products found.</EmptyRow>}
        </TBody>
      </Table>

      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit product' : 'New product'} className="max-w-2xl">
            <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <div className="grid gap-3 sm:grid-cols-3">
                <Field label="SKU"><Input value={edit.form.sku} disabled={!!edit.id} onChange={(e) => setForm({ sku: e.target.value.toUpperCase() })} required maxLength={32} /></Field>
                <Field label="Name" className="sm:col-span-2"><Input value={edit.form.name} onChange={(e) => setForm({ name: e.target.value })} required /></Field>
                <Field label="Short name" hint="POS tile / receipt (24 chars)"><Input value={edit.form.shortName} maxLength={24} onChange={(e) => setForm({ shortName: e.target.value })} /></Field>
                <Field label="Category">
                  <Select value={edit.form.categoryId} onChange={(e) => setForm({ categoryId: e.target.value })} required>
                    {categories.data?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
                  </Select>
                </Field>
                <Field label="Kind">
                  <Select value={edit.form.kind} onChange={(e) => setForm({ kind: e.target.value as ProductKind })}>{PRODUCT_KINDS.map((k) => <option key={k} value={k}>{k}</option>)}</Select>
                </Field>
              </div>

              <Field label="Prices" hint="Regular is required. Other levels fall back to Regular when empty.">
                <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
                  {PRICE_LEVELS.map((level) => (
                    <div key={level}>
                      <div className="mb-1 text-xs text-muted-foreground">{level}</div>
                      <Input type="number" step="0.01" min={0} required={level === 'Regular'} value={levelPrice(level)?.amount ?? ''} placeholder="—"
                        onChange={(e) => setLevelPrice(level, e.target.value === '' ? null : Number(e.target.value))} />
                    </div>
                  ))}
                </div>
              </Field>

              <div className="grid gap-3 sm:grid-cols-2">
                <Field label="Barcodes">
                  <div className="flex gap-2">
                    <Input value={barcode} onChange={(e) => setBarcode(e.target.value)} placeholder="Scan or type, then Enter" onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); if (barcode.trim()) { setForm({ barcodes: Array.from(new Set([...edit.form.barcodes, barcode.trim()])) }); setBarcode('') } } }} />
                  </div>
                  <div className="mt-1 flex flex-wrap gap-1">
                    {edit.form.barcodes.map((b) => <Badge key={b} variant="secondary" className="gap-1 font-mono">{b}<button type="button" onClick={() => setForm({ barcodes: edit.form.barcodes.filter((x) => x !== b) })}><X className="h-3 w-3" /></button></Badge>)}
                  </div>
                </Field>
                <Field label="Modifier groups">
                  <div className="max-h-28 space-y-1 overflow-y-auto rounded-lg border p-2">
                    {groups.data?.map((g) => (
                      <label key={g.id} className="flex items-center gap-2 text-sm">
                        <input type="checkbox" checked={edit.form.modifierGroupIds.includes(g.id)} onChange={(e) => setForm({ modifierGroupIds: e.target.checked ? [...edit.form.modifierGroupIds, g.id] : edit.form.modifierGroupIds.filter((x) => x !== g.id) })} />
                        {g.name}
                      </label>
                    ))}
                    {groups.data?.length === 0 && <div className="text-xs text-muted-foreground">No groups defined.</div>}
                  </div>
                </Field>
              </div>

              <Field label="Sold in outlets" hint="None selected = all outlets">
                <div className="flex flex-wrap gap-3 rounded-lg border p-2">
                  {outlets.data?.map((o) => (
                    <label key={o.id} className="flex items-center gap-2 text-sm">
                      <input type="checkbox" checked={edit.form.outletIds.includes(o.id)} onChange={(e) => setForm({ outletIds: e.target.checked ? [...edit.form.outletIds, o.id] : edit.form.outletIds.filter((x) => x !== o.id) })} />
                      {o.name}
                    </label>
                  ))}
                </div>
              </Field>

              <div className="grid gap-3 sm:grid-cols-2">
                <Field label="Station override" hint="Blank = category station"><Input value={edit.form.station} onChange={(e) => setForm({ station: e.target.value })} /></Field>
                <Field label="Sort order"><Input type="number" value={edit.form.sortOrder} onChange={(e) => setForm({ sortOrder: Number(e.target.value) })} /></Field>
              </div>
              <Field label="Description" hint="Also shown on the QR menu."><Textarea value={edit.form.description} onChange={(e) => setForm({ description: e.target.value })} /></Field>
              <Field label="Picture" hint="Shown on the QR menu guests open from their table."><ImageField value={edit.form.imageUrl} onChange={(v) => setForm({ imageUrl: v })} /></Field>
              <div className="grid gap-2 sm:grid-cols-2">
                <SwitchField label="Track stock" hint="Deduct from inventory when sold (Sprint 1.3)" checked={edit.form.trackStock} onCheckedChange={(v) => setForm({ trackStock: v })} />
                <SwitchField label="Tax exempt" checked={edit.form.taxExempt} onCheckedChange={(v) => setForm({ taxExempt: v })} />
                <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => setForm({ isActive: v })} />
                <SwitchField label="Sold out (86'd)" checked={edit.form.isSoldOut} onCheckedChange={(v) => setForm({ isSoldOut: v })} />
              </div>
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}
