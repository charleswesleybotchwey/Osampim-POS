import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ArrowDownToLine, ArrowUpFromLine, HeartCrack, Pencil, Plus, Undo2 } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { formatDateTime, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Card, CardContent } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'

type Kind = 'Received' | 'Returned' | 'Lost'
interface Container { id: string; code: string; name: string; depositValue: number; isActive: boolean; sortOrder: number; holding: number }
interface Balance { supplier: string; containerId: string; containerName: string; depositValue: number; received: number; returned: number; lost: number; holding: number
  depositPaid: number; depositRefunded: number; depositWithSupplier: number; depositForHolding: number; lostValue: number; difference: number }
interface Move { id: string; containerId: string; containerName: string; supplier: string; kind: Kind; quantity: number; depositAmount: number; date: string; reference?: string | null; note?: string | null; byName: string; at: string; voided: boolean }
interface Board { containers: Container[]; balances: Balance[]; recent: Move[]; suppliers: string[]; holding: number; depositWithSuppliers: number; lostValue: number }

const KIND: Record<Kind, { label: string; verb: string; money: string; hint: string }> = {
  Received: { label: 'Received from supplier', verb: 'Receive', money: 'Deposit paid', hint: 'Full ones delivered. Enter the deposit you paid for them, or 0 if none was charged.' },
  Returned: { label: 'Returned to supplier', verb: 'Return', money: 'Deposit given back', hint: 'Empties collected. Enter the deposit the supplier refunded or credited, or 0.' },
  Lost: { label: 'Broken or lost here', verb: 'Write off', money: '', hint: 'They cannot go back, so the supplier keeps the deposit.' },
}

/** Sprint 5.6: returnable bottles, crates, kegs and cylinders, and the deposits sitting with each supplier. */
export function ReturnablesPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const canMove = has('inventory.receive'); const canManage = has('inventory.manage')
  const q = useQuery({ queryKey: ['inv-returnables'], queryFn: () => get<Board>('/api/inventory/returnables') })
  const [move, setMove] = useState<{ kind: Kind; supplier?: string; containerId?: string } | null>(null)
  const [edit, setEdit] = useState<Partial<Container> | null>(null)
  const undo = useMutation({
    mutationFn: (m: Move) => post(`/api/inventory/returnables/movements/${m.id}/void`),
    onSuccess: () => { toast.success('Entry taken back'); qc.invalidateQueries({ queryKey: ['inv-returnables'] }) },
    onError: (e) => toast.error(e.message),
  })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const b = q.data!
  const active = b.containers.filter((c) => c.isActive)
  return (
    <>
      <PageHeader title="Crates and empties" description="Returnable crates, bottles, kegs and cylinders: what each supplier has lent you, what has gone back, and the deposit money they hold."
        actions={<div className="flex flex-wrap gap-2">
          {canMove && active.length > 0 && <><Button onClick={() => setMove({ kind: 'Received' })}><ArrowDownToLine /> Received</Button><Button variant="outline" onClick={() => setMove({ kind: 'Returned' })}><ArrowUpFromLine /> Returned</Button>
            <Button variant="outline" onClick={() => setMove({ kind: 'Lost' })}><HeartCrack /> Broken or lost</Button></>}
          {canManage && <Button variant="outline" onClick={() => setEdit({ code: '', name: '', depositValue: 0, isActive: true, sortOrder: b.containers.length * 10 })}><Plus /> Returnable</Button>}
        </div>} />

      {b.containers.length === 0 ? (
        <Card><CardContent className="p-6 text-sm text-muted-foreground">Add the returnables your suppliers charge a deposit on, for example "Crate of 24 (Guinness)" or "50 L keg", then record each delivery and each collection of empties.</CardContent></Card>
      ) : (
        <>
          <div className="mb-6 grid gap-3 sm:grid-cols-3">
            <Card><CardContent className="p-4"><div className="text-sm text-muted-foreground">Here now</div><div className="mt-1 text-2xl font-bold tabular-nums">{b.holding.toLocaleString()}</div><div className="mt-1 text-xs text-muted-foreground">Returnables to send back</div></CardContent></Card>
            <Card><CardContent className="p-4"><div className="text-sm text-muted-foreground">Deposits with suppliers</div><div className="mt-1 text-2xl font-bold tabular-nums">{formatMoney(b.depositWithSuppliers)}</div><div className="mt-1 text-xs text-muted-foreground">Paid, less what came back</div></CardContent></Card>
            <Card><CardContent className="p-4"><div className="text-sm text-muted-foreground">Lost so far</div><div className="mt-1 text-2xl font-bold tabular-nums">{formatMoney(b.lostValue)}</div><div className="mt-1 text-xs text-muted-foreground">Deposit value of broken or missing ones</div></CardContent></Card>
          </div>

          <h2 className="mb-2 text-lg font-semibold">By supplier</h2>
          <div className="mb-6 overflow-x-auto">
            <Table>
              <THead><TR><TH>Supplier</TH><TH>Returnable</TH><TH className="text-right">Received</TH><TH className="text-right">Returned</TH><TH className="text-right">Lost</TH><TH className="text-right">Here now</TH><TH className="text-right">Deposit with supplier</TH><TH>Check</TH><TH /></TR></THead>
              <TBody>
                {b.balances.length === 0 && <EmptyRow colSpan={9}>Nothing recorded yet.</EmptyRow>}
                {b.balances.map((r) => (
                  <TR key={r.supplier + r.containerId}>
                    <TD className="font-medium">{r.supplier}</TD><TD>{r.containerName}</TD><TD className="text-right tabular-nums">{r.received}</TD><TD className="text-right tabular-nums">{r.returned}</TD>
                    <TD className="text-right tabular-nums">{r.lost || '—'}</TD><TD className="text-right font-semibold tabular-nums">{r.holding}</TD><TD className="text-right tabular-nums">{formatMoney(r.depositWithSupplier)}</TD>
                    <TD>{Math.abs(r.difference) < 0.005 ? <Badge variant="success">Matches</Badge>
                      : r.difference > 0 ? <Badge variant="warning" title={`The supplier holds ${formatMoney(r.difference)} more than the deposit on what is here (lost ones, or a refund still due).`}>{formatMoney(r.difference)} over</Badge>
                      : <Badge variant="secondary" title="Some of these came without a deposit being paid.">{formatMoney(-r.difference)} unpaid</Badge>}</TD>
                    <TD className="text-right">{canMove && r.holding > 0 && <Button size="sm" variant="ghost" onClick={() => setMove({ kind: 'Returned', supplier: r.supplier, containerId: r.containerId })}>Return</Button>}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          </div>

          <div className="grid gap-6 lg:grid-cols-3">
            <div className="lg:col-span-2">
              <h2 className="mb-2 text-lg font-semibold">Recent entries</h2>
              <div className="overflow-x-auto">
                <Table>
                  <THead><TR><TH>When</TH><TH>What</TH><TH>Supplier</TH><TH className="text-right">How many</TH><TH className="text-right">Deposit</TH><TH>By</TH><TH /></TR></THead>
                  <TBody>
                    {b.recent.length === 0 && <EmptyRow colSpan={7} />}
                    {b.recent.map((m) => (
                      <TR key={m.id} className={m.voided ? 'opacity-50' : ''}>
                        <TD className="whitespace-nowrap text-muted-foreground">{formatDateTime(m.at)}</TD>
                        <TD><Badge variant={m.kind === 'Received' ? 'success' : m.kind === 'Returned' ? 'secondary' : 'destructive'}>{m.kind}</Badge> {m.containerName}{m.voided && ' (taken back)'}{m.note && <div className="text-xs text-muted-foreground">{m.note}</div>}</TD>
                        <TD>{m.supplier}{m.reference && <div className="text-xs text-muted-foreground">{m.reference}</div>}</TD><TD className="text-right tabular-nums">{m.quantity}</TD>
                        <TD className="text-right tabular-nums">{m.depositAmount ? formatMoney(m.depositAmount) : '—'}</TD><TD>{m.byName}</TD>
                        <TD className="text-right">{canManage && !m.voided && <Button size="sm" variant="ghost" aria-label="Take back this entry" loading={undo.isPending && undo.variables?.id === m.id} onClick={() => undo.mutate(m)}><Undo2 /></Button>}</TD>
                      </TR>
                    ))}
                  </TBody>
                </Table>
              </div>
            </div>
            <div>
              <h2 className="mb-2 text-lg font-semibold">Returnables</h2>
              <div className="divide-y rounded-lg border">
                {b.containers.map((c) => (
                  <div key={c.id} className="flex items-center justify-between gap-2 px-3 py-2">
                    <div className="min-w-0"><div className="truncate font-medium">{c.name} {!c.isActive && <Badge variant="secondary">Off</Badge>}</div><div className="text-xs text-muted-foreground">{c.code} · deposit {formatMoney(c.depositValue)} · {c.holding} here</div></div>
                    {canManage && <Button size="sm" variant="ghost" aria-label={`Edit ${c.name}`} onClick={() => setEdit(c)}><Pencil /></Button>}
                  </div>
                ))}
              </div>
            </div>
          </div>
        </>
      )}
      {move && <MoveDialog board={b} start={move} onClose={() => setMove(null)} />}
      {edit && <ContainerDialog value={edit} onClose={() => setEdit(null)} />}
    </>
  )
}

function MoveDialog({ board, start, onClose }: { board: Board; start: { kind: Kind; supplier?: string; containerId?: string }; onClose: () => void }) {
  const qc = useQueryClient()
  const active = board.containers.filter((c) => c.isActive)
  const [f, setF] = useState({ id: uuid(), containerId: start.containerId ?? active[0]?.id ?? '', supplier: start.supplier ?? '', quantity: '', deposit: '', touched: false, reference: '', note: '' })
  const c = active.find((x) => x.id === f.containerId)
  const here = board.balances.find((x) => x.containerId === f.containerId && x.supplier.toLowerCase() === f.supplier.trim().toLowerCase())?.holding ?? 0
  const qty = Number(f.quantity) || 0
  // The usual deposit is filled in until the user types their own figure.
  const deposit = start.kind === 'Lost' ? 0 : f.touched ? Number(f.deposit) || 0 : qty * (c?.depositValue ?? 0)
  const k = KIND[start.kind]
  const save = useMutation({
    mutationFn: () => post('/api/inventory/returnables/movements', { id: f.id, containerId: f.containerId, supplier: f.supplier, kind: start.kind, quantity: qty, depositAmount: deposit, date: null, reference: f.reference || null, note: f.note || null }),
    onSuccess: () => { toast.success(`${qty} ${c?.name ?? ''} ${start.kind.toLowerCase()}`); qc.invalidateQueries({ queryKey: ['inv-returnables'] }); onClose() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={k.label} description={k.hint}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <Field label="Supplier">
            <Input required autoFocus={!start.supplier} maxLength={128} list="returnable-suppliers" placeholder="e.g. Guinness Ghana" value={f.supplier} onChange={(e) => setF({ ...f, supplier: e.target.value })} />
            <datalist id="returnable-suppliers">{board.suppliers.map((s) => <option key={s} value={s} />)}</datalist>
          </Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Returnable"><Select required value={f.containerId} onChange={(e) => setF({ ...f, containerId: e.target.value })}>{active.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</Select></Field>
            <Field label="How many" hint={start.kind !== 'Received' && f.supplier ? `${here} here from this supplier` : undefined}>
              <Input required autoFocus={!!start.supplier} inputMode="numeric" value={f.quantity} onChange={(e) => setF({ ...f, quantity: e.target.value.replace(/\D/g, '') })} />
            </Field>
          </div>
          {start.kind !== 'Lost' && (
            <Field label={k.money} hint={c ? `Usually ${formatMoney(c.depositValue)} each` : undefined}>
              <Input inputMode="decimal" value={f.touched ? f.deposit : deposit ? String(deposit) : ''} onChange={(e) => setF({ ...f, deposit: e.target.value, touched: true })} />
            </Field>
          )}
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Reference" hint="Optional: waybill or invoice"><Input maxLength={64} value={f.reference} onChange={(e) => setF({ ...f, reference: e.target.value })} /></Field>
            <Field label="Note" hint="Optional"><Input maxLength={256} value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} /></Field>
          </div>
          <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Cancel</Button><Button type="submit" loading={save.isPending} disabled={!qty || !f.containerId}>{k.verb}{qty ? ` ${qty}` : ''}</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function ContainerDialog({ value, onClose }: { value: Partial<Container>; onClose: () => void }) {
  const qc = useQueryClient()
  const [f, setF] = useState({ code: value.code ?? '', name: value.name ?? '', depositValue: String(value.depositValue ?? ''), isActive: value.isActive ?? true, sortOrder: value.sortOrder ?? 0 })
  const save = useMutation({
    mutationFn: () => { const body = { ...f, depositValue: Number(f.depositValue) || 0 }; return value.id ? put(`/api/inventory/returnables/${value.id}`, body) : post('/api/inventory/returnables', body) },
    onSuccess: () => { toast.success('Returnable saved'); qc.invalidateQueries({ queryKey: ['inv-returnables'] }); onClose() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={value.id ? `Edit ${value.name}` : 'New returnable'} description="Something a supplier lends against a deposit.">
        <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Code"><Input placeholder="Automatic" maxLength={16} value={f.code} onChange={(e) => setF({ ...f, code: e.target.value.toUpperCase() })} /></Field>
            <div className="sm:col-span-2"><Field label="Name"><Input required autoFocus maxLength={64} placeholder="Crate of 24 (Guinness)" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field></div>
          </div>
          <Field label="Deposit for one" hint="What the supplier charges for one that never comes back"><Input required inputMode="decimal" value={f.depositValue} onChange={(e) => setF({ ...f, depositValue: e.target.value })} /></Field>
          <SwitchField label="In use" checked={f.isActive} onCheckedChange={(v) => setF({ ...f, isActive: v })} />
          <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Cancel</Button><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
