import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Check, Fingerprint, Pencil, Power, RefreshCw, Trash2, Users } from 'lucide-react'
import { del, get, post, put } from '@/lib/api'
import { formatDateTime } from '@/lib/utils'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import type { Clock, ClockCommand, ClockStaff, Punch, SyncResult } from './types'

const OUTCOME: Record<string, { label: string; variant: 'success' | 'secondary' | 'warning' | 'destructive' }> = {
  recorded: { label: 'Recorded', variant: 'success' }, repeat: { label: 'Repeat', variant: 'secondary' },
  unknown: { label: 'Unknown person', variant: 'warning' }, old: { label: 'Before Osampim', variant: 'secondary' }, pending: { label: 'Waiting', variant: 'secondary' },
}

function ClockStatus({ c }: { c: Clock }) {
  if (c.status === 'Pending') return <Badge variant="warning">Waiting to be accepted</Badge>
  if (c.status === 'Disabled') return <Badge variant="destructive">Turned off</Badge>
  return c.online ? <Badge variant="success">Online</Badge> : <Badge variant="secondary">Offline</Badge>
}

/** Settings → Devices: ZKTeco time clocks that push punches to Osampim, and the clock numbers staff are enrolled under. */
export function DevicesPage() {
  const qc = useQueryClient()
  const clocks = useQuery({ queryKey: ['clocks'], queryFn: () => get<Clock[]>('/api/devices/clocks'), refetchInterval: 30_000 })
  const staff = useQuery({ queryKey: ['clock-staff'], queryFn: () => get<ClockStaff[]>('/api/devices/staff') })
  const [day, setDay] = useState(() => new Date().toLocaleDateString('en-CA'))
  const punches = useQuery({ queryKey: ['clock-punches', day], queryFn: () => get<Punch[]>('/api/devices/punches', { day }), refetchInterval: 30_000 })
  const branches = useQuery({ queryKey: ['branches'], queryFn: () => get<{ id: string; name: string }[]>('/api/branches') })
  const [edit, setEdit] = useState<{ clock: Clock; name: string; branchId: string; lockToIp: boolean } | null>(null)
  const [commandsOf, setCommandsOf] = useState<Clock | null>(null)
  const [pinFor, setPinFor] = useState<{ s: ClockStaff; pin: string } | null>(null)
  const refresh = () => { qc.invalidateQueries({ queryKey: ['clocks'] }); qc.invalidateQueries({ queryKey: ['clock-staff'] }) }
  const onError = (e: Error) => toast.error(e.message)

  const accept = useMutation({ mutationFn: (id: string) => post(`/api/devices/clocks/${id}/accept`), onSuccess: () => { refresh(); toast.success('Clock accepted: it can now send punches') }, onError })
  const disable = useMutation({ mutationFn: (id: string) => post(`/api/devices/clocks/${id}/disable`), onSuccess: refresh, onError })
  const remove = useMutation({ mutationFn: (id: string) => del(`/api/devices/clocks/${id}`), onSuccess: refresh, onError })
  const save = useMutation({
    mutationFn: () => put(`/api/devices/clocks/${edit!.clock.id}`, { name: edit!.name, branchId: edit!.branchId, lockToIp: edit!.lockToIp }),
    onSuccess: () => { refresh(); setEdit(null); toast.success('Saved') }, onError,
  })
  const sync = useMutation({
    mutationFn: () => post<SyncResult>('/api/devices/staff/sync'),
    onSuccess: (r) => { refresh(); toast.success(r.clocks === 0 ? `${r.pinsGiven} clock number(s) given. Accept a clock to send the staff list to it.` : `${r.pinsGiven} clock number(s) given; ${r.queued} name(s) and ${r.removed} removal(s) queued for ${r.clocks} clock(s).`) }, onError,
  })
  const setPin = useMutation({
    mutationFn: () => put(`/api/devices/staff/${encodeURIComponent(pinFor!.s.employeeNumber)}/pin`, { pin: Number(pinFor!.pin) }),
    onSuccess: () => { refresh(); setPinFor(null); toast.success('Clock number saved') }, onError,
  })

  if (clocks.isLoading) return <Loading />
  if (clocks.error) return <ErrorBox error={clocks.error} />
  const list = clocks.data ?? []
  const branchName = (id?: string | null) => branches.data?.find((b) => b.id === id)?.name ?? ''

  return (
    <div className="space-y-8">
      <section>
        <PageHeader title="Time clocks" description="Fingerprint and face clocks (ZKTeco and compatible) send punches here as they happen. Punches become clock-ins and clock-outs under People → Attendance, with the usual lateness and overtime rules." />
        <details className="mb-4 rounded-lg border bg-secondary/40 p-3 text-sm">
          <summary className="cursor-pointer font-medium">Connecting a clock</summary>
          <ol className="mt-2 list-decimal space-y-1 pl-5 text-muted-foreground">
            <li>On the clock: Menu → Comm. → Cloud Server Setting. Server address: this server's address on your network; port: the port Osampim runs on; HTTPS off unless your server has a certificate.</li>
            <li>Within a minute the clock appears below as waiting. Check its serial number (on the label or under System Info) and accept it.</li>
            <li>Press "Send staff to clocks". Each person gets a clock number; enrol their finger or face on the clock under that number.</li>
          </ol>
        </details>
        <Table>
          <THead><TR><TH>Clock</TH><TH>Branch</TH><TH>Status</TH><TH>Last in touch</TH><TH className="text-right">Punches</TH><TH>Waiting</TH><TH /></TR></THead>
          <TBody>
            {list.map((c) => (
              <TR key={c.id}>
                <TD><div className="font-medium">{c.name}</div><div className="font-mono text-xs text-muted-foreground">{c.serialNumber}</div></TD>
                <TD>{c.branchName}</TD>
                <TD><ClockStatus c={c} />{c.lockToIp && <div className="mt-0.5 text-xs text-muted-foreground">Only from {c.allowedIp ?? 'its address'}</div>}</TD>
                <TD className="text-sm">{formatDateTime(c.lastSeenAt)}<div className="text-xs text-muted-foreground">{c.lastIp}</div></TD>
                <TD className="text-right tabular-nums">{c.punchCount}<div className="text-xs text-muted-foreground">{c.lastPunchAt ? formatDateTime(c.lastPunchAt) : ''}</div></TD>
                <TD>{c.commandsWaiting > 0 ? <button className="underline" onClick={() => setCommandsOf(c)}>{c.commandsWaiting} to send</button> : <button className="text-muted-foreground underline" onClick={() => setCommandsOf(c)}>None</button>}</TD>
                <TD className="whitespace-nowrap text-right">
                  {c.status !== 'Active' && <Button size="sm" onClick={() => accept.mutate(c.id)} loading={accept.isPending && accept.variables === c.id}><Check /> Accept</Button>}
                  {c.status === 'Active' && <Button size="sm" variant="ghost" title="Turn off" onClick={() => { if (confirm(`Turn off ${c.name}? It will no longer be able to send punches.`)) disable.mutate(c.id) }}><Power /></Button>}
                  <Button size="sm" variant="ghost" title="Edit" onClick={() => setEdit({ clock: c, name: c.name, branchId: c.branchId, lockToIp: c.lockToIp })}><Pencil /></Button>
                  {c.status !== 'Active' && c.punchCount === 0 && <Button size="sm" variant="ghost" title="Remove" onClick={() => { if (confirm(`Remove ${c.name}?`)) remove.mutate(c.id) }}><Trash2 /></Button>}
                </TD>
              </TR>
            ))}
            {list.length === 0 && <EmptyRow colSpan={7}><Fingerprint className="mx-auto mb-1 h-6 w-6 opacity-50" />No clock has been in touch yet. Point a clock at this server (see "Connecting a clock").</EmptyRow>}
          </TBody>
        </Table>
      </section>

      <section>
        <PageHeader title="Staff on the clocks" description="Clocks know people by a number. Staff numbers become clock numbers where they can (EMP0012 → 12). Someone already enrolled under another number can be matched to it."
          actions={<Button onClick={() => sync.mutate()} loading={sync.isPending}><Users /> Send staff to clocks</Button>} />
        {staff.isLoading ? <Loading /> : staff.error ? <ErrorBox error={staff.error} /> : (
          <Table>
            <THead><TR><TH>Staff no.</TH><TH>Name</TH><TH>Branch</TH><TH>Clock no.</TH><TH /></TR></THead>
            <TBody>
              {staff.data?.map((s) => (
                <TR key={s.employeeNumber} className={s.active ? '' : 'opacity-60'}>
                  <TD className="font-mono text-xs">{s.employeeNumber}</TD>
                  <TD>{s.name}{!s.active && <Badge variant="secondary" className="ml-2">Left: removed from clocks</Badge>}</TD>
                  <TD>{branchName(s.branchId)}</TD>
                  <TD className="tabular-nums">{s.pin ?? <span className="text-muted-foreground">Not yet</span>}</TD>
                  <TD className="text-right">{s.active && <Button size="sm" variant="ghost" onClick={() => setPinFor({ s, pin: s.pin ? String(s.pin) : '' })}><Pencil /> Number</Button>}</TD>
                </TR>
              ))}
              {staff.data?.length === 0 && <EmptyRow colSpan={5}>No active staff under People.</EmptyRow>}
            </TBody>
          </Table>
        )}
      </section>

      <section>
        <PageHeader title="Punches" description="Every punch the clocks sent, kept once. Unknown person: the clock number is not matched to anyone yet."
          actions={<div className="flex items-center gap-2"><Input type="date" className="w-40" value={day} onChange={(e) => setDay(e.target.value)} /><Button variant="outline" size="sm" onClick={() => punches.refetch()}><RefreshCw /></Button></div>} />
        {punches.isLoading ? <Loading /> : punches.error ? <ErrorBox error={punches.error} /> : (
          <Table>
            <THead><TR><TH>Time</TH><TH>Clock</TH><TH>Clock no.</TH><TH>Person</TH><TH>Result</TH></TR></THead>
            <TBody>
              {punches.data?.map((p) => {
                const o = OUTCOME[p.outcome] ?? { label: p.outcome, variant: 'secondary' as const }
                return (
                  <TR key={p.id}>
                    <TD className="whitespace-nowrap">{new Date(p.punchedAt).toLocaleTimeString('en-GH', { hour: '2-digit', minute: '2-digit' })}</TD>
                    <TD>{p.clockName}</TD>
                    <TD className="tabular-nums">{p.pin}</TD>
                    <TD>{p.name ? <>{p.name} <span className="font-mono text-xs text-muted-foreground">{p.employeeNumber}</span></> : '—'}</TD>
                    <TD><Badge variant={o.variant}>{o.label}</Badge></TD>
                  </TR>
                )
              })}
              {punches.data?.length === 0 && <EmptyRow colSpan={5}>No punches on this day.</EmptyRow>}
            </TBody>
          </Table>
        )}
      </section>

      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={`Clock ${edit.clock.serialNumber}`}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
              <Field label="Name"><Input value={edit.name} maxLength={128} onChange={(e) => setEdit({ ...edit, name: e.target.value })} required /></Field>
              <Field label="Branch" hint="Staff of this branch are sent to this clock">
                <Select value={edit.branchId} onChange={(e) => setEdit({ ...edit, branchId: e.target.value })}>{branches.data?.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</Select>
              </Field>
              <SwitchField label="Only accept it from its current address" hint={`Refuse calls claiming to be this clock from anywhere but ${edit.clock.allowedIp ?? edit.clock.lastIp ?? 'its address'}. Give the clock a fixed address first.`}
                checked={edit.lockToIp} onCheckedChange={(v) => setEdit({ ...edit, lockToIp: v })} />
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>

      <Dialog open={!!pinFor} onOpenChange={(o) => !o && setPinFor(null)}>
        {pinFor && (
          <DialogContent title={`Clock number for ${pinFor.s.name}`} description="Use the number they are already enrolled under on the clocks, if any.">
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); setPin.mutate() }}>
              <Field label="Clock number"><Input type="number" min={1} max={99999999} value={pinFor.pin} onChange={(e) => setPinFor({ ...pinFor, pin: e.target.value })} required /></Field>
              <DialogFooter><Button type="submit" loading={setPin.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>

      <CommandsDialog clock={commandsOf} onClose={() => setCommandsOf(null)} />
    </div>
  )
}

function CommandsDialog({ clock, onClose }: { clock: Clock | null; onClose: () => void }) {
  const q = useQuery({ queryKey: ['clock-commands', clock?.id], enabled: !!clock, queryFn: () => get<ClockCommand[]>(`/api/devices/clocks/${clock!.id}/commands`) })
  return (
    <Dialog open={!!clock} onOpenChange={(o) => !o && onClose()}>
      {clock && (
        <DialogContent title={`Sent to ${clock.name}`} description="Clocks collect these the next time they call in (every few seconds when online)." className="max-w-2xl">
          {q.isLoading ? <Loading /> : (
            <Table>
              <THead><TR><TH>#</TH><TH>What</TH><TH>Status</TH><TH>When</TH></TR></THead>
              <TBody>
                {q.data?.map((c) => (
                  <TR key={c.id}>
                    <TD className="tabular-nums">{c.seq}</TD>
                    <TD className="text-xs">{c.command.startsWith('DATA DELETE') ? 'Remove ' : 'Add '}{c.command.match(/PIN=(\d+)/)?.[1] ? `no. ${c.command.match(/PIN=(\d+)/)![1]}` : ''}{c.command.match(/Name=([^\t]*)/)?.[1] ? ` · ${c.command.match(/Name=([^\t]*)/)![1]}` : ''}</TD>
                    <TD><Badge variant={c.status === 'Done' ? 'success' : c.status === 'Failed' ? 'destructive' : 'secondary'}>{c.status === 'Queued' ? 'Waiting' : c.status}</Badge></TD>
                    <TD className="text-xs">{formatDateTime(c.doneAt ?? c.sentAt ?? c.createdAt)}</TD>
                  </TR>
                ))}
                {q.data?.length === 0 && <EmptyRow colSpan={4}>Nothing sent yet.</EmptyRow>}
              </TBody>
            </Table>
          )}
        </DialogContent>
      )}
    </Dialog>
  )
}
