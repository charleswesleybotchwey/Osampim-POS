import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Camera, BedDouble, Clock, Wrench, Package, Receipt, CheckCircle2, AlertTriangle } from 'lucide-react'
import { apiBase, get, post } from '@/lib/api'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { PriorityBadge, StatusBadge, compressImage, fmtDate, fmtWhen, hours, money, todayIso, useAssets, useMoneyAccounts, useRooms, useSettings, useTechnicians } from './shared'
import type { StockItem, StockLocation, Ticket, TicketPriority, TicketSummary } from './types'

const PRIORITIES: TicketPriority[] = ['Urgent', 'High', 'Normal', 'Low']

export function TicketsPage() {
  const has = useSession((s) => s.has)
  const [view, setView] = useState<'open' | 'mine' | 'overdue' | 'done'>('open')
  const [search, setSearch] = useState(''); const [category, setCategory] = useState('')
  const settings = useSettings()
  const q = useQuery({
    queryKey: ['tickets', view, category, search],
    queryFn: () => get<TicketSummary[]>('/api/maintenance/tickets', { mine: view === 'mine' || undefined, overdue: view === 'overdue' || undefined, includeDone: view === 'done' || undefined,
      status: view === 'done' ? 'Closed' : undefined, category: category || undefined, search: search || undefined }),
    refetchInterval: 60_000,
  })
  const [report, setReport] = useState(false)
  const [open, setOpen] = useState<string | null>(null)
  return (
    <>
      <PageHeader title="Maintenance tickets" description="Faults and jobs from report to repair: photos, the technician, time and parts, outside costs. Rooms can be taken out of order while they are fixed."
        actions={<Button onClick={() => setReport(true)}><Plus /> Report a fault</Button>} />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        {(has('maintenance.view') ? (['open', 'mine', 'overdue', 'done'] as const) : (['mine'] as const)).map((v) => (
          <button key={v} onClick={() => setView(v)} className={cn('rounded-full border px-3 py-1 text-sm capitalize', view === v && 'border-primary bg-primary/10 font-medium')}>{v === 'done' ? 'Closed' : v}</button>
        ))}
        <Input className="h-9 w-56" placeholder="Search number, title, room" value={search} onChange={(e) => setSearch(e.target.value)} />
        <Select className="h-9 w-48" value={category} onChange={(e) => setCategory(e.target.value)}>
          <option value="">All categories</option>{(settings.data?.categories ?? []).map((c) => <option key={c}>{c}</option>)}
        </Select>
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : <TicketTable rows={q.data ?? []} onOpen={setOpen} />}
      {report && <ReportDialog onClose={() => setReport(false)} onCreated={(id) => { setReport(false); setOpen(id) }} />}
      {open && <TicketDialog id={open} onClose={() => setOpen(null)} />}
    </>
  )
}

export function TicketTable({ rows, onOpen }: { rows: TicketSummary[]; onOpen: (id: string) => void }) {
  return (
    <div className="overflow-x-auto">
      <Table>
        <THead><TR><TH>Ticket</TH><TH>Where</TH><TH>Priority</TH><TH>Status</TH><TH>Technician</TH><TH>Due</TH><TH className="text-right">Cost</TH></TR></THead>
        <TBody>
          {rows.length === 0 && <EmptyRow colSpan={7}>No tickets.</EmptyRow>}
          {rows.map((t) => (
            <TR key={t.id} className="cursor-pointer" onClick={() => onOpen(t.id)}>
              <TD><div className="font-medium">{t.title}</div><div className="text-xs text-muted-foreground"><span className="font-mono">{t.number}</span> · {t.category}{t.preventive && ' · preventive'}{t.photos > 0 && ` · ${t.photos} photo${t.photos > 1 ? 's' : ''}`}</div></TD>
              <TD className="text-sm">{t.roomNumber ? `Room ${t.roomNumber}` : t.location ?? t.assetName ?? '—'}{t.roomBlocked && <div className="flex items-center gap-1 text-xs text-destructive"><BedDouble className="h-3 w-3" /> out of order to {fmtDate(t.blockedUntil)}</div>}</TD>
              <TD><PriorityBadge p={t.priority} /></TD>
              <TD><StatusBadge s={t.status} /></TD>
              <TD className="text-sm">{t.assignedToName ?? <span className="text-muted-foreground">Unassigned</span>}</TD>
              <TD className={cn('whitespace-nowrap text-sm', t.overdue && 'font-medium text-destructive')}>{t.overdue && <AlertTriangle className="mr-1 inline h-3.5 w-3.5" />}{fmtWhen(t.dueAt)}</TD>
              <TD className="text-right tabular-nums">{t.totalCost ? money(t.totalCost) : '—'}</TD>
            </TR>
          ))}
        </TBody>
      </Table>
    </div>
  )
}

function ReportDialog({ onClose, onCreated }: { onClose: () => void; onCreated: (id: string) => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const manager = has('maintenance.manage')
  const settings = useSettings(); const rooms = useRooms(); const assets = useAssets(); const techs = useTechnicians(manager)
  const [f, setF] = useState({ title: '', description: '', category: '', priority: 'Normal' as TicketPriority, where: 'room' as 'room' | 'asset' | 'place', roomId: '', assetId: '', location: '',
    blockRoom: false, blockUntil: '', assignTo: '' })
  const [photos, setPhotos] = useState<{ name: string; contentType: string; data: string }[]>([])
  const set = (p: Partial<typeof f>) => setF({ ...f, ...p })
  useEffect(() => { if (!f.category && settings.data?.categories[0]) set({ category: settings.data.categories[0] }) }, [settings.data]) // eslint-disable-line react-hooks/exhaustive-deps
  const create = useMutation({
    mutationFn: () => post<Ticket>('/api/maintenance/tickets', {
      id: crypto.randomUUID(), title: f.title, description: f.description || null, category: f.category, priority: f.priority,
      location: f.where === 'place' ? f.location : null, roomId: f.where === 'room' ? f.roomId || null : null, assetId: f.where === 'asset' ? f.assetId || null : null,
      blockRoom: f.where === 'room' && f.blockRoom, blockUntil: f.blockRoom && f.blockUntil ? f.blockUntil : null, assignTo: f.assignTo || null, photos }),
    onSuccess: (t) => { toast.success(`${t.summary.number} reported`); qc.invalidateQueries({ queryKey: ['tickets'] }); qc.invalidateQueries({ queryKey: ['mnt-dashboard'] }); onCreated(t.summary.id) },
    onError: (e) => toast.error(e.message),
  })
  const addPhotos = async (files: FileList | null) => {
    if (!files) return
    const list = await Promise.all(Array.from(files).slice(0, 6 - photos.length).map(compressImage))
    setPhotos([...photos, ...list])
  }
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Report a fault" className="max-w-xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); create.mutate() }}>
          <Field label="What is wrong?"><Input value={f.title} onChange={(e) => set({ title: e.target.value })} required placeholder="AC leaking, no hot water, door lock jammed…" /></Field>
          <Field label="Details"><Textarea rows={2} value={f.description} onChange={(e) => set({ description: e.target.value })} /></Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Category"><Select value={f.category} onChange={(e) => set({ category: e.target.value })} required>{(settings.data?.categories ?? []).map((c) => <option key={c}>{c}</option>)}</Select></Field>
            <Field label="Priority"><Select value={f.priority} onChange={(e) => set({ priority: e.target.value as TicketPriority })}>{PRIORITIES.map((p) => <option key={p}>{p}</option>)}</Select></Field>
          </div>
          <div className="flex gap-1">
            {(['room', 'asset', 'place'] as const).map((w) => (
              <button key={w} type="button" onClick={() => set({ where: w })} className={cn('rounded-full border px-3 py-1 text-sm', f.where === w && 'border-primary bg-primary/10 font-medium')}>
                {w === 'room' ? 'A room' : w === 'asset' ? 'Equipment' : 'Somewhere else'}
              </button>
            ))}
          </div>
          {f.where === 'room' && (
            <div className="space-y-2">
              <Select value={f.roomId} onChange={(e) => set({ roomId: e.target.value })} required>
                <option value="">Room…</option>{(rooms.data ?? []).map((r) => <option key={r.id} value={r.id}>Room {r.number} · {r.roomType}{r.isOccupied ? ' · occupied' : ''}</option>)}
              </Select>
              {manager && (
                <div className="flex flex-wrap items-center gap-3 rounded-md border p-2 text-sm">
                  <label className="flex items-center gap-2"><input type="checkbox" checked={f.blockRoom} onChange={(e) => set({ blockRoom: e.target.checked })} /> Take the room out of order</label>
                  {f.blockRoom && <span className="flex items-center gap-2">until <Input className="h-8 w-40" type="date" min={todayIso()} value={f.blockUntil} onChange={(e) => set({ blockUntil: e.target.value })} /></span>}
                </div>
              )}
            </div>
          )}
          {f.where === 'asset' && (
            <Select value={f.assetId} onChange={(e) => set({ assetId: e.target.value })} required>
              <option value="">Equipment…</option>{(assets.data ?? []).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}{a.location ? ` (${a.location})` : ''}</option>)}
            </Select>
          )}
          {f.where === 'place' && <Input value={f.location} onChange={(e) => set({ location: e.target.value })} required placeholder="Lobby, pool deck, kitchen…" />}
          {manager && (
            <Field label="Assign to"><Select value={f.assignTo} onChange={(e) => set({ assignTo: e.target.value })}><option value="">Later</option>{(techs.data ?? []).map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</Select></Field>
          )}
          <div className="flex flex-wrap items-center gap-2">
            {photos.map((p, i) => (
              <button type="button" key={i} title="Remove" onClick={() => setPhotos(photos.filter((_, j) => j !== i))}>
                <img src={`data:${p.contentType};base64,${p.data}`} alt="" className="h-16 w-16 rounded-md border object-cover" />
              </button>
            ))}
            {photos.length < 6 && (
              <label className="flex h-16 w-16 cursor-pointer flex-col items-center justify-center rounded-md border border-dashed text-xs text-muted-foreground">
                <Camera className="h-5 w-5" /> Photo
                <input type="file" accept="image/*" capture="environment" multiple className="hidden" onChange={(e) => { addPhotos(e.target.files); e.target.value = '' }} />
              </label>
            )}
          </div>
          <DialogFooter><Button type="submit" loading={create.isPending}>Report</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function PhotoThumb({ ticketId, photoId, onOpen }: { ticketId: string; photoId: string; onOpen: (url: string) => void }) {
  const token = useSession((s) => s.accessToken)
  const [url, setUrl] = useState<string | null>(null)
  useEffect(() => {
    let u: string | null = null
    fetch(`${apiBase()}/api/maintenance/tickets/${ticketId}/photos/${photoId}`, { headers: { Authorization: `Bearer ${token}` } })
      .then((r) => (r.ok ? r.blob() : null)).then((b) => { if (b) { u = URL.createObjectURL(b); setUrl(u) } }).catch(() => {})
    return () => { if (u) URL.revokeObjectURL(u) }
  }, [ticketId, photoId, token])
  return url ? <button type="button" onClick={() => onOpen(url)}><img src={url} alt="" className="h-20 w-20 rounded-md border object-cover" /></button>
    : <div className="h-20 w-20 animate-pulse rounded-md bg-muted" />
}

const LOG_ICON: Record<string, typeof Clock> = { Work: Clock, Part: Package, Cost: Receipt, Assign: Wrench, Status: CheckCircle2 }

export function TicketDialog({ id, onClose }: { id: string; onClose: () => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const manager = has('maintenance.manage')
  const q = useQuery({ queryKey: ['ticket', id], queryFn: () => get<Ticket>(`/api/maintenance/tickets/${id}`) })
  const techs = useTechnicians(manager)
  const accounts = useMoneyAccounts('/api/maintenance/accounts', manager)
  const [panel, setPanel] = useState<'' | 'work' | 'part' | 'cost' | 'resolve' | 'hold' | 'cancel' | 'block' | 'reopen' | 'note'>('')
  const [big, setBig] = useState<string | null>(null)
  const done = (t: Ticket) => { qc.setQueryData(['ticket', id], t); qc.invalidateQueries({ queryKey: ['tickets'] }); qc.invalidateQueries({ queryKey: ['mnt-dashboard'] }); setPanel('') }
  const act = useMutation({ mutationFn: ({ path, body }: { path: string; body: unknown }) => post<Ticket>(`/api/maintenance/tickets/${id}/${path}`, body), onSuccess: done, onError: (e) => toast.error(e.message) })
  const t = q.data
  if (q.isLoading) return null
  const s = t?.summary
  const open = s && !['Resolved', 'Closed', 'Cancelled'].includes(s.status)
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={s ? `${s.number} · ${s.title}` : 'Ticket'} className="max-w-3xl">
        {q.error ? <ErrorBox error={q.error} /> : t && s && (
          <div className="space-y-4">
            <div className="flex flex-wrap items-center gap-2 text-sm">
              <PriorityBadge p={s.priority} /><StatusBadge s={s.status} />
              <span className="text-muted-foreground">{s.category} · {s.roomNumber ? `Room ${s.roomNumber}` : s.location ?? s.assetName} · reported by {s.reportedByName} {fmtWhen(s.reportedAt)}</span>
              {s.overdue && <span className="font-medium text-destructive">Overdue (due {fmtWhen(s.dueAt)})</span>}
              {s.roomBlocked && <span className="flex items-center gap-1 text-destructive"><BedDouble className="h-4 w-4" /> Out of order until {fmtDate(s.blockedUntil)}</span>}
            </div>
            {t.description && <p className="text-sm">{t.description}</p>}
            {t.photoList.length > 0 && <div className="flex flex-wrap gap-2">{t.photoList.map((p) => <PhotoThumb key={p.id} ticketId={id} photoId={p.id} onOpen={setBig} />)}</div>}
            <div className="grid gap-3 sm:grid-cols-4">
              <div className="rounded-lg border p-3"><div className="text-xs text-muted-foreground">Technician</div>
                {manager && open ? (
                  <Select className="mt-1 h-8" value={t.assignedTo ?? ''} onChange={(e) => act.mutate({ path: 'assign', body: { userId: e.target.value || null } })}>
                    <option value="">Unassigned</option>{(techs.data ?? []).map((u) => <option key={u.id} value={u.id}>{u.name}</option>)}
                  </Select>) : <div className="font-medium">{s.assignedToName ?? '—'}</div>}
              </div>
              <div className="rounded-lg border p-3"><div className="text-xs text-muted-foreground">Labour</div><div className="font-medium">{hours(t.labourMinutes)}</div><div className="text-xs tabular-nums">{money(t.labourCost)}</div></div>
              <div className="rounded-lg border p-3"><div className="text-xs text-muted-foreground">Parts</div><div className="font-medium tabular-nums">{money(t.partsCost)}</div></div>
              <div className="rounded-lg border p-3"><div className="text-xs text-muted-foreground">Outside costs</div><div className="font-medium tabular-nums">{money(t.externalCost)}</div></div>
            </div>
            {t.resolution && <div className="rounded-lg border border-success/40 bg-success/5 p-3 text-sm"><b>Fix:</b> {t.resolution}</div>}
            {manager && open && (
              <div className="flex flex-wrap gap-2">
                {s.status !== 'InProgress' && <Button size="sm" onClick={() => act.mutate({ path: 'status', body: { status: 'InProgress', note: null } })}>Start work</Button>}
                <Button size="sm" variant="outline" onClick={() => setPanel('work')}><Clock /> Log time</Button>
                <Button size="sm" variant="outline" onClick={() => setPanel('part')}><Package /> Use a part</Button>
                <Button size="sm" variant="outline" onClick={() => setPanel('cost')}><Receipt /> Outside cost</Button>
                {t.roomId && <Button size="sm" variant="outline" onClick={() => setPanel('block')}><BedDouble /> {s.roomBlocked ? 'Room block' : 'Block room'}</Button>}
                {s.status !== 'OnHold' && <Button size="sm" variant="outline" onClick={() => setPanel('hold')}>Hold</Button>}
                <Button size="sm" variant="ghost" onClick={() => setPanel('cancel')}>Cancel ticket</Button>
                <Button size="sm" className="ml-auto" onClick={() => setPanel('resolve')}><CheckCircle2 /> Resolve</Button>
              </div>
            )}
            {s.status === 'Resolved' && (
              <div className="flex gap-2">
                <Button size="sm" onClick={() => act.mutate({ path: 'close', body: { reopen: false, note: null } })}>Close — fixed</Button>
                <Button size="sm" variant="outline" onClick={() => setPanel('reopen')}>Not fixed — reopen</Button>
              </div>
            )}
            {panel && <ActionPanel panel={panel} ticket={t} accounts={accounts.data ?? []} busy={act.isPending}
              onSubmit={(path, body) => act.mutate({ path, body })} onCancel={() => setPanel('')} />}
            <div>
              <div className="mb-2 flex items-center justify-between"><h3 className="text-sm font-semibold">History</h3>
                <Button size="sm" variant="ghost" onClick={() => setPanel('note')}>Add note</Button></div>
              <ol className="space-y-2 border-l pl-4">
                {t.log.map((l, i) => {
                  const Icon = LOG_ICON[l.kind] ?? Clock
                  return (
                    <li key={i} className="relative text-sm">
                      <Icon className="absolute -left-[1.4rem] top-0.5 h-3.5 w-3.5 rounded-full bg-background text-muted-foreground" />
                      <span>{l.text}</span>{l.minutes > 0 && <span className="text-muted-foreground"> · {hours(l.minutes)}</span>}{l.amount !== 0 && <span className="tabular-nums text-muted-foreground"> · {money(l.amount)}</span>}
                      <div className="text-xs text-muted-foreground">{l.byName} · {fmtWhen(l.at)}</div>
                    </li>
                  )
                })}
              </ol>
            </div>
            {t.parts.length > 0 && (
              <Table>
                <THead><TR><TH>Part</TH><TH className="text-right">Qty</TH><TH>Issue</TH><TH className="text-right">Cost</TH></TR></THead>
                <TBody>{t.parts.map((p) => <TR key={p.id}><TD>{p.itemName}</TD><TD className="text-right tabular-nums">{p.qty}</TD><TD className="font-mono text-xs">{p.stockDocumentNumber}</TD><TD className="text-right tabular-nums">{money(p.amount)}</TD></TR>)}</TBody>
              </Table>
            )}
          </div>
        )}
        {big && <div className="fixed inset-0 z-[60] flex items-center justify-center bg-black/80 p-4" onClick={() => setBig(null)}><img src={big} alt="" className="max-h-full max-w-full rounded-lg" /></div>}
      </DialogContent>
    </Dialog>
  )
}

function ActionPanel({ panel, ticket, accounts, busy, onSubmit, onCancel }: {
  panel: string; ticket: Ticket; accounts: { id: string; code: string; name: string }[]; busy: boolean; onSubmit: (path: string, body: unknown) => void; onCancel: () => void
}) {
  const [text, setText] = useState(''); const [minutes, setMinutes] = useState('60'); const [labour, setLabour] = useState('0')
  const [amount, setAmount] = useState(''); const [account, setAccount] = useState(''); const [until, setUntil] = useState(ticket.summary.blockedUntil ?? '')
  const [search, setSearch] = useState(''); const [item, setItem] = useState<StockItem | null>(null); const [location, setLocation] = useState(''); const [qty, setQty] = useState('1')
  const items = useQuery({ queryKey: ['mnt-items', search], enabled: panel === 'part', queryFn: () => get<StockItem[]>('/api/maintenance/stock/items', { search: search || undefined }) })
  const locations = useQuery({ queryKey: ['mnt-locations'], enabled: panel === 'part', queryFn: () => get<StockLocation[]>('/api/maintenance/stock/locations') })
  useEffect(() => { if (!location && locations.data?.[0]) setLocation(locations.data[0].id) }, [locations.data, location])
  const submit = (e: React.FormEvent) => {
    e.preventDefault()
    switch (panel) {
      case 'work': return onSubmit('work', { minutes: Number(minutes), labourCost: Number(labour) || 0, note: text })
      case 'part': return item && onSubmit('parts', { id: crypto.randomUUID(), locationId: location, itemId: item.id, qty: Number(qty) })
      case 'cost': return onSubmit('costs', { id: crypto.randomUUID(), description: text, amount: Number(amount), paidFromAccountId: account || null })
      case 'resolve': return onSubmit('resolve', { resolution: text })
      case 'hold': return onSubmit('status', { status: 'OnHold', note: text })
      case 'cancel': return onSubmit('status', { status: 'Cancelled', note: text })
      case 'reopen': return onSubmit('close', { reopen: true, note: text })
      case 'note': return onSubmit('notes', { text })
      case 'block': return onSubmit('block', { block: true, until })
    }
  }
  const title: Record<string, string> = { work: 'Log time', part: 'Use a part from stores', cost: 'Outside cost', resolve: 'What was done to fix it?', hold: 'Why is it on hold?',
    cancel: 'Why cancel?', reopen: 'What is still wrong?', note: 'Note', block: 'Room out of order' }
  return (
    <form onSubmit={submit} className="space-y-2 rounded-lg border bg-muted/30 p-3">
      <div className="text-sm font-medium">{title[panel]}</div>
      {panel === 'work' && <div className="grid gap-2 sm:grid-cols-3">
        <Input type="number" min={1} max={1440} value={minutes} onChange={(e) => setMinutes(e.target.value)} placeholder="Minutes" required />
        <Input type="number" min={0} step="0.01" value={labour} onChange={(e) => setLabour(e.target.value)} placeholder="Labour cost" />
        <Input value={text} onChange={(e) => setText(e.target.value)} placeholder="What was done" required />
      </div>}
      {panel === 'part' && <div className="space-y-2">
        <div className="grid gap-2 sm:grid-cols-3">
          <Select value={location} onChange={(e) => setLocation(e.target.value)} required>{(locations.data ?? []).map((l) => <option key={l.id} value={l.id}>{l.name}</option>)}</Select>
          <Input placeholder="Search stores" value={search} onChange={(e) => setSearch(e.target.value)} />
          <Input type="number" min={0.001} step="any" value={qty} onChange={(e) => setQty(e.target.value)} required />
        </div>
        <div className="flex max-h-32 flex-wrap gap-1 overflow-y-auto">
          {(items.data ?? []).map((i) => <button type="button" key={i.id} onClick={() => setItem(i)} className={cn('rounded border px-2 py-1 text-xs', item?.id === i.id && 'border-primary bg-primary/10')}>{i.name} <span className="text-muted-foreground">{i.sku} · {i.baseUnit}</span></button>)}
        </div>
      </div>}
      {panel === 'cost' && <div className="grid gap-2 sm:grid-cols-3">
        <Input value={text} onChange={(e) => setText(e.target.value)} placeholder="Contractor, spare bought…" required />
        <Input type="number" min={0.01} step="0.01" value={amount} onChange={(e) => setAmount(e.target.value)} placeholder="Amount" required />
        <Select value={account} onChange={(e) => setAccount(e.target.value)}><option value="">Not paid yet (bill through payables)</option>{accounts.map((a) => <option key={a.id} value={a.id}>Paid from {a.code} {a.name}</option>)}</Select>
      </div>}
      {panel === 'block' && <div className="flex flex-wrap items-center gap-2 text-sm">Out of order until <Input className="h-9 w-44" type="date" min={todayIso()} value={until} onChange={(e) => setUntil(e.target.value)} required />
        {ticket.summary.roomBlocked && <Button type="button" size="sm" variant="ghost" onClick={() => onSubmit('block', { block: false, until: null })}>Put back in service</Button>}</div>}
      {['resolve', 'hold', 'cancel', 'reopen', 'note'].includes(panel) && <Textarea rows={2} value={text} onChange={(e) => setText(e.target.value)} required />}
      <div className="flex justify-end gap-2"><Button type="button" size="sm" variant="ghost" onClick={onCancel}>Back</Button><Button type="submit" size="sm" loading={busy} disabled={panel === 'part' && !item}>Save</Button></div>
    </form>
  )
}
