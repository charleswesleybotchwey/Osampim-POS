import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Check, ClipboardCopy, QrCode, RefreshCw, Send } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { getHub } from '@/lib/signalr'
import { formatDateTime } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Textarea } from '@/components/ui/input'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { QrImage } from '@/features/hr/shared'

export interface GuestLink { token: string; path: string; publicUrl: string | null; phone: string | null; email: string | null }
export type StayRequestStatus = 'New' | 'InProgress' | 'Done' | 'Declined' | 'Cancelled'
export interface StayRequest {
  id: string; stayId: string; roomNumber: string; guestName: string; kind: string; label: string; details: string | null; requestedFor: string | null; status: StayRequestStatus
  response: string | null; housekeepingTaskId: string | null; createdAt: string; handledAt: string | null; handledByName: string | null
}

/** The guest's own stay page: show the link as a QR code to scan at the desk, copy it, send it by SMS/e-mail, or replace it. */
export function GuestLinkButton({ stayId }: { stayId: string }) {
  const [open, setOpen] = useState(false)
  return (
    <>
      <Button variant="outline" onClick={() => setOpen(true)}><QrCode /> Guest link</Button>
      {open && <GuestLinkDialog stayId={stayId} onClose={() => setOpen(false)} />}
    </>
  )
}

function GuestLinkDialog({ stayId, onClose }: { stayId: string; onClose: () => void }) {
  const qc = useQueryClient()
  const [copied, setCopied] = useState(false)
  const q = useQuery({ queryKey: ['fd-guest-link', stayId], queryFn: () => get<GuestLink>(`/api/frontdesk/stays/${stayId}/guest-link`) })
  const renew = useMutation({
    mutationFn: () => get<GuestLink>(`/api/frontdesk/stays/${stayId}/guest-link`, { renew: true }),
    onSuccess: (l) => { qc.setQueryData(['fd-guest-link', stayId], l); toast.success('New link made. The old one no longer works.') },
    onError: (e) => toast.error(e.message),
  })
  const send = useMutation({
    mutationFn: () => post<number>(`/api/frontdesk/stays/${stayId}/guest-link/send`),
    onSuccess: (n) => (n > 0 ? toast.success(`Sent (${n} message${n === 1 ? '' : 's'})`) : toast.info('Already sent, or the guest has no usable phone or e-mail.')),
    onError: (e) => toast.error(e.message),
  })
  const l = q.data
  const url = l ? l.publicUrl ?? `${window.location.origin}${l.path}` : ''
  const copy = async () => { try { await navigator.clipboard.writeText(url); setCopied(true); setTimeout(() => setCopied(false), 2000) } catch { toast.error('Copy did not work') } }
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Guest's stay page" description="The guest scans or opens this to make requests, see and pay their bill, order room service and read the hotel guide. Anyone with the link can see the bill.">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : l && (
          <div className="space-y-3">
            <QrImage text={url} className="mx-auto h-52 w-52" />
            <div className="flex items-center gap-2 rounded-md border border-border bg-muted/40 px-3 py-2 text-sm">
              <span className="min-w-0 flex-1 truncate font-mono">{url}</span>
              <Button size="sm" variant="ghost" onClick={copy} aria-label="Copy link">{copied ? <Check /> : <ClipboardCopy />}</Button>
            </div>
            {!l.publicUrl && <p className="text-sm text-muted-foreground">This address only works on the hotel network. Set the server's public address in Settings to send links guests can open anywhere.</p>}
            <p className="text-sm text-muted-foreground">Guest's contacts: {[l.phone, l.email].filter(Boolean).join(', ') || 'none on file'}</p>
          </div>
        )}
        <DialogFooter>
          <Button variant="ghost" loading={renew.isPending} onClick={() => renew.mutate()}><RefreshCw /> Replace link</Button>
          <Button disabled={!l?.publicUrl || (!l.phone && !l.email)} loading={send.isPending} onClick={() => send.mutate()}><Send /> Send to guest</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}

const VARIANT: Record<StayRequestStatus, 'warning' | 'accent' | 'success' | 'destructive' | 'outline'> = { New: 'warning', InProgress: 'accent', Done: 'success', Declined: 'destructive', Cancelled: 'outline' }
const STATUS_LABEL: Record<StayRequestStatus, string> = { New: 'New', InProgress: 'In progress', Done: 'Done', Declined: 'Declined', Cancelled: 'Cancelled by guest' }

/** Requests guests send from their stay pages. Housekeeping and maintenance get theirs automatically; the desk sees everything and answers the rest. */
export function GuestRequestsPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [status, setStatus] = useState('Open')
  const [decline, setDecline] = useState<StayRequest | null>(null)
  const [reply, setReply] = useState('')
  const q = useQuery({ queryKey: ['fd-stay-requests', status], queryFn: () => get<StayRequest[]>('/api/frontdesk/stay-requests', { status }), refetchInterval: 60_000 })
  useEffect(() => {
    const hub = getHub()
    const onNew = (p: { room: string; label: string }) => { toast.info(`Room ${p.room}: ${p.label}`, { duration: 10_000 }); qc.invalidateQueries({ queryKey: ['fd-stay-requests'] }) }
    hub.on('guest.request', onNew)
    return () => { hub.off('guest.request', onNew) }
  }, [qc])
  const update = useMutation({
    mutationFn: (v: { id: string; status: StayRequestStatus; response?: string }) => put<StayRequest>(`/api/frontdesk/stay-requests/${v.id}`, { status: v.status, response: v.response ?? null }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['fd-stay-requests'] }); setDecline(null); setReply('') },
    onError: (e) => toast.error(e.message),
  })
  const canAct = has('frontdesk.view')
  return (
    <>
      <PageHeader title="Guest requests" description="Sent by in-house guests from their stay page. Cleaning and towels go to housekeeping and faults to maintenance by themselves; answer the rest here." />
      <div className="mb-3 flex flex-wrap gap-2">
        {[['Open', 'Open'], ['Done', 'Done'], ['Declined', 'Declined'], ['', 'All']].map(([v, l]) => (
          <Button key={l} size="sm" variant={status === v ? 'default' : 'secondary'} onClick={() => setStatus(v)}>{l}</Button>
        ))}
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Room</TH><TH>Request</TH><TH>When</TH><TH>Status</TH><TH></TH></TR></THead>
            <TBody>
              {(q.data ?? []).length === 0 && <EmptyRow colSpan={5}>{status === 'Open' ? 'Nothing waiting. New requests appear here as guests send them.' : 'No requests.'}</EmptyRow>}
              {q.data?.map((r) => {
                const open = r.status === 'New' || r.status === 'InProgress'
                return (
                  <TR key={r.id}>
                    <TD><div className="font-semibold">{r.roomNumber}</div><div className="text-xs text-muted-foreground">{r.guestName}</div></TD>
                    <TD className="max-w-md">
                      <div className="font-medium">{r.label}{r.requestedFor ? ` · ${formatDateTime(r.requestedFor)}` : ''}</div>
                      {r.details && <div className="text-sm">{r.details}</div>}
                      {r.response && <div className="text-xs text-muted-foreground">Reply: {r.response}</div>}
                    </TD>
                    <TD className="whitespace-nowrap text-sm">{formatDateTime(r.createdAt)}{r.handledByName && <div className="text-xs text-muted-foreground">{r.handledByName}</div>}</TD>
                    <TD><Badge variant={VARIANT[r.status]}>{STATUS_LABEL[r.status]}</Badge></TD>
                    <TD className="whitespace-nowrap text-right">
                      {open && canAct && (
                        <div className="flex justify-end gap-1">
                          {r.status === 'New' && <Button size="sm" variant="outline" onClick={() => update.mutate({ id: r.id, status: 'InProgress', response: 'We are on it.' })}>On it</Button>}
                          <Button size="sm" onClick={() => update.mutate({ id: r.id, status: 'Done' })}>Done</Button>
                          <Button size="sm" variant="ghost" onClick={() => setDecline(r)}>Decline</Button>
                        </div>
                      )}
                    </TD>
                  </TR>
                )
              })}
            </TBody>
          </Table>
        </div>
      )}
      {decline && (
        <Dialog open onOpenChange={(o) => !o && setDecline(null)}>
          <DialogContent title={`Decline: ${decline.label}`} description={`Room ${decline.roomNumber}. The guest sees your reason on their page.`}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); update.mutate({ id: decline.id, status: 'Declined', response: reply }) }}>
              <Textarea required rows={3} maxLength={250} placeholder="e.g. We are fully booked tonight, so check-out stays at 11:00." value={reply} onChange={(e) => setReply(e.target.value)} />
              <DialogFooter><Button type="button" variant="ghost" onClick={() => setDecline(null)}>Back</Button><Button type="submit" variant="destructive" loading={update.isPending} disabled={!reply.trim()}>Decline</Button></DialogFooter>
            </form>
          </DialogContent>
        </Dialog>
      )}
    </>
  )
}
