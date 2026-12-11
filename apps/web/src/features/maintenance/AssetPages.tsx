import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, ShieldCheck, Trash2 } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { StatusBadge, fmtDate, money, todayIso, useAssets, useMoneyAccounts, useRooms, useSettings } from './shared'
import { TicketDialog, TicketTable } from './TicketsPage'
import type { Asset, AssetHistory, DepPreview, DepRun } from './types'

export function AssetsPage() {
  const has = useSession((s) => s.has)
  const [disposed, setDisposed] = useState(false)
  const [search, setSearch] = useState(''); const [category, setCategory] = useState('')
  const assets = useAssets(disposed)
  const settings = useSettings()
  const [edit, setEdit] = useState<Asset | 'new' | null>(null)
  const [open, setOpen] = useState<string | null>(null)
  const rows = (assets.data ?? []).filter((a) => (!category || a.category === category) && (!search || `${a.code} ${a.name} ${a.serial ?? ''} ${a.location ?? ''}`.toLowerCase().includes(search.toLowerCase())))
  const cost = rows.reduce((s, a) => s + (a.status === 'Disposed' ? 0 : a.cost), 0); const book = rows.reduce((s, a) => s + (a.status === 'Disposed' ? 0 : a.bookValue), 0)
  return (
    <>
      <PageHeader title="Asset register" description="Equipment, plant, furniture and vehicles: where they are, warranties, meters, repair history and book value after straight-line depreciation."
        actions={has('assets.manage') && <Button onClick={() => setEdit('new')}><Plus /> Asset</Button>} />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <Input className="h-9 w-56" placeholder="Search code, name, serial, place" value={search} onChange={(e) => setSearch(e.target.value)} />
        <Select className="h-9 w-48" value={category} onChange={(e) => setCategory(e.target.value)}><option value="">All categories</option>{(settings.data?.categories ?? []).map((c) => <option key={c}>{c}</option>)}</Select>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={disposed} onChange={(e) => setDisposed(e.target.checked)} /> Show disposed</label>
        <span className="ml-auto text-sm text-muted-foreground">Cost <b className="tabular-nums text-foreground">{money(cost)}</b> · book value <b className="tabular-nums text-foreground">{money(book)}</b></span>
      </div>
      {assets.isLoading ? <Loading /> : assets.error ? <ErrorBox error={assets.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Asset</TH><TH>Where</TH><TH>Status</TH><TH>Warranty</TH><TH className="text-right">Cost</TH><TH className="text-right">Book value</TH><TH className="text-right">Repairs</TH></TR></THead>
            <TBody>
              {rows.length === 0 && <EmptyRow colSpan={7}>No assets registered.</EmptyRow>}
              {rows.map((a) => (
                <TR key={a.id} className="cursor-pointer" onClick={() => setOpen(a.id)}>
                  <TD><div className="font-medium">{a.name}{a.isCritical && <span className="ml-1 text-xs text-destructive">critical</span>}</div><div className="text-xs text-muted-foreground"><span className="font-mono">{a.code}</span> · {a.category}{a.make && ` · ${a.make} ${a.model ?? ''}`}</div></TD>
                  <TD className="text-sm">{a.roomNumber ? `Room ${a.roomNumber}` : a.location ?? '—'}{a.meterUnit && <div className="text-xs text-muted-foreground">{a.currentMeter.toLocaleString()} {a.meterUnit}</div>}</TD>
                  <TD><StatusBadge s={a.status} />{a.openTickets > 0 && <div className="text-xs text-muted-foreground">{a.openTickets} open ticket{a.openTickets > 1 ? 's' : ''}</div>}</TD>
                  <TD className="text-sm">{a.warrantyUntil ? <span className={cn(a.underWarranty ? 'text-success' : 'text-muted-foreground')}>{a.underWarranty && <ShieldCheck className="mr-1 inline h-3.5 w-3.5" />}{fmtDate(a.warrantyUntil)}</span> : '—'}</TD>
                  <TD className="text-right tabular-nums">{money(a.cost)}</TD>
                  <TD className="text-right tabular-nums">{money(a.bookValue)}</TD>
                  <TD className="text-right tabular-nums">{a.repairCost ? money(a.repairCost) : '—'}</TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      {has('assets.view') && <DepreciationCard />}
      {edit && <AssetDialog asset={edit === 'new' ? null : edit} onClose={() => setEdit(null)} />}
      {open && <AssetHistoryDialog id={open} onClose={() => setOpen(null)} onEdit={(a) => { setOpen(null); setEdit(a) }} />}
    </>
  )
}

function AssetDialog({ asset, onClose }: { asset: Asset | null; onClose: () => void }) {
  const qc = useQueryClient()
  const settings = useSettings(); const rooms = useRooms(); const accounts = useMoneyAccounts('/api/assets/accounts', !asset)
  const a = asset
  const [f, setF] = useState({ code: a?.code ?? '', name: a?.name ?? '', category: a?.category ?? '', location: a?.location ?? '', roomId: a?.roomId ?? '', serial: a?.serial ?? '', make: a?.make ?? '',
    model: a?.model ?? '', supplier: a?.supplier ?? '', purchaseDate: a?.purchaseDate ?? todayIso(), cost: String(a?.cost ?? ''), salvage: String(a?.salvageValue ?? 0), life: String(a?.usefulLifeMonths ?? 60),
    start: a?.depreciationStart ?? '', warranty: a?.warrantyUntil ?? '', meterUnit: a?.meterUnit ?? '', critical: a?.isCritical ?? false, notes: a?.notes ?? '', paidFrom: '', status: a?.status ?? 'InService' })
  const set = (p: Partial<typeof f>) => setF({ ...f, ...p })
  const locked = !!a?.depreciatedTo
  const save = useMutation({
    mutationFn: () => {
      const n = (s: string) => s.trim() || null
      const body = { code: f.code, name: f.name, category: f.category || settings.data?.categories[0], location: n(f.location), roomId: f.roomId || null, serial: n(f.serial), make: n(f.make), model: n(f.model),
        supplier: n(f.supplier), purchaseDate: f.purchaseDate || null, cost: Number(f.cost) || 0, salvageValue: Number(f.salvage) || 0, usefulLifeMonths: Number(f.life) || 0, depreciationStart: f.start || null,
        warrantyUntil: f.warranty || null, meterUnit: n(f.meterUnit), isCritical: f.critical, notes: n(f.notes), paidFromAccountId: f.paidFrom || null, status: a ? f.status : null }
      return a ? put<Asset>(`/api/assets/${a.id}`, body) : post<Asset>('/api/assets', body)
    },
    onSuccess: (x) => { toast.success(`${x.code} saved`); qc.invalidateQueries({ queryKey: ['assets'] }); qc.invalidateQueries({ queryKey: ['asset', x.id] }); onClose() },
    onError: (e) => toast.error(e.message),
  })
  const monthly = (Number(f.life) || 0) > 0 ? Math.max(0, (Number(f.cost) || 0) - (Number(f.salvage) || 0)) / Number(f.life) : 0
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={a ? `${a.code} · ${a.name}` : 'Register an asset'} className="max-w-2xl">
        <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Code"><Input placeholder="Automatic" value={f.code} onChange={(e) => set({ code: e.target.value.toUpperCase() })} /></Field>
            <Field label="Name" className="sm:col-span-2"><Input value={f.name} onChange={(e) => set({ name: e.target.value })} required /></Field>
            <Field label="Category"><Select value={f.category} onChange={(e) => set({ category: e.target.value })} required><option value="">…</option>{(settings.data?.categories ?? []).map((c) => <option key={c}>{c}</option>)}</Select></Field>
            <Field label="Room"><Select value={f.roomId} onChange={(e) => set({ roomId: e.target.value })}><option value="">Not in a room</option>{(rooms.data ?? []).map((r) => <option key={r.id} value={r.id}>Room {r.number}</option>)}</Select></Field>
            <Field label="Location"><Input value={f.location} onChange={(e) => set({ location: e.target.value })} placeholder="Plant room, kitchen…" /></Field>
            <Field label="Make"><Input value={f.make} onChange={(e) => set({ make: e.target.value })} /></Field>
            <Field label="Model"><Input value={f.model} onChange={(e) => set({ model: e.target.value })} /></Field>
            <Field label="Serial"><Input value={f.serial} onChange={(e) => set({ serial: e.target.value })} /></Field>
            <Field label="Supplier"><Input value={f.supplier} onChange={(e) => set({ supplier: e.target.value })} /></Field>
            <Field label="Warranty until"><Input type="date" value={f.warranty} onChange={(e) => set({ warranty: e.target.value })} /></Field>
            <Field label="Meter (hours, km)"><Input value={f.meterUnit} onChange={(e) => set({ meterUnit: e.target.value })} placeholder="Generators, vehicles" /></Field>
          </div>
          <div className="grid gap-3 rounded-lg border p-3 sm:grid-cols-4">
            <Field label="Purchase date"><Input type="date" value={f.purchaseDate} onChange={(e) => set({ purchaseDate: e.target.value })} disabled={locked} /></Field>
            <Field label="Cost"><Input type="number" min={0} step="0.01" value={f.cost} onChange={(e) => set({ cost: e.target.value })} disabled={!!a} required /></Field>
            <Field label="Salvage value"><Input type="number" min={0} step="0.01" value={f.salvage} onChange={(e) => set({ salvage: e.target.value })} disabled={locked} /></Field>
            <Field label="Life (months)"><Input type="number" min={0} value={f.life} onChange={(e) => set({ life: e.target.value })} disabled={locked} /></Field>
            {!a && <Field label="Paid from" className="sm:col-span-2"><Select value={f.paidFrom} onChange={(e) => set({ paidFrom: e.target.value })}>
              <option value="">Already owned (opening balance)</option>{(accounts.data ?? []).map((x) => <option key={x.id} value={x.id}>{x.code} {x.name}</option>)}</Select></Field>}
            <div className="self-end pb-2 text-sm text-muted-foreground sm:col-span-2">Depreciation {money(Math.round(monthly * 100) / 100)} a month{locked && ' · basis locked once posted'}</div>
          </div>
          <div className="flex flex-wrap items-center gap-4">
            <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.critical} onChange={(e) => set({ critical: e.target.checked })} /> Critical (guest-facing or safety)</label>
            {a && <Select className="h-9 w-40" value={f.status} onChange={(e) => set({ status: e.target.value as Asset['status'] })}><option value="InService">In service</option><option value="UnderRepair">Under repair</option><option value="Retired">Retired</option></Select>}
          </div>
          <Field label="Notes"><Textarea rows={2} value={f.notes} onChange={(e) => set({ notes: e.target.value })} /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending}>{a ? 'Save' : 'Register'}</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function AssetHistoryDialog({ id, onClose, onEdit }: { id: string; onClose: () => void; onEdit: (a: Asset) => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const q = useQuery({ queryKey: ['asset', id], queryFn: () => get<AssetHistory>(`/api/assets/${id}`) })
  const accounts = useMoneyAccounts('/api/assets/accounts', has('assets.manage'))
  const [dispose, setDispose] = useState(false)
  const [d, setD] = useState({ date: todayIso(), proceeds: '0', account: '', reason: '' })
  const [ticket, setTicket] = useState<string | null>(null)
  const gone = useMutation({
    mutationFn: () => post<Asset>(`/api/assets/${id}/dispose`, { date: d.date, proceeds: Number(d.proceeds) || 0, accountId: d.account || null, reason: d.reason }),
    onSuccess: () => { toast.success('Asset disposed of and written off'); qc.invalidateQueries({ queryKey: ['assets'] }); qc.invalidateQueries({ queryKey: ['asset', id] }); setDispose(false) },
    onError: (e) => toast.error(e.message),
  })
  const h = q.data; const a = h?.asset
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={a ? `${a.code} · ${a.name}` : 'Asset'} className="max-w-3xl">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : a && h && (
          <div className="space-y-4">
            <div className="grid gap-3 sm:grid-cols-4">
              <Card className="p-3"><div className="text-xs text-muted-foreground">Cost</div><div className="font-semibold tabular-nums">{money(a.cost)}</div><div className="text-xs text-muted-foreground">{fmtDate(a.purchaseDate)}</div></Card>
              <Card className="p-3"><div className="text-xs text-muted-foreground">Depreciated</div><div className="font-semibold tabular-nums">{money(a.accumulatedDepreciation)}</div><div className="text-xs text-muted-foreground">{money(a.monthlyDepreciation)}/month</div></Card>
              <Card className="p-3"><div className="text-xs text-muted-foreground">Book value</div><div className="font-semibold tabular-nums">{money(a.bookValue)}</div></Card>
              <Card className="p-3"><div className="text-xs text-muted-foreground">Repairs to date</div><div className="font-semibold tabular-nums">{money(a.repairCost)}</div><div className="text-xs text-muted-foreground">{h.tickets.length} tickets</div></Card>
            </div>
            <div className="text-sm text-muted-foreground">{[a.category, a.make && `${a.make} ${a.model ?? ''}`, a.serial && `S/N ${a.serial}`, a.roomNumber ? `Room ${a.roomNumber}` : a.location, a.supplier && `from ${a.supplier}`,
              a.warrantyUntil && `warranty to ${fmtDate(a.warrantyUntil)}`, a.meterUnit && `${a.currentMeter.toLocaleString()} ${a.meterUnit}`].filter(Boolean).join(' · ')}</div>
            {a.notes && <p className="text-sm">{a.notes}</p>}
            <div><h3 className="mb-2 text-sm font-semibold">Repair history</h3><TicketTable rows={h.tickets} onOpen={setTicket} /></div>
            {h.schedules.length > 0 && <div className="text-sm"><b>Preventive:</b> {h.schedules.map((s) => `${s.title} (next ${fmtDate(s.nextDue)})`).join('; ')}</div>}
            {h.fuel.length > 0 && (
              <Table><THead><TR><TH>Fuel</TH><TH className="text-right">Litres</TH><TH className="text-right">Meter</TH><TH className="text-right">Per {a.meterUnit ?? 'unit'}</TH><TH className="text-right">Amount</TH></TR></THead>
                <TBody>{h.fuel.slice(0, 8).map((f) => <TR key={f.id}><TD className="text-sm">{fmtDate(f.date)}</TD><TD className="text-right tabular-nums">{f.litres}</TD><TD className="text-right tabular-nums">{f.meter || '—'}</TD><TD className="text-right tabular-nums">{f.consumption ?? '—'}</TD><TD className="text-right tabular-nums">{money(f.amount)}</TD></TR>)}</TBody></Table>
            )}
            {h.depreciation.length > 0 && <div className="text-xs text-muted-foreground">Depreciation posted: {h.depreciation.slice(0, 12).map((x) => `${x.month}/${x.year} ${money(x.amount)}`).join(' · ')}</div>}
            {dispose && (
              <form className="grid gap-2 rounded-lg border p-3 sm:grid-cols-4" onSubmit={(e) => { e.preventDefault(); gone.mutate() }}>
                <div className="text-sm font-medium sm:col-span-4">Dispose of the asset — book value {money(a.bookValue)}</div>
                <Input type="date" value={d.date} max={todayIso()} onChange={(e) => setD({ ...d, date: e.target.value })} required />
                <Input type="number" min={0} step="0.01" placeholder="Sold for" value={d.proceeds} onChange={(e) => setD({ ...d, proceeds: e.target.value })} />
                <Select value={d.account} onChange={(e) => setD({ ...d, account: e.target.value })}><option value="">Proceeds into…</option>{(accounts.data ?? []).map((x) => <option key={x.id} value={x.id}>{x.code} {x.name}</option>)}</Select>
                <Input placeholder="Sold, scrapped, stolen…" value={d.reason} onChange={(e) => setD({ ...d, reason: e.target.value })} required />
                <div className="flex justify-end gap-2 sm:col-span-4"><Button type="button" size="sm" variant="ghost" onClick={() => setDispose(false)}>Back</Button><Button type="submit" size="sm" variant="destructive" loading={gone.isPending}>Dispose</Button></div>
              </form>
            )}
            {has('assets.manage') && a.status !== 'Disposed' && (
              <DialogFooter>
                <Button variant="ghost" onClick={() => setDispose(true)}><Trash2 /> Dispose</Button>
                <Button variant="outline" onClick={() => onEdit(a)}>Edit</Button>
              </DialogFooter>
            )}
          </div>
        )}
        {ticket && <TicketDialog id={ticket} onClose={() => setTicket(null)} />}
      </DialogContent>
    </Dialog>
  )
}

function DepreciationCard() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const d = new Date(); d.setDate(1); d.setMonth(d.getMonth() - 1)
  const [ym, setYm] = useState(`${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`)
  const [year, month] = ym.split('-').map(Number)
  const preview = useQuery({ queryKey: ['dep-preview', ym], queryFn: () => get<DepPreview>('/api/assets/depreciation/preview', { year, month }) })
  const runs = useQuery({ queryKey: ['dep-runs'], queryFn: () => get<DepRun[]>('/api/assets/depreciation') })
  const run = useMutation({
    mutationFn: () => post<DepRun>('/api/assets/depreciation', { year, month }),
    onSuccess: (r) => { toast.success(`Depreciation ${month}/${year} posted: ${money(r.total)}`); qc.invalidateQueries({ queryKey: ['dep-preview'] }); qc.invalidateQueries({ queryKey: ['dep-runs'] }); qc.invalidateQueries({ queryKey: ['assets'] }) },
    onError: (e) => toast.error(e.message),
  })
  const p = preview.data
  return (
    <Card className="mt-6 space-y-3 p-4">
      <div className="flex flex-wrap items-center gap-2">
        <h2 className="font-semibold">Monthly depreciation</h2>
        <Input className="ml-auto h-9 w-44" type="month" value={ym} onChange={(e) => setYm(e.target.value)} />
        {has('assets.manage') && <Button size="sm" disabled={!p || p.alreadyPosted} loading={run.isPending} onClick={() => run.mutate()}>{p?.alreadyPosted ? 'Posted' : `Post ${p ? money(p.total) : ''}`}</Button>}
      </div>
      <p className="text-xs text-muted-foreground">Straight line on cost less salvage, months missed are caught up; posts Dr depreciation / Cr accumulated depreciation. Months are posted in order.</p>
      {p && p.lines.length > 0 && !p.alreadyPosted && (
        <Table><THead><TR><TH>Asset</TH><TH className="text-right">Months</TH><TH className="text-right">Depreciation</TH><TH className="text-right">Book value after</TH></TR></THead>
          <TBody>{p.lines.map((l) => <TR key={l.assetId}><TD className="text-sm">{l.code} · {l.name}</TD><TD className="text-right">{l.months}</TD><TD className="text-right tabular-nums">{money(l.amount)}</TD><TD className="text-right tabular-nums">{money(l.bookValueAfter)}</TD></TR>)}</TBody></Table>
      )}
      {(runs.data ?? []).length > 0 && <div className="text-sm text-muted-foreground">Posted: {runs.data!.slice(0, 12).map((r) => `${r.month}/${r.year} ${money(r.total)}`).join(' · ')}</div>}
    </Card>
  )
}
