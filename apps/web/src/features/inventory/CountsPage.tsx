import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Search } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { uuid, formatDateTime } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { LocationSelect, useLocations } from './shared'
import type { Count } from './types'

export function CountsPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [creating, setCreating] = useState(false)
  const [openId, setOpenId] = useState<string | null>(null)
  const q = useQuery({ queryKey: ['inv-counts'], queryFn: () => get<{ items: Count[] }>('/api/inventory/counts', { pageSize: 100 }) })
  return (
    <>
      <PageHeader title="Stock counts" description="Count sheet → submit → supervisor posts. Variance = counted − system quantity when the count started."
        actions={has('inventory.count') && <Button onClick={() => setCreating(true)}><Plus /> Start count</Button>} />
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <Table>
          <THead><TR><TH>Number</TH><TH>Started</TH><TH>Location</TH><TH>Scope</TH><TH>Counted</TH><TH className="text-right">Variance</TH><TH>Status</TH></TR></THead>
          <TBody>
            {q.data?.items.map((c) => (
              <TR key={c.id} className="cursor-pointer" onClick={() => setOpenId(c.id)}>
                <TD className="font-mono text-xs">{c.number}</TD>
                <TD className="text-muted-foreground">{formatDateTime(c.startedAt)}</TD>
                <TD>{c.locationName}</TD>
                <TD>{c.group ?? 'All items'}</TD>
                <TD>{c.linesCounted}</TD>
                <TD className={`text-right tabular-nums ${c.varianceValue < 0 ? 'text-destructive' : ''}`}>{formatMoney(c.varianceValue)}</TD>
                <TD><Badge variant={c.status === 'Posted' ? 'success' : c.status === 'Submitted' ? 'accent' : c.status === 'Open' ? 'warning' : 'secondary'}>{c.status}</Badge></TD>
              </TR>
            ))}
            {q.data?.items.length === 0 && <EmptyRow colSpan={7}>No counts yet.</EmptyRow>}
          </TBody>
        </Table>
      )}
      {creating && <CreateCountDialog onClose={() => setCreating(false)} onCreated={(id) => { setCreating(false); qc.invalidateQueries({ queryKey: ['inv-counts'] }); setOpenId(id) }} />}
      {openId && <CountSheet id={openId} onClose={() => { setOpenId(null); qc.invalidateQueries({ queryKey: ['inv-counts'] }) }} />}
    </>
  )
}

function CreateCountDialog({ onClose, onCreated }: { onClose: () => void; onCreated: (id: string) => void }) {
  const locations = useLocations()
  const groups = useQuery({ queryKey: ['inv-groups'], queryFn: () => get<string[]>('/api/inventory/items/groups') })
  const [loc, setLoc] = useState('')
  const [group, setGroup] = useState('')
  const m = useMutation({ mutationFn: () => post<Count>('/api/inventory/counts', { id: uuid(), locationId: loc, group: group || null, notes: null }), onSuccess: (c) => onCreated(c.id) })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Start a stock count" description="System quantities are frozen now; sales during the count do not change the variance.">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); m.mutate() }}>
          <Field label="Location"><LocationSelect value={loc} onChange={setLoc} locations={locations.data} /></Field>
          <Field label="Scope"><Select value={group} onChange={(e) => setGroup(e.target.value)}><option value="">All items</option>{groups.data?.map((g) => <option key={g}>{g}</option>)}</Select></Field>
          {m.error && <ErrorBox error={m.error} />}
          <DialogFooter><Button type="submit" disabled={!loc} loading={m.isPending}>Start</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function CountSheet({ id, onClose }: { id: string; onClose: () => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const q = useQuery({ queryKey: ['inv-count', id], queryFn: () => get<Count>(`/api/inventory/counts/${id}`) })
  const [entries, setEntries] = useState<Record<string, string>>({})
  const [search, setSearch] = useState('')
  const [hideSystem, setHideSystem] = useState(true)
  useEffect(() => { if (q.data) setEntries(Object.fromEntries(q.data.lines.map((l) => [l.id, l.countedQty == null ? '' : String(l.countedQty)]))) }, [q.data])
  const c = q.data
  const dirty = useMemo(() => c?.lines.some((l) => (entries[l.id] ?? '') !== (l.countedQty == null ? '' : String(l.countedQty))) ?? false, [c, entries])
  const save = useMutation({
    mutationFn: () => put<Count>(`/api/inventory/counts/${id}`, { lines: c!.lines.map((l) => ({ lineId: l.id, countedQty: entries[l.id] === '' || entries[l.id] === undefined ? null : Number(entries[l.id]) })) }),
    onSuccess: (r) => { qc.setQueryData(['inv-count', id], r); toast.success('Saved') },
  })
  const act = useMutation({
    mutationFn: async (a: 'submit' | 'post' | 'reopen' | 'cancel') => { if (dirty && c?.status === 'Open') await save.mutateAsync(); return post<Count>(`/api/inventory/counts/${id}/${a}`) },
    onSuccess: (r) => { qc.setQueryData(['inv-count', id], r); ['inv-stock', 'inv-alerts', 'inv-counts'].forEach((k) => qc.invalidateQueries({ queryKey: [k] })); toast.success(`${r.number}: ${r.status}`) },
  })
  if (!c) return <Dialog open onOpenChange={(o) => !o && onClose()}><DialogContent title="Count">{q.error ? <ErrorBox error={q.error} /> : <Loading />}</DialogContent></Dialog>
  const editable = c.status === 'Open'
  const showSystem = !hideSystem || c.status !== 'Open'
  const rows = c.lines.filter((l) => !search || l.itemName.toLowerCase().includes(search.toLowerCase()) || l.sku.toLowerCase().includes(search.toLowerCase()))
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`${c.number} · ${c.locationName}`} description={`${c.status} · ${c.group ?? 'All items'} · ${c.linesCounted}/${c.lines.length} counted · variance ${formatMoney(c.varianceValue)}`} className="max-w-3xl">
        <div className="flex flex-wrap items-center gap-3">
          <div className="relative flex-1"><Search className="absolute left-3 top-3 h-4 w-4 text-muted-foreground" /><Input className="pl-9" placeholder="Find item" value={search} onChange={(e) => setSearch(e.target.value)} /></div>
          {editable && has('inventory.count.approve') && <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={!hideSystem} onChange={(e) => setHideSystem(!e.target.checked)} /> Show system qty</label>}
        </div>
        <div className="max-h-[50dvh] overflow-y-auto">
          <Table>
            <THead><TR><TH>Item</TH>{showSystem && <TH className="text-right">System</TH>}<TH className="text-right">Counted</TH>{showSystem && <TH className="text-right">Variance</TH>}</TR></THead>
            <TBody>
              {rows.map((l) => {
                const counted = entries[l.id]
                const variance = counted === '' || counted === undefined ? null : Number(counted) - l.systemQty
                return (
                  <TR key={l.id}>
                    <TD>{l.itemName}<div className="text-xs text-muted-foreground">{l.sku} · {l.baseUnit}</div></TD>
                    {showSystem && <TD className="text-right tabular-nums">{l.systemQty}</TD>}
                    <TD className="text-right">{editable ? <Input className="ml-auto h-9 w-28 text-right" type="number" step="any" min={0} inputMode="decimal" value={counted ?? ''} onChange={(e) => setEntries({ ...entries, [l.id]: e.target.value })} /> : <span className="tabular-nums">{l.countedQty ?? '—'}</span>}</TD>
                    {showSystem && <TD className={`text-right tabular-nums ${variance && variance < 0 ? 'text-destructive' : variance && variance > 0 ? 'text-success' : ''}`}>{variance == null ? '—' : (variance > 0 ? '+' : '') + Math.round(variance * 10000) / 10000}</TD>}
                  </TR>
                )
              })}
              {rows.length === 0 && <EmptyRow colSpan={4}>No items.</EmptyRow>}
            </TBody>
          </Table>
        </div>
        {(save.error || act.error) && <ErrorBox error={save.error ?? act.error} />}
        <DialogFooter>
          {(c.status === 'Open' || c.status === 'Submitted') && has('inventory.count.approve') && <Button variant="ghost" onClick={() => { if (confirm('Cancel this count?')) act.mutate('cancel') }}>Cancel count</Button>}
          {editable && <Button variant="outline" disabled={!dirty} loading={save.isPending} onClick={() => save.mutate()}>Save</Button>}
          {editable && <Button onClick={() => act.mutate('submit')} loading={act.isPending}>Submit</Button>}
          {c.status === 'Submitted' && has('inventory.count.approve') && <Button variant="outline" onClick={() => act.mutate('reopen')}>Send back</Button>}
          {c.status === 'Submitted' && has('inventory.count.approve') && <Button onClick={() => { if (confirm(`Post variance of ${formatMoney(c.varianceValue)} to stock?`)) act.mutate('post') }} loading={act.isPending}>Approve & post</Button>}
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
