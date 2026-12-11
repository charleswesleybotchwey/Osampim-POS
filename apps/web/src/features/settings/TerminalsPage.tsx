import { SetupLink } from '@/components/SetupLink'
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
import { BAUDS, SCALE_PROTOCOLS, type LabelLanguage, type ScaleProtocol, type TerminalHardware } from '@/lib/hardware'
import { isDesktopApp } from '@/lib/printer'
import { ConnectDeviceButton, JoinRequestsPanel } from './JoinRequests'
import { RemoveButton } from '@/components/RemoveButton'

/** Devices send a heartbeat every minute; three missed beats means the device is off or cut off. */
const isOnline = (t: Terminal) => !!t.lastSeenAt && Date.now() - new Date(t.lastSeenAt).getTime() < 3 * 60_000

type Form = { outletId: string; code: string; name: string; isActive: boolean; receiptPrinter: string; allowOffline: boolean; hardware: TerminalHardware }

const NO_HARDWARE: TerminalHardware = { labelPrinter: '', labelLanguage: 'tspl', labelWidthMm: 50, labelHeightMm: 30, scalePort: '', scaleBaud: 9600, scaleProtocol: 'continuous', polePort: '', poleBaud: 9600, customerScreen: false, lockEncoder: false }
const hardwareForm = (h?: TerminalHardware | null): TerminalHardware => ({ ...NO_HARDWARE, ...(h ?? {}), labelPrinter: h?.labelPrinter ?? '', scalePort: h?.scalePort ?? '', polePort: h?.polePort ?? '',
  labelLanguage: h?.labelLanguage ?? 'tspl', scaleBaud: h?.scaleBaud ?? 9600, scaleProtocol: h?.scaleProtocol ?? 'continuous', poleBaud: h?.poleBaud ?? 9600, labelWidthMm: h?.labelWidthMm ?? 50, labelHeightMm: h?.labelHeightMm ?? 30 })

/** Sprint 5.3 — the till's other hardware. Serial ports and the lock encoder need the desktop app on that PC. */
function HardwareFields({ value, onChange }: { value: TerminalHardware; onChange: (h: TerminalHardware) => void }) {
  const set = (p: Partial<TerminalHardware>) => onChange({ ...value, ...p })
  const [ports, setPorts] = useState<string[] | null>(null)
  const listPorts = async () => {
    if (!isDesktopApp()) { toast.info('Open this page in the desktop app on that till to see its ports.'); return }
    try { const { invoke } = await import('@tauri-apps/api/core'); setPorts(await invoke<string[]>('serial_ports')) } catch (e) { toast.error(String(e)) }
  }
  return (
    <details className="rounded-lg border p-3" open={!!(value.labelPrinter || value.scalePort || value.polePort || value.customerScreen || value.lockEncoder)}>
      <summary className="cursor-pointer text-sm font-semibold">Other hardware on this till</summary>
      <div className="mt-3 space-y-3">
        <div className="grid gap-3 sm:grid-cols-[1fr_7rem]">
          <Field label="Label printer" hint="Like the receipt printer: TCP:10.0.0.9 or the Windows printer name"><Input value={value.labelPrinter ?? ''} onChange={(e) => set({ labelPrinter: e.target.value })} /></Field>
          <Field label="Language"><Select value={value.labelLanguage ?? 'tspl'} onChange={(e) => set({ labelLanguage: e.target.value as LabelLanguage })}><option value="tspl">TSPL</option><option value="zpl">ZPL (Zebra)</option></Select></Field>
        </div>
        {value.labelPrinter && <div className="grid grid-cols-2 gap-3">
          <Field label="Label width (mm)"><Input type="number" min={20} max={120} value={value.labelWidthMm ?? 50} onChange={(e) => set({ labelWidthMm: Number(e.target.value) })} /></Field>
          <Field label="Label height (mm)"><Input type="number" min={10} max={200} value={value.labelHeightMm ?? 30} onChange={(e) => set({ labelHeightMm: Number(e.target.value) })} /></Field>
        </div>}
        <div className="grid gap-3 sm:grid-cols-3">
          <Field label="Scale port" hint="COM3, /dev/ttyUSB0"><Input value={value.scalePort ?? ''} onChange={(e) => set({ scalePort: e.target.value })} /></Field>
          <Field label="Speed"><Select value={value.scaleBaud ?? 9600} onChange={(e) => set({ scaleBaud: Number(e.target.value) })}>{BAUDS.map((b) => <option key={b} value={b}>{b}</option>)}</Select></Field>
          <Field label="The scale…"><Select value={value.scaleProtocol ?? 'continuous'} onChange={(e) => set({ scaleProtocol: e.target.value as ScaleProtocol })}>{SCALE_PROTOCOLS.map((p) => <option key={p.value} value={p.value}>{p.label}</option>)}</Select></Field>
        </div>
        <div className="grid gap-3 sm:grid-cols-3">
          <Field label="Pole display port" hint="Two-line display at the counter"><Input value={value.polePort ?? ''} onChange={(e) => set({ polePort: e.target.value })} /></Field>
          <Field label="Speed"><Select value={value.poleBaud ?? 9600} onChange={(e) => set({ poleBaud: Number(e.target.value) })}>{BAUDS.map((b) => <option key={b} value={b}>{b}</option>)}</Select></Field>
          <div className="flex items-end"><Button type="button" variant="outline" size="sm" onClick={listPorts}>Ports on this PC</Button></div>
        </div>
        {ports && <p className="text-xs text-muted-foreground">{ports.length ? `Serial ports here: ${ports.join(', ')}` : 'No serial ports found on this PC.'}</p>}
        <SwitchField label="Customer screen" hint="A second screen facing the customer shows the order and the change" checked={value.customerScreen} onCheckedChange={(v) => set({ customerScreen: v })} />
        <SwitchField label="Room-lock encoder" hint="The lock vendor's encoder is set up on this PC (lock-encoder.json)" checked={value.lockEncoder} onCheckedChange={(v) => set({ lockEncoder: v })} />
      </div>
    </details>
  )
}
type Created = { terminal: Terminal; deviceKey: string }

export function TerminalsPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('org.terminals.manage'))
  const outlets = useQuery({ queryKey: ['outlets'], queryFn: () => get<Outlet[]>('/api/outlets') })
  const terminals = useQuery({ queryKey: ['terminals'], queryFn: () => get<Terminal[]>('/api/terminals'), refetchInterval: 30_000 })
  const [edit, setEdit] = useState<{ id?: string; form: Form } | null>(null)
  const [created, setCreated] = useState<Created | null>(null)

  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: Form }): Promise<Created | Terminal> => {
      const h = form.hardware
      const body = { ...form, hardware: { ...h, labelPrinter: h.labelPrinter?.trim() || null, scalePort: h.scalePort?.trim() || null, polePort: h.polePort?.trim() || null } }
      return id ? put<Terminal>(`/api/terminals/${id}`, body) : post<Created>('/api/terminals', body)
    },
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
        description="Every till, tablet or phone that sells or works here. New devices ask to join and you approve them; nobody types keys."
        actions={can && <div className="flex gap-2"><ConnectDeviceButton /><Button onClick={() => setEdit({ form: { outletId: outlets.data?.[0]?.id ?? '', code: '', name: '', isActive: true, receiptPrinter: '', allowOffline: true, hardware: hardwareForm() } })}><Plus /> Terminal</Button></div>}
      />
      {can && <JoinRequestsPanel outlets={outlets.data ?? []} terminals={terminals.data ?? []} />}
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
                    <Button variant="ghost" size="sm" onClick={() => setEdit({ id: t.id, form: { outletId: t.outletId, code: t.code, name: t.name, isActive: t.isActive, receiptPrinter: t.receiptPrinter ?? '', allowOffline: t.allowOffline, hardware: hardwareForm(t.hardware) } })}><Pencil /></Button>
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
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <Field label="Outlet" action={<SetupLink to="/settings/outlets" missing={outlets.data?.length === 0}>{outlets.data?.length === 0 ? 'Add an outlet first' : 'Add an outlet'}</SetupLink>}>
                <Select value={edit.form.outletId} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, outletId: e.target.value } })} required>
                  {outlets.data?.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}
                </Select>
              </Field>
              <div className="grid grid-cols-3 gap-3">
                <Field label="Code" hint="Prefixes offline receipts"><Input placeholder="Automatic" value={edit.form.code} disabled={!!edit.id} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, code: e.target.value.toUpperCase() } })} maxLength={16} /></Field>
                <Field label="Name" className="col-span-2"><Input value={edit.form.name} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, name: e.target.value } })} required /></Field>
              </div>
              <Field label="Receipt printer" hint="Printer name (desktop) or IP address (network printer)"><Input value={edit.form.receiptPrinter} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, receiptPrinter: e.target.value } })} /></Field>
              <HardwareFields value={edit.form.hardware} onChange={(h) => setEdit({ ...edit, form: { ...edit.form, hardware: h } })} />
              <SwitchField label="Allow offline sales" checked={edit.form.allowOffline} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, allowOffline: v } })} />
              <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, isActive: v } })} />
              <DialogFooter>{edit.id && can && <RemoveButton kind="terminal" id={edit.id} name={`${edit.form.code} ${edit.form.name}`} invalidate={[['terminals'], ['outlets']]} onDone={() => setEdit(null)} />}<Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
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
