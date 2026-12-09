import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Pencil, Plus, Save } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { formatDateTime } from '@/lib/utils'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { ENTITY_LABELS, type CustomField, type CustomFieldType, type FieldEntity, type RecordFields } from './types'

const TYPE_LABEL: Record<CustomFieldType, string> = { text: 'Text', number: 'Number', date: 'Date', choice: 'Choice', yesno: 'Yes / no' }
interface Form { entity: FieldEntity; label: string; type: CustomFieldType; options: string; sort: number; active: boolean }

/** Settings → Custom fields: extra details managers want kept on guests, staff, products, suppliers, rooms and members. */
export function FieldsPage() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['custom-fields'], queryFn: () => get<CustomField[]>('/api/automation/fields') })
  const [edit, setEdit] = useState<{ id?: string; form: Form } | null>(null)
  const save = useMutation({
    mutationFn: () => {
      const body = { ...edit!.form, options: edit!.form.options.split('\n').map((o) => o.trim()).filter(Boolean) }
      return edit!.id ? put<CustomField>(`/api/automation/fields/${edit!.id}`, body) : post<CustomField>('/api/automation/fields', body)
    },
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['custom-fields'] }); qc.invalidateQueries({ queryKey: ['record-fields'] }); setEdit(null); toast.success('Field saved') },
    onError: (e) => toast.error(e.message),
  })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const fields = q.data ?? []
  const entities = Object.keys(ENTITY_LABELS) as FieldEntity[]
  return (
    <>
      <PageHeader title="Custom fields" description="Extra details to keep on a kind of record, such as a guest's passport number or a product's shelf. They appear on that record's page under Other details."
        actions={<Button onClick={() => setEdit({ form: { entity: 'guest', label: '', type: 'text', options: '', sort: 0, active: true } })}><Plus /> Field</Button>} />
      <div className="space-y-6">
        {entities.filter((e) => fields.some((f) => f.entity === e)).map((e) => (
          <section key={e}>
            <h2 className="mb-2 font-semibold">{ENTITY_LABELS[e]}</h2>
            <Table>
              <THead><TR><TH>Label</TH><TH>Type</TH><TH>Options</TH><TH>Order</TH><TH /></TR></THead>
              <TBody>
                {fields.filter((f) => f.entity === e).map((f) => (
                  <TR key={f.id} className={f.active ? '' : 'opacity-60'}>
                    <TD className="font-medium">{f.label}{!f.active && <Badge variant="secondary" className="ml-2">Hidden</Badge>}<div className="font-mono text-xs text-muted-foreground">{f.key}</div></TD>
                    <TD>{TYPE_LABEL[f.type]}</TD>
                    <TD className="text-sm">{f.options.join(', ') || '—'}</TD>
                    <TD className="tabular-nums">{f.sort}</TD>
                    <TD className="text-right"><Button size="sm" variant="ghost" onClick={() => setEdit({ id: f.id, form: { entity: f.entity, label: f.label, type: f.type, options: f.options.join('\n'), sort: f.sort, active: f.active } })}><Pencil /></Button></TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          </section>
        ))}
        {fields.length === 0 && <Table><TBody><EmptyRow colSpan={1}>No custom fields yet.</EmptyRow></TBody></Table>}
      </div>
      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit field' : 'New field'}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
              <Field label="On"><Select value={edit.form.entity} disabled={!!edit.id} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, entity: e.target.value as FieldEntity } })}>{entities.map((x) => <option key={x} value={x}>{ENTITY_LABELS[x]}</option>)}</Select></Field>
              <Field label="Label"><Input value={edit.form.label} maxLength={80} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, label: e.target.value } })} required /></Field>
              <div className="grid grid-cols-2 gap-3">
                <Field label="Type"><Select value={edit.form.type} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, type: e.target.value as CustomFieldType } })}>{(Object.keys(TYPE_LABEL) as CustomFieldType[]).map((t) => <option key={t} value={t}>{TYPE_LABEL[t]}</option>)}</Select></Field>
                <Field label="Order"><Input type="number" min={0} max={999} value={edit.form.sort} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, sort: Number(e.target.value) } })} /></Field>
              </div>
              {edit.form.type === 'choice' && <Field label="Options" hint="One per line"><Textarea rows={4} value={edit.form.options} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, options: e.target.value } })} required /></Field>}
              <SwitchField label="Show on records" checked={edit.form.active} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, active: v } })} />
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}

/** "Other details" on a record's page: the custom fields managers added for that kind of record. Shows nothing when there are none. */
export function CustomFieldsPanel({ entity, recordId, className }: { entity: FieldEntity; recordId?: string | null; className?: string }) {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['record-fields', entity, recordId], enabled: !!recordId, queryFn: () => get<RecordFields>(`/api/automation/values/${entity}/${recordId}`), retry: false })
  const [values, setValues] = useState<Record<string, string>>({})
  useEffect(() => { if (q.data) setValues(Object.fromEntries(q.data.fields.map((f) => [f.fieldId, f.value ?? '']))) }, [q.data])
  const save = useMutation({
    mutationFn: () => put<RecordFields>(`/api/automation/values/${entity}/${recordId}`, { values }),
    onSuccess: (r) => { qc.setQueryData(['record-fields', entity, recordId], r); toast.success('Saved') },
    onError: (e) => toast.error(e.message),
  })
  if (!recordId || q.isLoading || q.error || !q.data || q.data.fields.length === 0) return null
  const d = q.data
  const changed = d.fields.some((f) => (f.value ?? '') !== (values[f.fieldId] ?? ''))
  const last = d.fields.filter((f) => f.updatedAt).sort((a, b) => (b.updatedAt! > a.updatedAt! ? 1 : -1))[0]
  return (
    <section className={className ?? 'space-y-3 rounded-lg border p-3'}>
      <h3 className="text-sm font-semibold">Other details</h3>
      <div className="grid gap-3 sm:grid-cols-2">
        {d.fields.map((f) => {
          const v = values[f.fieldId] ?? ''
          const set = (x: string) => setValues({ ...values, [f.fieldId]: x })
          return (
            <Field key={f.fieldId} label={f.label}>
              {f.type === 'choice' ? <Select value={v} disabled={!d.canEdit} onChange={(e) => set(e.target.value)}><option value="">—</option>{f.options.map((o) => <option key={o} value={o}>{o}</option>)}</Select>
                : f.type === 'yesno' ? <Select value={v} disabled={!d.canEdit} onChange={(e) => set(e.target.value)}><option value="">—</option><option value="true">Yes</option><option value="false">No</option></Select>
                : <Input type={f.type === 'date' ? 'date' : 'text'} inputMode={f.type === 'number' ? 'decimal' : undefined} maxLength={1000} value={v} disabled={!d.canEdit} onChange={(e) => set(e.target.value)} />}
            </Field>
          )
        })}
      </div>
      {d.canEdit && <div className="flex items-center gap-3">
        <Button type="button" size="sm" variant="outline" disabled={!changed} loading={save.isPending} onClick={() => save.mutate()}><Save /> Save details</Button>
        {last && <span className="text-xs text-muted-foreground">Last changed by {last.updatedByName}, {formatDateTime(last.updatedAt)}</span>}
      </div>}
    </section>
  )
}
