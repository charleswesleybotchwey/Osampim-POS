import { SetupLink } from '@/components/SetupLink'
import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Pencil, Search, X } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Card, CardContent, CardHeader, CardTitle, CardDescription } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { SwitchField } from '@/components/ui/switch'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import type { Outlet, Paged } from '@/features/settings/types'
import type { ModifierGroup, Product } from '@/features/catalogue/types'
import { ItemSearch, useItems, useLocations } from './shared'
import { LOCATION_KINDS, formatQty, type CostingMethod, type Item, type ItemUnit, type Location, type LocationKind, type Recipe, type ReorderLevel } from './types'

// ======================= Items =======================

type ItemForm = { sku: string; name: string; group: string; baseUnit: string; costing: CostingMethod; trackBatches: boolean; trackExpiry: boolean; productId: string; barcode: string; lastCost: string; isActive: boolean; units: ItemUnit[]; reorderLevels: ReorderLevel[] }
const BASE_UNITS = ['piece', 'bottle', 'can', 'ml', 'litre', 'g', 'kg', 'pack', 'roll', 'portion']

export function ItemsPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('inventory.manage'))
  const [search, setSearch] = useState('')
  const [edit, setEdit] = useState<{ id?: string; form: ItemForm } | null>(null)
  const q = useQuery({ queryKey: ['inv-items', search], queryFn: () => get<Paged<Item>>('/api/inventory/items', { search, includeInactive: true, pageSize: 500 }) })
  const locations = useLocations()
  const groups = useQuery({ queryKey: ['inv-groups'], queryFn: () => get<string[]>('/api/inventory/items/groups') })
  const products = useQuery({ queryKey: ['products', '', '', false], queryFn: () => get<Paged<Product>>('/api/catalogue/products', { pageSize: 500 }) })
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: ItemForm }) => {
      const body = { ...form, productId: form.productId || null, barcode: form.barcode || null, group: form.group || null, lastCost: form.lastCost === '' ? null : Number(form.lastCost) }
      return id ? put<Item>(`/api/inventory/items/${id}`, body) : post<Item>('/api/inventory/items', body)
    },
    onSuccess: () => { toast.success('Item saved'); ['inv-items', 'inv-items-all', 'inv-groups', 'inv-stock'].forEach((k) => qc.invalidateQueries({ queryKey: [k] })); setEdit(null) },
    onError: (e) => toast.error(e.message),
  })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const setForm = (p: Partial<ItemForm>) => edit && setEdit({ ...edit, form: { ...edit.form, ...p } })
  const blank: ItemForm = { sku: '', name: '', group: '', baseUnit: 'bottle', costing: 'Average', trackBatches: false, trackExpiry: false, productId: '', barcode: '', lastCost: '', isActive: true, units: [], reorderLevels: [] }
  const productName = (id?: string | null) => products.data?.items.find((p) => p.id === id)?.name
  const fromProduct = (p: Product) => setEdit({ form: { ...blank, sku: p.sku, name: p.name, productId: p.id, barcode: p.barcodes[0] ?? '' } })
  const unlinked = products.data?.items.filter((p) => p.trackStock && !q.data?.items.some((i) => i.productId === p.id)) ?? []

  return (
    <>
      <PageHeader title="Stock items" description="What the stores hold, in a base unit with optional bigger units (crate, carton) and reorder levels per location." actions={can && <Button onClick={() => setEdit({ form: blank })}><Plus /> Item</Button>} />
      {can && unlinked.length > 0 && (
        <Card className="mb-4"><CardHeader className="pb-2"><CardTitle className="text-base">Products marked “track stock” without a stock item</CardTitle><CardDescription>Sold 1:1 — create an item so each sale deducts it.</CardDescription></CardHeader>
          <CardContent className="flex flex-wrap gap-2">{unlinked.slice(0, 20).map((p) => <Button key={p.id} size="sm" variant="outline" onClick={() => fromProduct(p)}><Plus /> {p.name}</Button>)}</CardContent></Card>
      )}
      <div className="relative mb-4 w-full sm:w-72"><Search className="absolute left-3 top-3 h-4 w-4 text-muted-foreground" /><Input className="pl-9" placeholder="Search" value={search} onChange={(e) => setSearch(e.target.value)} /></div>
      <Table>
        <THead><TR><TH>SKU</TH><TH>Name</TH><TH>Group</TH><TH>Units</TH><TH>Costing</TH><TH className="text-right">Last cost</TH><TH className="text-right">On hand</TH><TH>Sold as</TH><TH /></TR></THead>
        <TBody>
          {q.data?.items.map((i) => (
            <TR key={i.id} className={!i.isActive ? 'opacity-50' : ''}>
              <TD className="font-mono text-xs">{i.sku}</TD>
              <TD className="font-medium">{i.name}{i.trackExpiry && <Badge variant="secondary" className="ml-2">expiry</Badge>}</TD>
              <TD>{i.group ?? '—'}</TD>
              <TD className="text-xs">{[i.baseUnit, ...i.units.map((u) => `${u.name}=${u.factor}`)].join(' · ')}</TD>
              <TD>{i.costing === 'Fifo' ? 'FIFO' : 'Average'}</TD>
              <TD className="text-right tabular-nums">{formatMoney(i.lastCost)}</TD>
              <TD className="text-right tabular-nums">{formatQty(i.totalQty, i.baseUnit, i.units)}</TD>
              <TD className="text-xs">{productName(i.productId) ?? '—'}</TD>
              <TD className="text-right">{can && <Button variant="ghost" size="sm" onClick={() => setEdit({ id: i.id, form: { sku: i.sku, name: i.name, group: i.group ?? '', baseUnit: i.baseUnit, costing: i.costing, trackBatches: i.trackBatches, trackExpiry: i.trackExpiry, productId: i.productId ?? '', barcode: i.barcode ?? '', lastCost: String(i.lastCost), isActive: i.isActive, units: i.units, reorderLevels: i.reorderLevels } })}><Pencil /></Button>}</TD>
            </TR>
          ))}
          {q.data?.items.length === 0 && <EmptyRow colSpan={9}>No items yet.</EmptyRow>}
        </TBody>
      </Table>

      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit item' : 'New stock item'} className="max-w-2xl">
            <form data-draft className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <div className="grid gap-3 sm:grid-cols-3">
                <Field label="SKU"><Input placeholder="Automatic" value={edit.form.sku} disabled={!!edit.id} onChange={(e) => setForm({ sku: e.target.value.toUpperCase() })} /></Field>
                <Field label="Name" className="sm:col-span-2"><Input value={edit.form.name} onChange={(e) => setForm({ name: e.target.value })} required /></Field>
                <Field label="Group"><Input list="inv-groups" value={edit.form.group} onChange={(e) => setForm({ group: e.target.value })} placeholder="Beverages" /><datalist id="inv-groups">{groups.data?.map((g) => <option key={g} value={g} />)}</datalist></Field>
                <Field label="Base unit" hint="Smallest unit you count in"><Input list="base-units" value={edit.form.baseUnit} onChange={(e) => setForm({ baseUnit: e.target.value })} required /><datalist id="base-units">{BASE_UNITS.map((u) => <option key={u} value={u} />)}</datalist></Field>
                <Field label="Costing"><Select value={edit.form.costing} onChange={(e) => setForm({ costing: e.target.value as CostingMethod })}><option value="Average">Weighted average</option><option value="Fifo">FIFO</option></Select></Field>
                <Field label="Barcode"><Input value={edit.form.barcode} onChange={(e) => setForm({ barcode: e.target.value })} /></Field>
                <Field label={`Last cost per ${edit.form.baseUnit || 'unit'}`}><Input type="number" step="0.0001" min={0} value={edit.form.lastCost} disabled={!!edit.id} onChange={(e) => setForm({ lastCost: e.target.value })} /></Field>
                <Field label="Sold 1:1 as product" hint="For retail items; menu items use recipes">
                  <Select value={edit.form.productId} onChange={(e) => setForm({ productId: e.target.value })}><option value="">— not sold directly —</option>{products.data?.items.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</Select>
                </Field>
              </div>
              <Field label="Bigger units" hint={`1 unit = N ${edit.form.baseUnit || 'base units'} (e.g. crate = 24, bottle = 750 for an ml item)`}>
                <div className="space-y-2">
                  {edit.form.units.map((u, i) => (
                    <div key={i} className="flex gap-2">
                      <Input placeholder="crate" value={u.name} onChange={(e) => setForm({ units: edit.form.units.map((x, j) => (j === i ? { ...x, name: e.target.value } : x)) })} />
                      <Input type="number" step="any" min={0} className="w-32" value={u.factor} onChange={(e) => setForm({ units: edit.form.units.map((x, j) => (j === i ? { ...x, factor: Number(e.target.value) } : x)) })} />
                      <Button type="button" variant="ghost" size="icon" onClick={() => setForm({ units: edit.form.units.filter((_, j) => j !== i) })}><X /></Button>
                    </div>
                  ))}
                  <Button type="button" variant="outline" size="sm" onClick={() => setForm({ units: [...edit.form.units, { name: '', factor: 1 }] })}><Plus /> Unit</Button>
                </div>
              </Field>
              <Field label={`Reorder levels (${edit.form.baseUnit || 'base unit'})`} hint="Reorder = alert threshold; max is used for suggested order quantities">
                <div className="space-y-1 rounded-lg border p-2">
                  <div className="grid grid-cols-[1fr_80px_80px_80px] gap-2 text-xs text-muted-foreground"><span>Location</span><span>Min</span><span>Reorder</span><span>Max</span></div>
                  {locations.data?.map((l) => {
                    const r = edit.form.reorderLevels.find((x) => x.locationId === l.id) ?? { locationId: l.id, min: 0, reorder: 0, max: 0 }
                    const set = (p: Partial<ReorderLevel>) => setForm({ reorderLevels: [...edit.form.reorderLevels.filter((x) => x.locationId !== l.id), { ...r, ...p }] })
                    return (
                      <div key={l.id} className="grid grid-cols-[1fr_80px_80px_80px] items-center gap-2">
                        <span className="text-sm">{l.name}</span>
                        <Input className="h-8" type="number" min={0} step="any" value={r.min || ''} onChange={(e) => set({ min: Number(e.target.value) })} />
                        <Input className="h-8" type="number" min={0} step="any" value={r.reorder || ''} onChange={(e) => set({ reorder: Number(e.target.value) })} />
                        <Input className="h-8" type="number" min={0} step="any" value={r.max || ''} onChange={(e) => set({ max: Number(e.target.value) })} />
                      </div>
                    )
                  })}
                </div>
              </Field>
              <div className="grid gap-2 sm:grid-cols-3">
                <SwitchField label="Batch / lot" checked={edit.form.trackBatches} onCheckedChange={(v) => setForm({ trackBatches: v })} />
                <SwitchField label="Expiry dates" checked={edit.form.trackExpiry} onCheckedChange={(v) => setForm({ trackExpiry: v })} />
                <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => setForm({ isActive: v })} />
              </div>
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}

// ======================= Recipes =======================

type RecipeRow = { itemId: string; qty: string; unit: string; yieldPct: string }

export function RecipesPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('inventory.manage'))
  const products = useQuery({ queryKey: ['products', '', '', false], queryFn: () => get<Paged<Product>>('/api/catalogue/products', { pageSize: 500 }) })
  const modifierGroups = useQuery({ queryKey: ['modifier-groups'], queryFn: () => get<ModifierGroup[]>('/api/catalogue/modifier-groups') })
  const withRecipes = useQuery({ queryKey: ['inv-recipe-products'], queryFn: () => get<string[]>('/api/inventory/recipes/products') })
  const items = useItems()
  const [target, setTarget] = useState<{ productId?: string; modifierId?: string; name: string } | null>(null)
  const [search, setSearch] = useState('')
  const recipe = useQuery({ queryKey: ['inv-recipe', target?.productId, target?.modifierId], enabled: !!target, queryFn: () => get<Recipe>('/api/inventory/recipes', { productId: target?.productId, modifierId: target?.modifierId }) })
  const [rows, setRows] = useState<RecipeRow[]>([])
  useEffect(() => { if (recipe.data) setRows(recipe.data.lines.map((l) => ({ itemId: l.itemId, qty: String(l.qty), unit: l.baseUnit ?? '', yieldPct: String(l.yieldPct) }))) }, [recipe.data])
  const byId = useMemo(() => Object.fromEntries((items.data ?? []).map((i) => [i.id, i])), [items.data])
  const save = useMutation({
    mutationFn: () => put<Recipe>('/api/inventory/recipes', { productId: target?.productId ?? null, modifierId: target?.modifierId ?? null, lines: rows.filter((r) => Number(r.qty) > 0).map((r) => ({ itemId: r.itemId, qty: Number(r.qty), unit: r.unit || null, yieldPct: Number(r.yieldPct) || 100 })) }),
    onSuccess: () => { toast.success('Recipe saved'); qc.invalidateQueries({ queryKey: ['inv-recipe-products'] }); qc.invalidateQueries({ queryKey: ['inv-recipe'] }) },
    onError: (e) => toast.error(e.message),
  })
  if (products.isLoading || items.isLoading) return <Loading />
  const list = (products.data?.items ?? []).filter((p) => !search || p.name.toLowerCase().includes(search.toLowerCase()))
  const mods = (modifierGroups.data ?? []).flatMap((g) => g.modifiers.map((m) => ({ id: m.id!, name: `${g.name}: ${m.name}` }))).filter((m) => !search || m.name.toLowerCase().includes(search.toLowerCase()))
  return (
    <>
      <PageHeader title="Recipes" description="What each menu item (or modifier, e.g. “Extra chicken”) consumes from stock. Bar measures: a 35 ml tot from a bottle item counted in ml." />
      <div className="grid gap-4 lg:grid-cols-[320px_1fr]">
        <Card className="h-fit">
          <CardContent className="space-y-2 pt-4">
            <div className="relative"><Search className="absolute left-3 top-3 h-4 w-4 text-muted-foreground" /><Input className="pl-9" placeholder="Find product or modifier" value={search} onChange={(e) => setSearch(e.target.value)} /></div>
            <div className="max-h-[60dvh] space-y-0.5 overflow-y-auto">
              {list.map((p) => (
                <button key={p.id} onClick={() => setTarget({ productId: p.id, name: p.name })} className={`flex w-full items-center justify-between rounded-md px-2 py-1.5 text-left text-sm hover:bg-secondary ${target?.productId === p.id ? 'bg-secondary font-medium' : ''}`}>
                  <span className="truncate">{p.name}</span>{withRecipes.data?.includes(p.id) && <Badge variant="success">recipe</Badge>}
                </button>
              ))}
              {mods.length > 0 && <div className="px-2 pt-3 text-xs font-semibold uppercase text-muted-foreground">Modifiers</div>}
              {mods.map((m) => (
                <button key={m.id} onClick={() => setTarget({ modifierId: m.id, name: m.name })} className={`w-full truncate rounded-md px-2 py-1.5 text-left text-sm hover:bg-secondary ${target?.modifierId === m.id ? 'bg-secondary font-medium' : ''}`}>{m.name}</button>
              ))}
            </div>
          </CardContent>
        </Card>
        <Card>
          {!target ? <CardContent className="py-16 text-center text-muted-foreground">Choose a product or modifier.</CardContent> : (
            <>
              <CardHeader><CardTitle>{target.name}</CardTitle><CardDescription>Consumption per 1 unit sold. Yield &lt; 100% for trimmed/cooked ingredients.</CardDescription></CardHeader>
              <CardContent className="space-y-3">
                {recipe.isLoading ? <Loading /> : (
                  <>
                    {can && <ItemSearch items={items.data ?? []} onPick={(i) => setRows([...rows, { itemId: i.id, qty: '', unit: i.baseUnit, yieldPct: '100' }])} placeholder="Add ingredient" />}
                    <Table>
                      <THead><TR><TH>Ingredient</TH><TH className="w-28">Qty</TH><TH className="w-32">Unit</TH><TH className="w-24">Yield %</TH><TH className="text-right">Cost</TH><TH /></TR></THead>
                      <TBody>
                        {rows.map((r, idx) => {
                          const it = byId[r.itemId]
                          const factor = r.unit && it && r.unit !== it.baseUnit ? it.units.find((u) => u.name === r.unit)?.factor ?? 1 : 1
                          const cost = (Number(r.qty) || 0) * factor * (it?.lastCost ?? 0) / ((Number(r.yieldPct) || 100) / 100)
                          const set = (p: Partial<RecipeRow>) => setRows(rows.map((x, j) => (j === idx ? { ...x, ...p } : x)))
                          return (
                            <TR key={idx}>
                              <TD>{it?.name ?? '?'}</TD>
                              <TD><Input className="h-9" type="number" step="any" min={0} value={r.qty} onChange={(e) => set({ qty: e.target.value })} disabled={!can} /></TD>
                              <TD><Select className="h-9" value={r.unit} onChange={(e) => set({ unit: e.target.value })} disabled={!can}><option value={it?.baseUnit}>{it?.baseUnit}</option>{it?.units.map((u) => <option key={u.name} value={u.name}>{u.name}</option>)}</Select></TD>
                              <TD><Input className="h-9" type="number" min={1} max={100} value={r.yieldPct} onChange={(e) => set({ yieldPct: e.target.value })} disabled={!can} /></TD>
                              <TD className="text-right tabular-nums">{formatMoney(cost)}</TD>
                              <TD>{can && <Button variant="ghost" size="icon" onClick={() => setRows(rows.filter((_, j) => j !== idx))}><X /></Button>}</TD>
                            </TR>
                          )
                        })}
                        {rows.length === 0 && <EmptyRow colSpan={6}>No ingredients. Without a recipe, only products linked 1:1 to an item deduct stock.</EmptyRow>}
                      </TBody>
                    </Table>
                    <div className="flex items-center justify-between">
                      <span className="text-sm text-muted-foreground">Estimated cost per unit: <b className="text-foreground">{formatMoney(rows.reduce((s, r) => { const it = byId[r.itemId]; const f = r.unit && it && r.unit !== it.baseUnit ? it.units.find((u) => u.name === r.unit)?.factor ?? 1 : 1; return s + (Number(r.qty) || 0) * f * (it?.lastCost ?? 0) / ((Number(r.yieldPct) || 100) / 100) }, 0))}</b></span>
                      {can && <Button onClick={() => save.mutate()} loading={save.isPending}>Save recipe</Button>}
                    </div>
                  </>
                )}
              </CardContent>
            </>
          )}
        </Card>
      </div>
    </>
  )
}

// ======================= Locations =======================

type LocForm = { code: string; name: string; kind: LocationKind; outletId: string; isDefault: boolean; isActive: boolean }

export function LocationsPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('inventory.manage'))
  const locations = useLocations(true)
  const outlets = useQuery({ queryKey: ['outlets'], queryFn: () => get<Outlet[]>('/api/outlets'), enabled: useSession.getState().has('org.view') })
  const [edit, setEdit] = useState<{ id?: string; form: LocForm } | null>(null)
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: LocForm }) => { const body = { ...form, outletId: form.outletId || null }; return id ? put<Location>(`/api/inventory/locations/${id}`, body) : post<Location>('/api/inventory/locations', body) },
    onSuccess: () => { toast.success('Location saved'); qc.invalidateQueries({ queryKey: ['inv-locations'] }); setEdit(null) },
    onError: (e) => toast.error(e.message),
  })
  if (locations.isLoading) return <Loading />
  const setForm = (p: Partial<LocForm>) => edit && setEdit({ ...edit, form: { ...edit.form, ...p } })
  return (
    <>
      <PageHeader title="Stock locations" description="Each selling outlet draws from its own location; anything else draws from the default store." actions={can && <Button onClick={() => setEdit({ form: { code: '', name: '', kind: 'OutletStore', outletId: '', isDefault: false, isActive: true } })}><Plus /> Location</Button>} />
      <Table>
        <THead><TR><TH>Code</TH><TH>Name</TH><TH>Kind</TH><TH>Serves outlet</TH><TH>Status</TH><TH /></TR></THead>
        <TBody>
          {locations.data?.map((l) => (
            <TR key={l.id}>
              <TD className="font-mono text-xs">{l.code}</TD>
              <TD className="font-medium">{l.name}{l.isDefault && <Badge variant="accent" className="ml-2">Default</Badge>}</TD>
              <TD>{l.kind}</TD>
              <TD>{outlets.data?.find((o) => o.id === l.outletId)?.name ?? '—'}</TD>
              <TD>{l.isActive ? <Badge variant="success">Active</Badge> : <Badge variant="secondary">Inactive</Badge>}</TD>
              <TD className="text-right">{can && <Button variant="ghost" size="sm" onClick={() => setEdit({ id: l.id, form: { code: l.code, name: l.name, kind: l.kind, outletId: l.outletId ?? '', isDefault: l.isDefault, isActive: l.isActive } })}><Pencil /></Button>}</TD>
            </TR>
          ))}
          {locations.data?.length === 0 && <EmptyRow colSpan={6} />}
        </TBody>
      </Table>
      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit location' : 'New location'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <div className="grid grid-cols-3 gap-3">
                <Field label="Code"><Input placeholder="Automatic" value={edit.form.code} disabled={!!edit.id} onChange={(e) => setForm({ code: e.target.value.toUpperCase() })} /></Field>
                <Field label="Name" className="col-span-2"><Input value={edit.form.name} onChange={(e) => setForm({ name: e.target.value })} required /></Field>
              </div>
              <div className="grid grid-cols-2 gap-3">
                <Field label="Kind"><Select value={edit.form.kind} onChange={(e) => setForm({ kind: e.target.value as LocationKind })}>{LOCATION_KINDS.map((k) => <option key={k}>{k}</option>)}</Select></Field>
                <Field label="Serves outlet" action={<SetupLink to="/settings/outlets">Add an outlet</SetupLink>}><Select value={edit.form.outletId} onChange={(e) => setForm({ outletId: e.target.value })}><option value="">— none —</option>{outlets.data?.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}</Select></Field>
              </div>
              <SwitchField label="Default store of the branch" checked={edit.form.isDefault} onCheckedChange={(v) => setForm({ isDefault: v })} />
              <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => setForm({ isActive: v })} />
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}
