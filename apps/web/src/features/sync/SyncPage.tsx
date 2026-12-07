import { useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { toast } from 'sonner'
import { RefreshCw, RotateCcw, Trash2, CloudOff, Cloud, AlertTriangle } from 'lucide-react'
import { db, type OutboxItem } from '@/lib/db'
import { apiBase } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { formatDateTime } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { discardItem, flush, retryItem, useSync } from './engine'

const KIND: Record<OutboxItem['kind'], string> = { 'order.save': 'Order', 'order.hold': 'Hold', 'order.void': 'Void', 'order.pay': 'Payment' }

/** What this device is holding for the server, and what the server refused. */
export function SyncPage() {
  const user = useSession((s) => s.user)
  const online = useSession((s) => s.online)
  const canDiscard = useSession((s) => s.has('sales.void'))
  const sync = useSync()
  const items = useQuery({ queryKey: ['outbox', sync.pending, sync.conflicts, sync.otherUsers], queryFn: () => db.outbox.orderBy('id').toArray(), refetchInterval: 3000 })
  const [discard, setDiscard] = useState<OutboxItem | null>(null)
  const [reason, setReason] = useState('')

  const syncNow = useMutation({
    mutationFn: () => flush(),
    onSuccess: () => { const s = useSync.getState(); if (s.lastError) toast.error(s.lastError); else toast.success(s.pending === 0 ? 'Everything is on the server' : `${s.pending} still waiting`); void items.refetch() },
  })
  const retry = useMutation({ mutationFn: (id: number) => retryItem(id), onSuccess: () => void items.refetch() })
  const drop = useMutation({
    mutationFn: () => discardItem(discard!.id!, reason.trim()),
    onSuccess: () => { toast.success('Discarded and recorded in the audit log'); setDiscard(null); setReason(''); void items.refetch() },
    onError: (e) => toast.error(e.message),
  })

  const offset = Math.round(sync.clockOffsetMs / 1000)
  return (
    <>
      <PageHeader
        title="Sync"
        description="Sales made while the server could not be reached are kept on this device and sent automatically, oldest first, as soon as it answers."
        actions={<Button onClick={() => syncNow.mutate()} loading={syncNow.isPending || sync.syncing} disabled={!online && sync.pending === 0}><RefreshCw /> Sync now</Button>}
      />

      <div className="mb-6 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Tile label="Server" value={online ? 'Connected' : 'Not reachable'} icon={online ? <Cloud className="h-4 w-4 text-success" /> : <CloudOff className="h-4 w-4 text-warning" />} hint={apiBase() || window.location.origin} />
        <Tile label="Waiting to send" value={String(sync.pending)} hint={sync.otherUsers > 0 ? `+${sync.otherUsers} from other cashiers (sent when they sign in)` : 'Your steps'} />
        <Tile label="Refused by server" value={String(sync.conflicts)} icon={sync.conflicts > 0 ? <AlertTriangle className="h-4 w-4 text-destructive" /> : undefined} hint={sync.conflicts > 0 ? 'Needs a decision below' : 'None'} />
        <Tile label="Last sync" value={sync.lastSyncAt ? formatDateTime(new Date(sync.lastSyncAt).toISOString()) : 'Never'} hint={offset !== 0 ? `Device clock ${offset > 0 ? 'slow' : 'fast'} by ${Math.abs(offset)} s (corrected)` : (sync.lastError ?? 'Device clock matches the server')} />
      </div>

      {items.isLoading ? <Loading /> : (
        <Table>
          <THead><TR><TH>Captured</TH><TH>Cashier</TH><TH>Step</TH><TH className="text-right">Amount</TH><TH>Status</TH><TH /></TR></THead>
          <TBody>
            {items.data?.map((i) => (
              <TR key={i.id}>
                <TD className="whitespace-nowrap text-muted-foreground">{formatDateTime(new Date(i.createdAt).toISOString())}</TD>
                <TD>{i.userName}</TD>
                <TD><div className="font-medium">{i.label}</div><div className="text-xs text-muted-foreground">{KIND[i.kind]}{i.attempts > 0 ? ` · ${i.attempts} attempt${i.attempts === 1 ? '' : 's'}` : ''}</div></TD>
                <TD className="text-right tabular-nums">{i.amount != null ? formatMoney(i.amount) : '—'}</TD>
                <TD className="max-w-sm">
                  {i.status === 'conflict'
                    ? <><Badge variant="destructive">Refused</Badge><div className="mt-1 text-xs text-destructive">{i.lastError}</div></>
                    : i.userId !== user?.id
                      ? <Badge variant="secondary">Waits for {i.userName}</Badge>
                      : <><Badge variant="warning">Waiting</Badge>{i.lastError && <div className="mt-1 text-xs text-muted-foreground">{i.lastError}</div>}</>}
                </TD>
                <TD className="text-right whitespace-nowrap">
                  {i.status === 'conflict' && (
                    <>
                      <Button variant="ghost" size="sm" title="Send again" onClick={() => retry.mutate(i.id!)}><RotateCcw /> Retry</Button>
                      {canDiscard && <Button variant="ghost" size="sm" title="Discard" onClick={() => setDiscard(i)}><Trash2 /></Button>}
                    </>
                  )}
                </TD>
              </TR>
            ))}
            {items.data?.length === 0 && <EmptyRow colSpan={6}>Nothing waiting. Every sale on this device has reached the server.</EmptyRow>}
          </TBody>
        </Table>
      )}

      <p className="mt-4 text-sm text-muted-foreground">
        A refused step usually means something changed on the server while this till was offline — for example the order was voided on another till, or no drawer session was open for a cash payment.
        Fix the cause and press Retry. Discarding removes the step and the later steps of the same order from this device; a supervisor must give a reason and the decision is written to the audit log.
      </p>

      <Dialog open={!!discard} onOpenChange={(o) => { if (!o) { setDiscard(null); setReason('') } }}>
        {discard && (
          <DialogContent title={`Discard ${discard.label}?`} description="The step and any later steps of the same order are removed from this device. Money already taken must be handled separately.">
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); drop.mutate() }}>
              <div className="rounded-lg bg-muted p-3 text-sm">{discard.lastError}</div>
              <Field label="Reason"><Input value={reason} onChange={(e) => setReason(e.target.value)} required autoFocus placeholder="e.g. duplicate of sale entered on Bar 2" /></Field>
              <DialogFooter><Button type="submit" variant="destructive" loading={drop.isPending} disabled={!online || reason.trim().length < 3}>Discard</Button></DialogFooter>
              {!online && <p className="text-xs text-muted-foreground">Discarding needs the server so the decision can be recorded.</p>}
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}

function Tile({ label, value, hint, icon }: { label: string; value: string; hint?: string; icon?: React.ReactNode }) {
  return (
    <div className="rounded-xl border bg-card p-4">
      <div className="flex items-center justify-between text-xs text-muted-foreground">{label}{icon}</div>
      <div className="mt-1 text-xl font-semibold">{value}</div>
      {hint && <div className="mt-1 truncate text-xs text-muted-foreground" title={hint}>{hint}</div>}
    </div>
  )
}
