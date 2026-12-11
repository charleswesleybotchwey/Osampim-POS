import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Pencil } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { OUTLET_TYPES, type Branch, type Outlet, type OutletType } from './types'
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

type BranchForm = { code: string; name: string; address: string; phone: string; email: string; isActive: boolean; isDefault: boolean }
type OutletForm = { branchId: string; code: string; name: string; type: OutletType; isActive: boolean; trackTables: boolean; sendToKitchen: boolean; sortOrder: number }

export function OutletsPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('org.manage'))
  const branches = useQuery({ queryKey: ['branches'], queryFn: () => get<Branch[]>('/api/branches') })
  const outlets = useQuery({ queryKey: ['outlets'], queryFn: () => get<Outlet[]>('/api/outlets') })

  const [branchEdit, setBranchEdit] = useState<{ id?: string; form: BranchForm } | null>(null)
  const [outletEdit, setOutletEdit] = useState<{ id?: string; form: OutletForm } | null>(null)

  const saveBranch = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: BranchForm }) => (id ? put(`/api/branches/${id}`, form) : post('/api/branches', form)),
    onSuccess: () => { toast.success('Branch saved'); qc.invalidateQueries({ queryKey: ['branches'] }); setBranchEdit(null) },
    onError: (e) => toast.error(e.message),
  })
  const saveOutlet = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: OutletForm }) => (id ? put(`/api/outlets/${id}`, form) : post('/api/outlets', form)),
    onSuccess: () => { toast.success('Outlet saved'); qc.invalidateQueries({ queryKey: ['outlets'] }); qc.invalidateQueries({ queryKey: ['branches'] }); setOutletEdit(null) },
    onError: (e) => toast.error(e.message),
  })

  if (branches.isLoading || outlets.isLoading) return <Loading />
  if (branches.error) return <ErrorBox error={branches.error} />
  if (outlets.error) return <ErrorBox error={outlets.error} />

  const defaultBranch = branches.data?.find((b) => b.isDefault) ?? branches.data?.[0]

  return (
    <>
      <PageHeader
        title="Branches & outlets"
        description="A branch is a property; outlets are the places that sell inside it."
        actions={can && (
          <>
            <Button variant="outline" onClick={() => setBranchEdit({ form: { code: '', name: '', address: '', phone: '', email: '', isActive: true, isDefault: false } })}><Plus /> Branch</Button>
            <Button onClick={() => setOutletEdit({ form: { branchId: defaultBranch?.id ?? '', code: '', name: '', type: 'Restaurant', isActive: true, trackTables: true, sendToKitchen: true, sortOrder: 0 } })}><Plus /> Outlet</Button>
          </>
        )}
      />

      {branches.data?.map((b) => (
        <section key={b.id} className="mb-8">
          <div className="mb-2 flex items-center gap-2">
            <h2 className="text-lg font-semibold">{b.name}</h2>
            <Badge variant="secondary">{b.code}</Badge>
            {b.isDefault && <Badge variant="accent">Default</Badge>}
            {!b.isActive && <Badge variant="destructive">Inactive</Badge>}
            {can && (
              <Button variant="ghost" size="sm" onClick={() => setBranchEdit({ id: b.id, form: { code: b.code, name: b.name, address: b.address ?? '', phone: b.phone ?? '', email: b.email ?? '', isActive: b.isActive, isDefault: b.isDefault } })}><Pencil /> Edit</Button>
            )}
          </div>
          <Table>
            <THead><TR><TH>Code</TH><TH>Outlet</TH><TH>Type</TH><TH>Tables</TH><TH>Kitchen tickets</TH><TH>Terminals</TH><TH>Status</TH><TH /></TR></THead>
            <TBody>
              {outlets.data?.filter((o) => o.branchId === b.id).map((o) => (
                <TR key={o.id}>
                  <TD className="font-mono text-xs">{o.code}</TD>
                  <TD className="font-medium">{o.name}</TD>
                  <TD>{o.type}</TD>
                  <TD>{o.trackTables ? 'Yes' : '—'}</TD>
                  <TD>{o.sendToKitchen ? 'Yes' : '—'}</TD>
                  <TD>{o.terminalCount}</TD>
                  <TD>{o.isActive ? <Badge variant="success">Active</Badge> : <Badge variant="destructive">Inactive</Badge>}</TD>
                  <TD className="text-right">
                    {can && <Button variant="ghost" size="sm" onClick={() => setOutletEdit({ id: o.id, form: { branchId: o.branchId, code: o.code, name: o.name, type: o.type, isActive: o.isActive, trackTables: o.trackTables, sendToKitchen: o.sendToKitchen, sortOrder: o.sortOrder } })}><Pencil /></Button>}
                  </TD>
                </TR>
              ))}
              {outlets.data?.filter((o) => o.branchId === b.id).length === 0 && <EmptyRow colSpan={8}>No outlets in this branch.</EmptyRow>}
            </TBody>
          </Table>
        </section>
      ))}

      {/* Branch dialog */}
      <Dialog open={!!branchEdit} onOpenChange={(o) => !o && setBranchEdit(null)}>
        {branchEdit && (
          <DialogContent title={branchEdit.id ? 'Edit branch' : 'New branch'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); saveBranch.mutate(branchEdit) }}>
              <div className="grid grid-cols-3 gap-3">
                <Field label="Code"><Input placeholder="Automatic" value={branchEdit.form.code} disabled={!!branchEdit.id} onChange={(e) => setBranchEdit({ ...branchEdit, form: { ...branchEdit.form, code: e.target.value.toUpperCase() } })} maxLength={16} /></Field>
                <Field label="Name" className="col-span-2"><Input value={branchEdit.form.name} onChange={(e) => setBranchEdit({ ...branchEdit, form: { ...branchEdit.form, name: e.target.value } })} required /></Field>
              </div>
              <Field label="Address"><Input value={branchEdit.form.address} onChange={(e) => setBranchEdit({ ...branchEdit, form: { ...branchEdit.form, address: e.target.value } })} /></Field>
              <div className="grid grid-cols-2 gap-3">
                <Field label="Phone"><Input value={branchEdit.form.phone} onChange={(e) => setBranchEdit({ ...branchEdit, form: { ...branchEdit.form, phone: e.target.value } })} /></Field>
                <Field label="Email"><Input value={branchEdit.form.email} onChange={(e) => setBranchEdit({ ...branchEdit, form: { ...branchEdit.form, email: e.target.value } })} /></Field>
              </div>
              <SwitchField label="Active" checked={branchEdit.form.isActive} onCheckedChange={(v) => setBranchEdit({ ...branchEdit, form: { ...branchEdit.form, isActive: v } })} />
              <SwitchField label="Default branch" checked={branchEdit.form.isDefault} onCheckedChange={(v) => setBranchEdit({ ...branchEdit, form: { ...branchEdit.form, isDefault: v } })} />
              <DialogFooter><Button type="submit" loading={saveBranch.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>

      {/* Outlet dialog */}
      <Dialog open={!!outletEdit} onOpenChange={(o) => !o && setOutletEdit(null)}>
        {outletEdit && (
          <DialogContent title={outletEdit.id ? 'Edit outlet' : 'New outlet'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); saveOutlet.mutate(outletEdit) }}>
              <Field label="Branch">
                <Select value={outletEdit.form.branchId} onChange={(e) => setOutletEdit({ ...outletEdit, form: { ...outletEdit.form, branchId: e.target.value } })} required disabled={!!outletEdit.id}>
                  {branches.data?.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}
                </Select>
              </Field>
              <div className="grid grid-cols-3 gap-3">
                <Field label="Code"><Input placeholder="Automatic" value={outletEdit.form.code} disabled={!!outletEdit.id} onChange={(e) => setOutletEdit({ ...outletEdit, form: { ...outletEdit.form, code: e.target.value.toUpperCase() } })} maxLength={16} /></Field>
                <Field label="Name" className="col-span-2"><Input value={outletEdit.form.name} onChange={(e) => setOutletEdit({ ...outletEdit, form: { ...outletEdit.form, name: e.target.value } })} required /></Field>
              </div>
              <div className="grid grid-cols-2 gap-3">
                <Field label="Type">
                  <Select value={outletEdit.form.type} onChange={(e) => setOutletEdit({ ...outletEdit, form: { ...outletEdit.form, type: e.target.value as OutletType } })}>
                    {OUTLET_TYPES.map((t) => <option key={t} value={t}>{t}</option>)}
                  </Select>
                </Field>
                <Field label="Sort order"><Input type="number" value={outletEdit.form.sortOrder} onChange={(e) => setOutletEdit({ ...outletEdit, form: { ...outletEdit.form, sortOrder: Number(e.target.value) } })} /></Field>
              </div>
              <SwitchField label="Track tables" hint="Floor plan, table status, split bills" checked={outletEdit.form.trackTables} onCheckedChange={(v) => setOutletEdit({ ...outletEdit, form: { ...outletEdit.form, trackTables: v } })} />
              <SwitchField label="Send tickets to kitchen/bar" checked={outletEdit.form.sendToKitchen} onCheckedChange={(v) => setOutletEdit({ ...outletEdit, form: { ...outletEdit.form, sendToKitchen: v } })} />
              <SwitchField label="Active" checked={outletEdit.form.isActive} onCheckedChange={(v) => setOutletEdit({ ...outletEdit, form: { ...outletEdit.form, isActive: v } })} />
              <DialogFooter>{outletEdit.id && can && <RemoveButton kind="outlet" id={outletEdit.id} name={outletEdit.form.name} invalidate={[['outlets'], ['branches'], ['terminals']]} onDone={() => setOutletEdit(null)} />}<Button type="submit" loading={saveOutlet.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}
