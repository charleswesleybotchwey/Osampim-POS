import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Pencil } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import type { Tax } from './types'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { SwitchField } from '@/components/ui/switch'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { Card, CardContent, CardHeader, CardTitle, CardDescription } from '@/components/ui/card'
import { useSession } from '@/stores/session'
import { computeTax, formatMoney } from '@/lib/money'

type Form = { code: string; name: string; rate: number; mode: 'Flat' | 'Cascading'; applyOrder: number; isActive: boolean; includedInPrice: boolean }

export function TaxesPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('org.tax.manage'))
  const q = useQuery({ queryKey: ['taxes'], queryFn: () => get<Tax[]>('/api/taxes') })
  const [edit, setEdit] = useState<{ id?: string; form: Form } | null>(null)
  const [preview, setPreview] = useState(100)
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: Form }) => (id ? put(`/api/taxes/${id}`, form) : post('/api/taxes', form)),
    onSuccess: () => { toast.success('Tax saved'); qc.invalidateQueries({ queryKey: ['taxes'] }); setEdit(null) },
    onError: (e) => toast.error(e.message),
  })

  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const breakdown = computeTax(preview, q.data ?? [], true)

  return (
    <>
      <PageHeader
        title="Taxes & levies"
        description="Confirm rates against your GRA registration. Cascading levies are charged before flat taxes."
        actions={can && <Button onClick={() => setEdit({ form: { code: '', name: '', rate: 0, mode: 'Flat', applyOrder: 10, isActive: true, includedInPrice: true } })}><Plus /> Tax</Button>}
      />
      <div className="grid gap-5 lg:grid-cols-[1fr_320px]">
        <Table>
          <THead><TR><TH>Code</TH><TH>Name</TH><TH>Rate</TH><TH>Mode</TH><TH>Order</TH><TH>In price</TH><TH>Status</TH><TH /></TR></THead>
          <TBody>
            {q.data?.map((t) => (
              <TR key={t.id} className={!t.isActive ? 'opacity-60' : ''}>
                <TD className="font-mono text-xs">{t.code}</TD>
                <TD className="font-medium">{t.name}</TD>
                <TD>{(t.rate * 100).toFixed(2)}%</TD>
                <TD>{t.mode}</TD>
                <TD>{t.applyOrder}</TD>
                <TD>{t.includedInPrice ? 'Yes' : 'No'}</TD>
                <TD>{t.isActive ? <Badge variant="success">Active</Badge> : <Badge variant="secondary">Inactive</Badge>}</TD>
                <TD className="text-right">{can && <Button variant="ghost" size="sm" onClick={() => setEdit({ id: t.id, form: { code: t.code, name: t.name, rate: t.rate, mode: t.mode, applyOrder: t.applyOrder, isActive: t.isActive, includedInPrice: t.includedInPrice } })}><Pencil /></Button>}</TD>
              </TR>
            ))}
            {q.data?.length === 0 && <EmptyRow colSpan={8} />}
          </TBody>
        </Table>
        <Card className="h-fit">
          <CardHeader><CardTitle>Preview</CardTitle><CardDescription>Tax-inclusive price breakdown</CardDescription></CardHeader>
          <CardContent className="space-y-3 text-sm">
            <Field label="Selling price"><Input type="number" min={0} step="0.01" value={preview} onChange={(e) => setPreview(Number(e.target.value))} /></Field>
            <div className="space-y-1 rounded-lg border p-3">
              <div className="flex justify-between"><span className="text-muted-foreground">Net</span><span>{formatMoney(breakdown.net)}</span></div>
              {breakdown.lines.map((l) => (
                <div key={l.code} className="flex justify-between"><span className="text-muted-foreground">{l.name} ({(l.rate * 100).toFixed(1)}%)</span><span>{formatMoney(l.amount)}</span></div>
              ))}
              <div className="flex justify-between border-t pt-1 font-semibold"><span>Total</span><span>{formatMoney(breakdown.gross)}</span></div>
            </div>
          </CardContent>
        </Card>
      </div>

      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit tax' : 'New tax'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <div className="grid grid-cols-3 gap-3">
                <Field label="Code"><Input placeholder="Automatic" value={edit.form.code} disabled={!!edit.id} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, code: e.target.value.toUpperCase() } })} maxLength={16} /></Field>
                <Field label="Name" className="col-span-2"><Input value={edit.form.name} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, name: e.target.value } })} required /></Field>
              </div>
              <div className="grid grid-cols-3 gap-3">
                <Field label="Rate %"><Input type="number" step="0.01" min={0} value={edit.form.rate * 100} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, rate: Number(e.target.value) / 100 } })} required /></Field>
                <Field label="Mode">
                  <Select value={edit.form.mode} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, mode: e.target.value as Form['mode'] } })}>
                    <option value="Flat">Flat</option><option value="Cascading">Cascading</option>
                  </Select>
                </Field>
                <Field label="Order"><Input type="number" value={edit.form.applyOrder} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, applyOrder: Number(e.target.value) } })} /></Field>
              </div>
              <SwitchField label="Included in selling prices" checked={edit.form.includedInPrice} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, includedInPrice: v } })} />
              <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, isActive: v } })} />
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}
