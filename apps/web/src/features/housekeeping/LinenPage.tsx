import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ArrowRightLeft } from 'lucide-react'
import { get, post } from '@/lib/api'
import { cn, formatDateTime, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import type { LinenMoveKind, LinenMovement, LinenState, LinenSummary } from './types'

const MOVES: { kind: LinenMoveKind; label: string; hint: string }[] = [
  { kind: 'Issue', label: 'Issue to floors', hint: 'Store → floors (trolleys, rooms)' },
  { kind: 'Soiled', label: 'Send soiled to laundry', hint: 'Floors → laundry' },
  { kind: 'Laundered', label: 'Clean back from laundry', hint: 'Laundry → store' },
  { kind: 'Purchase', label: 'New stock', hint: 'Bought or received into the store' },
  { kind: 'Discard', label: 'Write off', hint: 'Torn, stained beyond use, lost' },
]
const KIND_LABEL: Record<LinenMoveKind, string> = { Issue: 'Issued', Soiled: 'To laundry', Laundered: 'Back clean', Purchase: 'New stock', Discard: 'Written off' }

/** House linen by where it is, against par (par per room × rooms × 3 sets: on the bed, at the laundry, in the store). */
export function LinenPage() {
  const has = useSession((s) => s.has)
  const summary = useQuery({ queryKey: ['linen-summary'], queryFn: () => get<LinenSummary[]>('/api/laundry/linen/summary') })
  const moves = useQuery({ queryKey: ['linen-moves'], queryFn: () => get<LinenMovement[]>('/api/laundry/linen/movements') })
  const [open, setOpen] = useState<{ typeId: string; kind: LinenMoveKind } | null>(null)
  if (summary.isLoading) return <Loading />
  if (summary.error) return <ErrorBox error={summary.error} />
  const can = has('laundry.manage')
  return (
    <>
      <PageHeader title="Linen" description="Count every movement and the piles stay right: store → floors → laundry → store." actions={can && summary.data!.length > 0 && <Button onClick={() => setOpen({ typeId: summary.data![0].linenTypeId, kind: 'Issue' })}><ArrowRightLeft /> Record movement</Button>} />
      <div className="overflow-x-auto">
        <Table>
          <THead><TR><TH>Linen</TH><TH className="text-right">Store</TH><TH className="text-right">Floors</TH><TH className="text-right">Laundry</TH><TH className="text-right">In use</TH><TH className="text-right">Par</TH><TH className="text-right">Short</TH><TH className="text-right">Written off</TH><TH /></TR></THead>
          <TBody>
            {summary.data!.length === 0 && <EmptyRow colSpan={9}>No linen types yet. Add them under Setup.</EmptyRow>}
            {summary.data!.map((s) => (
              <TR key={s.linenTypeId}>
                <TD className="font-medium">{s.name}<div className="text-xs text-muted-foreground">{s.parPerRoom} per room</div></TD>
                <TD className="text-right tabular-nums">{s.store}</TD><TD className="text-right tabular-nums">{s.floors}</TD><TD className="text-right tabular-nums">{s.laundry}</TD>
                <TD className="text-right font-medium tabular-nums">{s.inCirculation}</TD><TD className="text-right tabular-nums">{s.required}</TD>
                <TD className={cn('text-right tabular-nums', s.shortage > 0 && 'font-semibold text-destructive')}>{s.shortage || '—'}</TD>
                <TD className="text-right tabular-nums text-muted-foreground">{s.discarded}</TD>
                <TD className="text-right">{can && <Button size="sm" variant="ghost" onClick={() => setOpen({ typeId: s.linenTypeId, kind: 'Issue' })}>Move</Button>}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      </div>
      <h3 className="mb-2 mt-6 text-sm font-semibold">Recent movements</h3>
      <Table>
        <THead><TR><TH>When</TH><TH>Linen</TH><TH>Movement</TH><TH className="text-right">Qty</TH><TH>Note</TH><TH>By</TH></TR></THead>
        <TBody>
          {(moves.data ?? []).length === 0 && <EmptyRow colSpan={6}>No movements yet.</EmptyRow>}
          {moves.data?.map((m) => <TR key={m.id}><TD className="whitespace-nowrap text-xs">{formatDateTime(m.at)}</TD><TD>{m.linenType}</TD><TD>{KIND_LABEL[m.kind]}{m.fromState ? ` (from ${m.fromState.toLowerCase()})` : ''}</TD><TD className="text-right tabular-nums">{m.qty}</TD><TD className="text-sm">{m.note}</TD><TD className="text-sm">{m.byName}</TD></TR>)}
        </TBody>
      </Table>
      {open && <MoveDialog types={summary.data!} initial={open} onClose={() => setOpen(null)} />}
    </>
  )
}

function MoveDialog({ types, initial, onClose }: { types: LinenSummary[]; initial: { typeId: string; kind: LinenMoveKind }; onClose: () => void }) {
  const qc = useQueryClient()
  const [typeId, setTypeId] = useState(initial.typeId); const [kind, setKind] = useState<LinenMoveKind>(initial.kind)
  const [qty, setQty] = useState(1); const [from, setFrom] = useState<LinenState>('Store'); const [note, setNote] = useState(''); const [id] = useState(uuid)
  const t = types.find((x) => x.linenTypeId === typeId)
  const save = useMutation({
    mutationFn: () => post<LinenSummary>('/api/laundry/linen/movements', { id, linenTypeId: typeId, kind, qty, fromState: kind === 'Discard' ? from : null, note: note.trim() || null }),
    onSuccess: (s) => { toast.success(`${s.name}: store ${s.store} · floors ${s.floors} · laundry ${s.laundry}`); qc.invalidateQueries({ queryKey: ['linen-summary'] }); qc.invalidateQueries({ queryKey: ['linen-moves'] }); onClose() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Linen movement">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="Linen"><Select value={typeId} onChange={(e) => setTypeId(e.target.value)}>{types.map((x) => <option key={x.linenTypeId} value={x.linenTypeId}>{x.name}</option>)}</Select></Field>
          <div className="grid gap-1.5">
            {MOVES.map((m) => (
              <label key={m.kind} className={cn('flex cursor-pointer items-center gap-3 rounded-lg border px-3 py-2 text-sm', kind === m.kind && 'border-primary bg-primary/5')}>
                <input type="radio" checked={kind === m.kind} onChange={() => setKind(m.kind)} />
                <span><b>{m.label}</b> <span className="text-muted-foreground">· {m.hint}</span></span>
              </label>
            ))}
          </div>
          <div className="grid grid-cols-2 gap-3">
            <Field label="Pieces"><Input type="number" min={1} value={qty} onChange={(e) => setQty(Math.max(1, Number(e.target.value)))} /></Field>
            {kind === 'Discard' && <Field label="From"><Select value={from} onChange={(e) => setFrom(e.target.value as LinenState)}><option value="Store">Store</option><option value="Floors">Floors</option><option value="Laundry">Laundry</option></Select></Field>}
          </div>
          <Field label={kind === 'Discard' ? 'Why written off?' : 'Note'}><Input value={note} onChange={(e) => setNote(e.target.value)} required={kind === 'Discard'} placeholder={kind === 'Discard' ? 'Torn at the hem' : 'Floor 2 trolley'} /></Field>
          {t && <p className="text-xs text-muted-foreground">Now: store {t.store} · floors {t.floors} · laundry {t.laundry}</p>}
          <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
