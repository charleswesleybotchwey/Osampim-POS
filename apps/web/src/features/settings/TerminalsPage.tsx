import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Pencil, KeyRound, Copy } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import type { Outlet, Terminal } from './types'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { SwitchField } from '@/components/ui/switch'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { useSession } from '@/stores/session'
import { formatDateTime } from '@/lib/utils'

/** Devices send a heartbeat every minute; three missed beats means the device is off or cut off. */
const isOnline = (t: Terminal) => !!t.lastSeenAt && Date.now() - new Date(t.lastSeenAt).getTime() < 3 * 60_000

type Form = { outletId: string; code: string; name: string; isActive: boolean; receiptPrinter: string; allowOffline: boolean }
type Created = { terminal: Terminal; deviceKey: string }

export function TerminalsPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('org.terminals.manage'))
  const outlets = useQuery({ queryKey: ['outlets'], queryFn: () => get<Outlet[]>('/api/outlets') })
  const terminals = useQuery({ queryKey: ['terminals'], queryFn: () => get<Terminal[]>('/api/terminals'), refetchInterval: 30_000 })
  const [edit, setEdit] = useState<{ id?: string; form: Form } | null>(null)
  const [created, setCreated] = useState<Created | null>(null)

  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: Form }): Promise<Created | Terminal> => (id ? put<Terminal>(`/api/terminals/${id}`, form) : post<Created>('/api/terminals', form)),
    onSuccess: (res, vars) => {
      qc.invalidateQueries({ queryKey: ['terminals'] }); qc.invalidateQueries({ queryKey: ['outlets'] }); setEdit(null)
      if (!vars.id && 'deviceKey' in res) setCreated(res); else toast.success('Terminal saved')
    },
    onError: (e) => toast.error(e.message),
  })
  const rotate = useMutation({
    mutationFn: (id: string) => post<Created>(`/api/terminals/${id}/rotate-key`),
    onSuccess: (res) => setCreated(res),
    onError: (e) => toast.error(e.message),
  })

  if (outlets.isLoading || terminals.isLoading) return <Loading />
  if (terminals.error) return <ErrorBox error={terminals.error} />

  return (
    <>
      <PageHeader
        title="Terminals"
        description="Every POS PC, tablet or phone is registered once with a device key. The key is shown only when created."
        actions={can && <Button onClick={() => setEdit({ form: { outletId: outlets.data?.[0]?.id ?? '', code: '', name: '', isActive: true, receiptPrinter: '', allowOffline: true } })}><Plus /> Terminal</Button>}
      />
      <Table>
        <THead><TR><TH>Code</TH><TH>Name</TH><TH>Outlet</TH><TH>Connection</TH><TH>Sync</TH><TH>Platform</TH><TH>Offline</TH><TH>Status</TH><TH /></TR></THead>
        <TBody>
          {terminals.data?.map((t) => (
            <TR key={t.id}>
              <TD className="font-mono text-xs">{t.code}</TD>
              <TD className="font-medium">{t.name}</TD>
              <TD>{t.outletName}</TD>
              <TD>
                {isOnline(t) ? <Badge variant="success">Online</Badge> : <Badge variant="secondary">Offline</Badge>}
                <div className="mt-0.5 text-xs text-muted-foreground">{formatDateTime(t.lastSeenAt)}{t.lastIpAddress ? ` · ${t.lastIpAddress}` : ''}</div>
              </TD>
              <TD>
                {t.failedOperations > 0 ? <Badge variant="destructive">{t.failedOperations} refused</Badge> : t.pendingOperations > 0 ? <Badge variant="warning">{t.pendingOperations} waiting</Badge> : <Badge variant="success">Up to date</Badge>}
                <div className="mt-0.5 text-xs text-muted-foreground">{t.lastSyncAt ? `Last sync ${formatDateTime(t.lastSyncAt)}` : 'No sync yet'}</div>
              </TD>
              <TD>{t.platform ?? '—'}{t.appVersion ? ` ${t.appVersion}` : ''}</TD>
              <TD>{t.allowOffline ? 'Allowed' : 'No'}</TD>
              <TD>{t.isActive ? <Badge variant="success">Active</Badge> : <Badge variant="destructive">Inactive</Badge>}</TD>
              <TD className="text-right whitespace-nowrap">
                {can && (
                  <>
                    <Button variant="ghost" size="sm" title="New device key" onClick={() => { if (confirm('Rotate the device key? The device must be set up again.')) rotate.mutate(t.id) }}><KeyRound /></Button>
                    <Button variant="ghost" size="sm" onClick={() => setEdit({ id: t.id, form: { outletId: t.outletId, code: t.code, name: t.name, isActive: t.isActive, receiptPrinter: t.receiptPrinter ?? '', allowOffline: t.allowOffline } })}><Pencil /></Button>
                  </>
                )}
              </TD>
            </TR>
          ))}
          {terminals.data?.length === 0 && <EmptyRow colSpan={9}>No terminals registered.</EmptyRow>}
        </TBody>
      </Table>

      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit terminal' : 'New terminal'}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <Field label="Outlet">
                <Select value={edit.form.outletId} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, outletId: e.target.value } })} required>
                  {outlets.data?.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}
                </Select>
              </Field>
              <div className="grid grid-cols-3 gap-3">
                <Field label="Code" hint="Prefixes offline receipts"><Input value={edit.form.code} disabled={!!edit.id} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, code: e.target.value.toUpperCase() } })} required maxLength={16} /></Field>
                <Field label="Name" className="col-span-2"><Input value={edit.form.name} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, name: e.target.value } })} required /></Field>
              </div>
              <Field label="Receipt printer" hint="Printer name (desktop) or IP address (network printer)"><Input value={edit.form.receiptPrinter} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, receiptPrinter: e.target.value } })} /></Field>
              <SwitchField label="Allow offline sales" checked={edit.form.allowOffline} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, allowOffline: v } })} />
              <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, isActive: v } })} />
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>

      <Dialog open={!!created} onOpenChange={(o) => !o && setCreated(null)}>
        {created && (
          <DialogContent title="Device key" description="Enter this key on the device (Set up this device). It will not be shown again.">
            <div className="rounded-lg border bg-muted p-4 text-center font-mono text-lg tracking-widest break-all">{created.deviceKey}</div>
            <div className="text-sm text-muted-foreground">{created.terminal.code} · {created.terminal.name} · {created.terminal.outletName}</div>
            <DialogFooter>
              <Button variant="outline" onClick={() => { navigator.clipboard?.writeText(created.deviceKey); toast.success('Copied') }}><Copy /> Copy</Button>
              <Button onClick={() => setCreated(null)}>Done</Button>
            </DialogFooter>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}
