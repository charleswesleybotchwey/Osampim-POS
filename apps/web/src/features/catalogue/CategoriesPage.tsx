import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Pencil, Trash2 } from 'lucide-react'
import { del, get, post, put } from '@/lib/api'
import type { Category } from './types'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { SwitchField } from '@/components/ui/switch'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { useSession } from '@/stores/session'
import { RemoveButton } from '@/components/RemoveButton'

type Form = { name: string; station: string; color: string; sortOrder: number; isActive: boolean }
const STATIONS = ['', 'kitchen', 'bar', 'grill', 'pastry', 'cold']
const COLORS = ['#f59e0b', '#3b82f6', '#10b981', '#8b5cf6', '#ef4444', '#ec4899', '#14b8a6', '#64748b']

export function CategoriesPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('catalogue.manage'))
  const q = useQuery({ queryKey: ['categories'], queryFn: () => get<Category[]>('/api/catalogue/categories', { includeInactive: true }) })
  const [edit, setEdit] = useState<{ id?: string; form: Form } | null>(null)
  const invalidate = () => { qc.invalidateQueries({ queryKey: ['categories'] }); qc.invalidateQueries({ queryKey: ['catalogue-snapshot'] }) }
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: Form }) => (id ? put(`/api/catalogue/categories/${id}`, form) : post('/api/catalogue/categories', form)),
    onSuccess: () => { toast.success('Category saved'); invalidate(); setEdit(null) },
    onError: (e) => toast.error(e.message),
  })
  const remove = useMutation({
    mutationFn: (id: string) => del(`/api/catalogue/categories/${id}`),
    onSuccess: () => { toast.success('Category deleted'); invalidate() },
    onError: (e) => toast.error(e.message),
  })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const f = (k: keyof Form) => (v: Form[keyof Form]) => edit && setEdit({ ...edit, form: { ...edit.form, [k]: v } })

  return (
    <>
      <PageHeader title="Categories" description="Group products for the POS grid and route them to a preparation station." actions={can && <Button onClick={() => setEdit({ form: { name: '', station: '', color: COLORS[0], sortOrder: (q.data?.length ?? 0) + 1, isActive: true } })}><Plus /> Category</Button>} />
      <Table>
        <THead><TR><TH>Order</TH><TH>Name</TH><TH>Station</TH><TH>Products</TH><TH>Status</TH><TH /></TR></THead>
        <TBody>
          {q.data?.map((c) => (
            <TR key={c.id}>
              <TD>{c.sortOrder}</TD>
              <TD className="font-medium"><span className="mr-2 inline-block h-3 w-3 rounded-full align-middle" style={{ background: c.color ?? '#999' }} />{c.name}</TD>
              <TD>{c.station ?? '—'}</TD>
              <TD>{c.productCount}</TD>
              <TD>{c.isActive ? <Badge variant="success">Active</Badge> : <Badge variant="secondary">Inactive</Badge>}</TD>
              <TD className="text-right whitespace-nowrap">
                {can && <>
                  <Button variant="ghost" size="sm" onClick={() => setEdit({ id: c.id, form: { name: c.name, station: c.station ?? '', color: c.color ?? COLORS[0], sortOrder: c.sortOrder, isActive: c.isActive } })}><Pencil /></Button>
                  <Button variant="ghost" size="sm" disabled={c.productCount > 0} onClick={() => { if (confirm(`Delete "${c.name}"?`)) remove.mutate(c.id) }}><Trash2 /></Button>
                </>}
              </TD>
            </TR>
          ))}
          {q.data?.length === 0 && <EmptyRow colSpan={6}>No categories yet.</EmptyRow>}
        </TBody>
      </Table>
      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit category' : 'New category'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <Field label="Name"><Input value={edit.form.name} onChange={(e) => f('name')(e.target.value)} required autoFocus /></Field>
              <div className="grid grid-cols-2 gap-3">
                <Field label="Station" hint="Which kitchen or bar screen gets its tickets">
                  <Select value={edit.form.station} onChange={(e) => f('station')(e.target.value)}>{STATIONS.map((s) => <option key={s} value={s}>{s || 'None'}</option>)}</Select>
                </Field>
                <Field label="Sort order"><Input type="number" value={edit.form.sortOrder} onChange={(e) => f('sortOrder')(Number(e.target.value))} /></Field>
              </div>
              <Field label="Colour">
                <div className="flex flex-wrap gap-2">
                  {COLORS.map((c) => <button type="button" key={c} onClick={() => f('color')(c)} className="h-8 w-8 rounded-full border-2" style={{ background: c, borderColor: edit.form.color === c ? 'var(--foreground)' : 'transparent' }} aria-label={c} />)}
                </div>
              </Field>
              <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => f('isActive')(v)} />
              <DialogFooter>{edit.id && can && <RemoveButton kind="category" id={edit.id} name={edit.form.name} invalidate={[['categories'], ['catalogue-snapshot']]} onDone={() => setEdit(null)} />}<Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}
