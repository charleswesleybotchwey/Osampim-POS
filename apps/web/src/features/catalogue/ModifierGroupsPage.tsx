import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Pencil, Trash2, X } from 'lucide-react'
import { del, get, post, put } from '@/lib/api'
import type { Modifier, ModifierGroup } from './types'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { SwitchField } from '@/components/ui/switch'
import { Card, CardContent, CardHeader, CardTitle, CardDescription } from '@/components/ui/card'
import { useSession } from '@/stores/session'
import { formatMoney } from '@/lib/money'

type Form = { name: string; minSelect: number; maxSelect: number; isActive: boolean; modifiers: Modifier[] }

export function ModifierGroupsPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('catalogue.manage'))
  const q = useQuery({ queryKey: ['modifier-groups'], queryFn: () => get<ModifierGroup[]>('/api/catalogue/modifier-groups') })
  const [edit, setEdit] = useState<{ id?: string; form: Form } | null>(null)
  const invalidate = () => { qc.invalidateQueries({ queryKey: ['modifier-groups'] }); qc.invalidateQueries({ queryKey: ['catalogue-snapshot'] }) }
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: Form }) => (id ? put(`/api/catalogue/modifier-groups/${id}`, form) : post('/api/catalogue/modifier-groups', form)),
    onSuccess: () => { toast.success('Group saved'); invalidate(); setEdit(null) },
    onError: (e) => toast.error(e.message),
  })
  const remove = useMutation({
    mutationFn: (id: string) => del(`/api/catalogue/modifier-groups/${id}`),
    onSuccess: () => { toast.success('Group deleted'); invalidate() },
    onError: (e) => toast.error(e.message),
  })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const setForm = (patch: Partial<Form>) => edit && setEdit({ ...edit, form: { ...edit.form, ...patch } })
  const setMod = (i: number, patch: Partial<Modifier>) => edit && setForm({ modifiers: edit.form.modifiers.map((m, j) => (j === i ? { ...m, ...patch } : m)) })

  return (
    <>
      <PageHeader title="Modifier groups" description="Options a product can carry: sizes, extras, cooking preferences." actions={can && <Button onClick={() => setEdit({ form: { name: '', minSelect: 0, maxSelect: 1, isActive: true, modifiers: [{ name: '', priceDelta: 0, isActive: true, sortOrder: 1 }] } })}><Plus /> Group</Button>} />
      <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
        {q.data?.map((g) => (
          <Card key={g.id}>
            <CardHeader className="pb-2">
              <div className="flex items-start justify-between gap-2">
                <div>
                  <CardTitle className="flex items-center gap-2">{g.name} {!g.isActive && <Badge variant="secondary">Inactive</Badge>}</CardTitle>
                  <CardDescription>{g.minSelect === 0 ? 'Optional' : `Choose at least ${g.minSelect}`} · up to {g.maxSelect}</CardDescription>
                </div>
                {can && <div className="flex shrink-0">
                  <Button variant="ghost" size="sm" onClick={() => setEdit({ id: g.id, form: { name: g.name, minSelect: g.minSelect, maxSelect: g.maxSelect, isActive: g.isActive, modifiers: g.modifiers } })}><Pencil /></Button>
                  <Button variant="ghost" size="sm" onClick={() => { if (confirm(`Delete "${g.name}"?`)) remove.mutate(g.id) }}><Trash2 /></Button>
                </div>}
              </div>
            </CardHeader>
            <CardContent className="text-sm">
              <ul className="space-y-1">
                {g.modifiers.map((m) => <li key={m.id} className="flex justify-between"><span className={!m.isActive ? 'line-through opacity-60' : ''}>{m.name}</span><span className="text-muted-foreground">{m.priceDelta ? `+${formatMoney(m.priceDelta)}` : '—'}</span></li>)}
              </ul>
            </CardContent>
          </Card>
        ))}
        {q.data?.length === 0 && <div className="col-span-full text-sm text-muted-foreground">No modifier groups yet.</div>}
      </div>
      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit group' : 'New modifier group'} className="max-w-xl">
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <Field label="Name"><Input value={edit.form.name} onChange={(e) => setForm({ name: e.target.value })} required autoFocus /></Field>
              <div className="grid grid-cols-2 gap-3">
                <Field label="Minimum selections" hint="0 = optional"><Input type="number" min={0} value={edit.form.minSelect} onChange={(e) => setForm({ minSelect: Number(e.target.value) })} /></Field>
                <Field label="Maximum selections"><Input type="number" min={1} value={edit.form.maxSelect} onChange={(e) => setForm({ maxSelect: Number(e.target.value) })} /></Field>
              </div>
              <Field label="Options">
                <div className="space-y-2">
                  {edit.form.modifiers.map((m, i) => (
                    <div key={i} className="flex items-center gap-2">
                      <Input placeholder="Option name" value={m.name} onChange={(e) => setMod(i, { name: e.target.value })} required />
                      <Input type="number" step="0.01" className="w-28" placeholder="+ price" value={m.priceDelta} onChange={(e) => setMod(i, { priceDelta: Number(e.target.value) })} />
                      <Button type="button" variant="ghost" size="icon" onClick={() => setForm({ modifiers: edit.form.modifiers.filter((_, j) => j !== i) })} disabled={edit.form.modifiers.length === 1}><X /></Button>
                    </div>
                  ))}
                  <Button type="button" variant="outline" size="sm" onClick={() => setForm({ modifiers: [...edit.form.modifiers, { name: '', priceDelta: 0, isActive: true, sortOrder: edit.form.modifiers.length + 1 }] })}><Plus /> Option</Button>
                </div>
              </Field>
              <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => setForm({ isActive: v })} />
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}
