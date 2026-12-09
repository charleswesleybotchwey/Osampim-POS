import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { KeyRound, Plus, RotateCcw } from 'lucide-react'
import { get, post } from '@/lib/api'
import { formatDateTime } from '@/lib/utils'
import { encoderStatus, runEncoder, type EncoderStatus } from '@/lib/hardware'
import { usePosConfig } from '@/features/pos/usePos'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import type { InHouseKeys, KeyCard, KeyStatus, StayKeys } from './types'

const STATUS: Record<KeyStatus, { label: string; variant: 'success' | 'secondary' | 'warning' | 'destructive' }> = {
  Active: { label: 'Working', variant: 'success' }, Returned: { label: 'Handed back', variant: 'secondary' }, Lost: { label: 'Lost', variant: 'destructive' },
  Voided: { label: 'Voided', variant: 'secondary' }, Expired: { label: 'Not handed back', variant: 'warning' },
}

/** Front desk → Keys: who has working keys, cutting keys (through the lock encoder on the desktop app, or recorded by hand), and the key log. */
export function KeysPage() {
  const rooms = useQuery({ queryKey: ['keys-in-house'], queryFn: () => get<InHouseKeys[]>('/api/devices/keys/in-house'), refetchInterval: 60_000 })
  const [open, setOpen] = useState<string | null>(null)
  const [tab, setTab] = useState<'rooms' | 'log'>('rooms')
  return (
    <>
      <PageHeader title="Room keys" description="Keys are cut by your lock system's encoder. With the encoder set up on this PC's desktop app, Osampim cuts them; otherwise cut them on the lock program and record them here."
        actions={<div className="flex gap-1">{(['rooms', 'log'] as const).map((t) => <Button key={t} size="sm" variant={tab === t ? 'default' : 'outline'} onClick={() => setTab(t)}>{t === 'rooms' ? 'In-house rooms' : 'Key log'}</Button>)}</div>} />
      {tab === 'log' ? <KeyLog /> : rooms.isLoading ? <Loading /> : rooms.error ? <ErrorBox error={rooms.error} /> : (
        <Table>
          <THead><TR><TH>Room</TH><TH>Guest</TH><TH>Departs</TH><TH>Working keys</TH><TH /></TR></THead>
          <TBody>
            {rooms.data?.map((r) => (
              <TR key={r.stayId}>
                <TD className="font-semibold">{r.roomNumber}</TD>
                <TD>{r.guestName}</TD>
                <TD>{new Date(r.departure).toLocaleDateString('en-GH', { weekday: 'short', day: 'numeric', month: 'short' })}</TD>
                <TD>{r.activeKeys === 0 ? <span className="text-muted-foreground">None</span> : r.activeKeys}{r.needsRecut && <Badge variant="warning" className="ml-2">Stay extended: cut again</Badge>}</TD>
                <TD className="text-right"><Button size="sm" variant="outline" onClick={() => setOpen(r.stayId)}><KeyRound /> Keys</Button></TD>
              </TR>
            ))}
            {rooms.data?.length === 0 && <EmptyRow colSpan={5}>No guests are checked in.</EmptyRow>}
          </TBody>
        </Table>
      )}
      <StayKeysDialog stayId={open} onClose={() => setOpen(null)} />
    </>
  )
}

function StayKeysDialog({ stayId, onClose }: { stayId: string | null; onClose: () => void }) {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['stay-keys', stayId], enabled: !!stayId, queryFn: () => get<StayKeys>(`/api/devices/keys/stay/${stayId}`) })
  const cfg = usePosConfig()
  const terminal = useSession((s) => s.user?.terminalCode ?? null)
  const [encoder, setEncoder] = useState<EncoderStatus | null | undefined>(undefined)
  const [count, setCount] = useState(1)
  const [cards, setCards] = useState<string[]>([''])
  const [cutting, setCutting] = useState<string | null>(null)
  const [closing, setClosing] = useState<{ key: KeyCard; status: 'Returned' | 'Lost' | 'Voided'; reason: string } | null>(null)
  useEffect(() => { if (stayId) encoderStatus().then(setEncoder).catch(() => setEncoder(null)) }, [stayId])
  const refresh = () => { qc.invalidateQueries({ queryKey: ['stay-keys', stayId] }); qc.invalidateQueries({ queryKey: ['keys-in-house'] }); qc.invalidateQueries({ queryKey: ['key-log'] }) }
  const useEncoder = !!encoder?.configured && encoder.actions.includes('issue') && cfg.data?.hardware?.lockEncoder !== false

  const record = (method: 'Encoder' | 'Manual', list: (string | null)[]) =>
    post<KeyCard[]>(`/api/devices/keys/stay/${stayId}`, { method, cards: list.map((c) => ({ cardNumber: c || null })), terminal })

  const cut = useMutation({
    mutationFn: async () => {
      const s = q.data!
      const got: (string | null)[] = []
      for (let i = 0; i < count; i++) {
        setCutting(`Put card ${i + 1} of ${count} on the encoder…`)
        const r = await runEncoder('issue', { ...s.encode, count: 1 })
        if (!r.ok) {
          if (got.length) await record('Encoder', got)
          throw new Error(`The encoder refused card ${i + 1}${r.output ? `: ${r.output}` : ''}${got.length ? ` (${got.length} card(s) before it were recorded)` : ''}.`)
        }
        got.push(r.card ?? null)
      }
      setCutting('Recording…')
      return record('Encoder', got)
    },
    onSuccess: (k) => { toast.success(`${k.length} key(s) cut for room ${q.data?.roomNumber}`); refresh() },
    onError: (e) => { toast.error(e.message); refresh() },
    onSettled: () => setCutting(null),
  })
  const manual = useMutation({
    mutationFn: () => record('Manual', cards.map((c) => c.trim())),
    onSuccess: (k) => { toast.success(`${k.length} key(s) recorded`); setCards(['']); refresh() },
    onError: (e) => toast.error(e.message),
  })
  const close = useMutation({
    mutationFn: () => post(`/api/devices/keys/${closing!.key.id}/close`, { status: closing!.status, reason: closing!.reason || null }),
    onSuccess: () => { setClosing(null); refresh() },
    onError: (e) => toast.error(e.message),
  })

  const s = q.data
  return (
    <Dialog open={!!stayId} onOpenChange={(o) => !o && onClose()}>
      {stayId && (
        <DialogContent title={s ? `Room ${s.roomNumber} · ${s.guestName}` : 'Room keys'} description={s ? `Booking ${s.reservationNumber}. Keys work until check-out time on ${new Date(s.departure).toLocaleDateString('en-GH', { weekday: 'long', day: 'numeric', month: 'long' })}.` : undefined} className="max-w-2xl">
          {q.isLoading || !s ? <Loading /> : (
            <div className="space-y-4">
              <Table>
                <THead><TR><TH>Card</TH><TH>Status</TH><TH>Cut</TH><TH>Works until</TH><TH /></TR></THead>
                <TBody>
                  {s.keys.map((k) => (
                    <TR key={k.id}>
                      <TD className="font-mono text-xs">{k.cardNumber ?? '—'}<div className="font-sans text-muted-foreground">{k.method === 'Encoder' ? 'Encoder' : 'Recorded'}</div></TD>
                      <TD><Badge variant={STATUS[k.status].variant}>{STATUS[k.status].label}</Badge>{k.needsRecut && <Badge variant="warning" className="ml-1">Cut again</Badge>}
                        {k.closedReason && <div className="mt-0.5 text-xs text-muted-foreground">{k.closedReason}</div>}</TD>
                      <TD className="text-xs">{formatDateTime(k.issuedAt)}<div className="text-muted-foreground">{k.issuedByName}{k.terminal ? ` · ${k.terminal}` : ''}</div></TD>
                      <TD className="text-xs">{formatDateTime(k.validUntil)}</TD>
                      <TD className="whitespace-nowrap text-right">
                        {(k.status === 'Active' || k.status === 'Expired') && <Button size="sm" variant="ghost" onClick={() => setClosing({ key: k, status: 'Returned', reason: '' })}><RotateCcw /> Back</Button>}
                        {k.status === 'Active' && <Button size="sm" variant="ghost" className="text-destructive" onClick={() => setClosing({ key: k, status: 'Lost', reason: '' })}>Lost</Button>}
                      </TD>
                    </TR>
                  ))}
                  {s.keys.length === 0 && <EmptyRow colSpan={5}>No keys cut for this stay yet.</EmptyRow>}
                </TBody>
              </Table>

              {s.inHouse && (useEncoder ? (
                <div className="flex flex-wrap items-end gap-2 rounded-lg border p-3">
                  <Field label="Cards to cut"><Select className="w-24" value={count} onChange={(e) => setCount(Number(e.target.value))}>{[1, 2, 3, 4].map((n) => <option key={n} value={n}>{n}</option>)}</Select></Field>
                  <Button onClick={() => cut.mutate()} loading={cut.isPending}><KeyRound /> Cut {count === 1 ? 'a key' : `${count} keys`}</Button>
                  {cutting && <span className="text-sm text-muted-foreground">{cutting}</span>}
                  {!encoder?.programFound && <p className="w-full text-sm text-destructive">{encoder?.problem}</p>}
                </div>
              ) : (
                <form className="space-y-2 rounded-lg border p-3" onSubmit={(e) => { e.preventDefault(); manual.mutate() }}>
                  <p className="text-sm text-muted-foreground">{encoder === null ? 'Cut the keys on the lock program, then record them here.' : encoder?.problem ?? 'The lock encoder is not set up on this PC. Cut the keys on the lock program, then record them here.'}</p>
                  {cards.map((c, i) => (
                    <Input key={i} placeholder={`Card ${i + 1} number (optional)`} maxLength={64} value={c} onChange={(e) => setCards(cards.map((x, j) => (j === i ? e.target.value : x)))} />
                  ))}
                  <div className="flex gap-2">
                    {cards.length < 4 && <Button type="button" variant="outline" size="sm" onClick={() => setCards([...cards, ''])}><Plus /> Another card</Button>}
                    <Button type="submit" size="sm" loading={manual.isPending}>Record {cards.length === 1 ? 'key' : `${cards.length} keys`}</Button>
                  </div>
                </form>
              ))}
              {s.keys.some((k) => k.status === 'Lost') && <p className="rounded-lg bg-warning/15 px-3 py-2 text-sm">A lost card keeps working until a newer card for the room is used in the lock. Cut a new key now so the lost one stops working.</p>}
            </div>
          )}
          <Dialog open={!!closing} onOpenChange={(o) => !o && setClosing(null)}>
            {closing && (
              <DialogContent title={closing.status === 'Lost' ? 'Key lost' : 'Key handed back'}>
                <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); close.mutate() }}>
                  {closing.status !== 'Lost' && <Field label="What happened"><Select value={closing.status} onChange={(e) => setClosing({ ...closing, status: e.target.value as 'Returned' | 'Voided' })}><option value="Returned">Handed back</option><option value="Voided">Spoilt / not working</option></Select></Field>}
                  {closing.status !== 'Returned' && <Field label="Details"><Input value={closing.reason} maxLength={256} onChange={(e) => setClosing({ ...closing, reason: e.target.value })} required /></Field>}
                  <DialogFooter><Button type="submit" loading={close.isPending}>Save</Button></DialogFooter>
                </form>
              </DialogContent>
            )}
          </Dialog>
        </DialogContent>
      )}
    </Dialog>
  )
}

function KeyLog() {
  const today = new Date().toLocaleDateString('en-CA')
  const weekAgo = new Date(Date.now() - 6 * 86_400_000).toLocaleDateString('en-CA')
  const [from, setFrom] = useState(weekAgo)
  const [to, setTo] = useState(today)
  const [status, setStatus] = useState('')
  const q = useQuery({ queryKey: ['key-log', from, to, status], queryFn: () => get<KeyCard[]>('/api/devices/keys', { from, to, status: status || undefined }) })
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-end gap-2">
        <Field label="From"><Input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        <Field label="Status"><Select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">All</option>{Object.entries(STATUS).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>Cut</TH><TH>Room</TH><TH>Guest</TH><TH>Card</TH><TH>Status</TH><TH>Closed</TH></TR></THead>
          <TBody>
            {q.data?.map((k) => (
              <TR key={k.id}>
                <TD className="text-xs">{formatDateTime(k.issuedAt)}<div className="text-muted-foreground">{k.issuedByName}</div></TD>
                <TD className="font-semibold">{k.roomNumber}</TD>
                <TD>{k.guestName}</TD>
                <TD className="font-mono text-xs">{k.cardNumber ?? '—'}</TD>
                <TD><Badge variant={STATUS[k.status].variant}>{STATUS[k.status].label}</Badge></TD>
                <TD className="text-xs">{k.closedAt ? formatDateTime(k.closedAt) : '—'}<div className="text-muted-foreground">{k.closedReason}</div></TD>
              </TR>
            ))}
            {q.data?.length === 0 && <EmptyRow colSpan={6}>No keys cut in this period.</EmptyRow>}
          </TBody>
        </Table>
      )}
    </div>
  )
}
