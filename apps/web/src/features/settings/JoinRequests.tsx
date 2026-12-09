import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Check, Monitor, QrCode, Smartphone, X } from 'lucide-react'
import { get, post } from '@/lib/api'
import type { Outlet, Terminal } from './types'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { QrImage } from '@/features/hr/shared'
import { formatDateTime } from '@/lib/utils'

export interface JoinRequest { id: string; code: string; deviceName: string; platform: string; ipAddress?: string | null; requestedAt: string }

/** Sprint 5.4 — devices waiting to join. Each shows the same four-letter code as the device's own screen, so the right one is approved. */
export function JoinRequestsPanel({ outlets, terminals }: { outlets: Outlet[]; terminals: Terminal[] }) {
  const qc = useQueryClient()
  const list = useQuery({ queryKey: ['join-requests'], queryFn: () => get<JoinRequest[]>('/api/terminals/join-requests'), refetchInterval: 4000 })
  const [approving, setApproving] = useState<{ req: JoinRequest; outletId: string; terminalId: string; name: string } | null>(null)

  const approve = useMutation({
    mutationFn: (a: NonNullable<typeof approving>) =>
      post<Terminal>(`/api/terminals/join-requests/${a.req.id}/approve`, { outletId: a.outletId, terminalId: a.terminalId || null, name: a.name }),
    onSuccess: (t) => {
      toast.success(`${t.code} · ${t.name} can now sign in`)
      setApproving(null)
      qc.invalidateQueries({ queryKey: ['join-requests'] }); qc.invalidateQueries({ queryKey: ['terminals'] }); qc.invalidateQueries({ queryKey: ['outlets'] })
    },
    onError: (e) => toast.error(e.message),
  })
  const decline = useMutation({
    mutationFn: (id: string) => post(`/api/terminals/join-requests/${id}/decline`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['join-requests'] }),
    onError: (e) => toast.error(e.message),
  })

  if (!list.data?.length) return null
  return (
    <>
      <Card className="mb-5 border-warning/50 p-4 sm:p-5">
        <h2 className="mb-3 text-base font-bold">Waiting to join</h2>
        <div className="divide-y">
          {list.data.map((r) => (
            <div key={r.id} className="flex flex-wrap items-center gap-3 py-3 first:pt-0 last:pb-0">
              <div className="flex h-11 w-11 shrink-0 items-center justify-center rounded-xl bg-primary/15 text-primary">
                {r.platform === 'windows' ? <Monitor className="h-5 w-5" /> : <Smartphone className="h-5 w-5" />}
              </div>
              <div className="min-w-0 flex-1">
                <div className="font-semibold">{r.deviceName}</div>
                <div className="text-xs text-muted-foreground">{formatDateTime(r.requestedAt)}{r.ipAddress ? ` · ${r.ipAddress}` : ''}</div>
              </div>
              <div className="rounded-lg bg-field px-3 py-1.5 font-mono text-lg font-extrabold tracking-[0.25em]" title="The same code is on the device's screen">{r.code}</div>
              <div className="flex gap-2">
                <Button variant="outline" size="sm" onClick={() => decline.mutate(r.id)}><X /> Decline</Button>
                <Button size="sm" onClick={() => setApproving({ req: r, outletId: outlets[0]?.id ?? '', terminalId: '', name: r.deviceName })}><Check /> Approve</Button>
              </div>
            </div>
          ))}
        </div>
      </Card>

      <Dialog open={!!approving} onOpenChange={(o) => !o && setApproving(null)}>
        {approving && (
          <DialogContent title={`Approve ${approving.req.deviceName}`} description={`Check that the device shows ${approving.req.code}.`}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); approve.mutate(approving) }}>
              <Field label="It is…">
                <Select value={approving.terminalId} onChange={(e) => setApproving({ ...approving, terminalId: e.target.value })}>
                  <option value="">A new till</option>
                  {terminals.map((t) => <option key={t.id} value={t.id}>Replacing {t.code} · {t.name}</option>)}
                </Select>
              </Field>
              {!approving.terminalId && (
                <>
                  <Field label="Outlet">
                    <Select value={approving.outletId} onChange={(e) => setApproving({ ...approving, outletId: e.target.value })} required>
                      {outlets.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}
                    </Select>
                  </Field>
                  <Field label="Name" hint="The till number (T01, T02…) is given automatically"><Input value={approving.name} onChange={(e) => setApproving({ ...approving, name: e.target.value })} required maxLength={60} /></Field>
                </>
              )}
              {approving.terminalId && <p className="text-sm text-muted-foreground">The old device of that till stops working; this one takes its place, its till number and its receipt numbers.</p>}
              <DialogFooter><Button type="submit" loading={approve.isPending}><Check /> Approve</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}

/** A QR code that opens this server's "connect this device" page on a phone or tablet on the same network. */
export function ConnectDeviceButton() {
  const [open, setOpen] = useState(false)
  const addresses = useQuery({ queryKey: ['server-addresses'], enabled: open, queryFn: () => get<{ port: number; urls: string[] }>('/api/system/addresses') })
  const [pick, setPick] = useState(0)
  const urls = addresses.data?.urls ?? []
  const url = urls[pick] ? `${urls[pick]}/device-setup` : null
  return (
    <>
      <Button variant="outline" onClick={() => setOpen(true)}><QrCode /> Connect a device</Button>
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent title="Connect a device" description="Phones and tablets: scan this with the camera. Tills: open the Osampim desktop app; it finds this server by itself.">
          {addresses.isLoading ? <div className="py-10 text-center text-sm text-muted-foreground">Finding this server's address…</div>
            : url ? (
              <div className="space-y-3 text-center">
                <QrImage text={url} className="mx-auto h-56 w-56 rounded-xl bg-white p-2" />
                <div className="font-mono text-sm">{url}</div>
                {urls.length > 1 && (
                  <Select value={pick} onChange={(e) => setPick(Number(e.target.value))} aria-label="Network">
                    {urls.map((u, i) => <option key={u} value={i}>{u}</option>)}
                  </Select>
                )}
                <p className="text-xs text-muted-foreground">The device must be on the same Wi-Fi or network as this server. It then asks to join, and you approve it here.</p>
              </div>
            ) : <p className="text-sm text-muted-foreground">This server has no network address. Connect it to the hotel network first.</p>}
          <DialogFooter><Button onClick={() => setOpen(false)}>Done</Button></DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  )
}
