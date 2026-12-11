import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Upload, Download, Trash2, FileX } from 'lucide-react'
import { apiBase, del, get, post, put } from '@/lib/api'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { useOutlets } from '@/features/reports/shared'
import type { User } from '@/features/settings/types'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { BalanceText, StatusBadge, fmtDate, money, todayIso, useVendors } from './shared'
import type { Contract, RentPeriod, Vendor } from './types'

export function VendorsPage() {
  const has = useSession((s) => s.has)
  const [inactive, setInactive] = useState(false)
  const vendors = useVendors(inactive)
  const [open, setOpen] = useState<string | 'new' | null>(null)
  const [search, setSearch] = useState('')
  const list = (vendors.data ?? []).filter((v) => !search || `${v.name} ${v.code} ${v.businessType}`.toLowerCase().includes(search.toLowerCase()))
  return (
    <>
      <PageHeader title="Vendors and tenants" description="Concessionaires and tenants trading on the premises: their outlets and logins, contracts, documents and meters. Their sales are collected by the hotel and settled on monthly statements."
        actions={has('vendors.manage') && <Button onClick={() => setOpen('new')}><Plus /> Vendor</Button>} />
      <div className="mb-3 flex flex-wrap items-center gap-3">
        <Input className="h-9 w-64" placeholder="Search name, code or business" value={search} onChange={(e) => setSearch(e.target.value)} />
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={inactive} onChange={(e) => setInactive(e.target.checked)} /> Show inactive</label>
      </div>
      {vendors.isLoading ? <Loading /> : vendors.error ? <ErrorBox error={vendors.error} /> : (
        <div className="overflow-x-auto">
          <Table>
            <THead><TR><TH>Vendor</TH><TH>Outlets</TH><TH>Contract</TH><TH>Last statement</TH><TH className="text-right">Balance</TH></TR></THead>
            <TBody>
              {list.length === 0 && <EmptyRow colSpan={5}>No vendors yet.</EmptyRow>}
              {list.map((v) => (
                <TR key={v.id} className={cn('cursor-pointer', !v.isActive && 'opacity-60')} onClick={() => setOpen(v.id)}>
                  <TD><div className="font-medium">{v.name}</div><div className="text-xs text-muted-foreground">{v.code} · {v.businessType}{v.phone && ` · ${v.phone}`}</div></TD>
                  <TD className="text-sm">{v.outlets.map((o) => o.name).join(', ') || '—'}</TD>
                  <TD className="text-sm"><ContractLine c={v.contract} /></TD>
                  <TD className="text-sm">{fmtDate(v.lastStatementTo)}</TD>
                  <TD className="text-right text-sm"><BalanceText value={v.balance} /></TD>
                </TR>
              ))}
            </TBody>
          </Table>
        </div>
      )}
      {open && <VendorDialog id={open === 'new' ? null : open} onClose={() => setOpen(null)} onCreated={(id) => setOpen(id)} />}
    </>
  )
}

function ContractLine({ c }: { c: Contract | null }) {
  if (!c) return <span className="text-muted-foreground">No contract</span>
  const terms = [c.monthlyRent > 0 && `${money(c.monthlyRent)}/month rent`, c.revenueSharePercent > 0 && `${c.revenueSharePercent}% of sales`, c.minimumMonthlyCommission > 0 && `min ${money(c.minimumMonthlyCommission)}`].filter(Boolean).join(' · ')
  return <span>{terms}{c.daysToExpiry !== null && c.daysToExpiry <= 60 && <Badge variant={c.daysToExpiry < 0 ? 'destructive' : 'warning'} className="ml-2">{c.daysToExpiry < 0 ? 'Expired' : `Ends in ${c.daysToExpiry} d`}</Badge>}</span>
}

function VendorDialog({ id, onClose, onCreated }: { id: string | null; onClose: () => void; onCreated: (id: string) => void }) {
  const q = useQuery({ queryKey: ['vendor', id], enabled: !!id, queryFn: () => get<Vendor>(`/api/vendors/${id}`) })
  const [tab, setTab] = useState<'details' | 'contracts' | 'documents' | 'meters'>('details')
  if (id && q.isLoading) return null
  const v = q.data ?? null
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={v ? v.name : 'New vendor'} className="max-w-3xl">
        {id && q.error ? <ErrorBox error={q.error} /> : (
          <>
            {v && (
              <div className="flex flex-wrap gap-1">
                {(['details', 'contracts', 'documents', 'meters'] as const).map((t) => (
                  <button key={t} type="button" onClick={() => setTab(t)} className={cn('rounded-full px-3 py-1 text-sm capitalize', tab === t ? 'bg-primary text-primary-foreground' : 'bg-secondary')}>{t}</button>
                ))}
                <span className="ml-auto self-center text-sm"><BalanceText value={v.balance} /></span>
              </div>
            )}
            {tab === 'details' && <DetailsForm v={v} onClose={onClose} onCreated={onCreated} />}
            {v && tab === 'contracts' && <Contracts v={v} />}
            {v && tab === 'documents' && <Documents v={v} />}
            {v && tab === 'meters' && <Meters v={v} />}
          </>
        )}
      </DialogContent>
    </Dialog>
  )
}

function DetailsForm({ v, onClose, onCreated }: { v: Vendor | null; onClose: () => void; onCreated: (id: string) => void }) {
  const qc = useQueryClient()
  const can = useSession((s) => s.has)('vendors.manage')
  const outlets = useOutlets()
  const users = useQuery({ queryKey: ['users-for-vendors'], enabled: can, queryFn: () => get<{ items: User[] }>('/api/users', { pageSize: 500 }).then((r) => r.items).catch(() => [] as User[]) })
  const [f, setF] = useState({ code: v?.code ?? '', name: v?.name ?? '', businessType: v?.businessType ?? '', contactName: v?.contactName ?? '', phone: v?.phone ?? '', email: v?.email ?? '',
    tin: v?.tin ?? '', bankName: v?.bankName ?? '', bankAccount: v?.bankAccount ?? '', momoNumber: v?.momoNumber ?? '', isActive: v?.isActive ?? true, notes: v?.notes ?? '',
    outletIds: v?.outlets.map((o) => o.id) ?? [] as string[], userIds: v?.users.map((u) => u.id) ?? [] as string[] })
  const set = (patch: Partial<typeof f>) => setF({ ...f, ...patch })
  const toggle = (list: string[], x: string) => (list.includes(x) ? list.filter((y) => y !== x) : [...list, x])
  const save = useMutation({
    mutationFn: () => {
      const n = (s: string) => s.trim() || null
      const body = { code: f.code, name: f.name, businessType: f.businessType, contactName: n(f.contactName), phone: n(f.phone), email: n(f.email), tin: n(f.tin), bankName: n(f.bankName),
        bankAccount: n(f.bankAccount), momoNumber: n(f.momoNumber), isActive: f.isActive, notes: n(f.notes), outletIds: f.outletIds, userIds: f.userIds }
      return v ? put<Vendor>(`/api/vendors/${v.id}`, body) : post<Vendor>('/api/vendors', body)
    },
    onSuccess: (saved) => { toast.success(`${saved.name} saved`); qc.invalidateQueries({ queryKey: ['vendors'] }); qc.invalidateQueries({ queryKey: ['vendor', saved.id] }); if (v) onClose(); else onCreated(saved.id) },
    onError: (e) => toast.error(e.message),
  })
  const vendorOutlets = (outlets.data ?? []).filter((o) => o.isActive || f.outletIds.includes(o.id))
  const linkable = (users.data ?? []).filter((u) => u.isActive && (u.roles.includes('Vendor') || f.userIds.includes(u.id)))
  return (
    <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
      <fieldset disabled={!can} className="min-w-0 space-y-3">
        <div className="grid gap-3 sm:grid-cols-3">
          <Field label="Code"><Input placeholder="Automatic" value={f.code} onChange={(e) => set({ code: e.target.value.toUpperCase() })} maxLength={16} /></Field>
          <Field label="Name" className="sm:col-span-2"><Input value={f.name} onChange={(e) => set({ name: e.target.value })} required /></Field>
          <Field label="Business"><Input value={f.businessType} onChange={(e) => set({ businessType: e.target.value })} required placeholder="Salon, gift shop, car hire…" /></Field>
          <Field label="Contact person"><Input value={f.contactName} onChange={(e) => set({ contactName: e.target.value })} /></Field>
          <Field label="Phone"><Input value={f.phone} onChange={(e) => set({ phone: e.target.value })} /></Field>
          <Field label="Email"><Input type="email" value={f.email} onChange={(e) => set({ email: e.target.value })} /></Field>
          <Field label="TIN"><Input value={f.tin} onChange={(e) => set({ tin: e.target.value })} /></Field>
          <Field label="MoMo number"><Input value={f.momoNumber} onChange={(e) => set({ momoNumber: e.target.value })} /></Field>
          <Field label="Bank"><Input value={f.bankName} onChange={(e) => set({ bankName: e.target.value })} /></Field>
          <Field label="Account number" className="sm:col-span-2"><Input value={f.bankAccount} onChange={(e) => set({ bankAccount: e.target.value })} /></Field>
        </div>
        <Field label="Outlets they run" hint="Sales in these outlets belong to the vendor and are held for them until their statement.">
          <div className="flex flex-wrap gap-2">
            {vendorOutlets.length === 0 && <span className="text-sm text-muted-foreground">Create an outlet (type Vendor) in Settings first.</span>}
            {vendorOutlets.map((o) => (
              <label key={o.id} className={cn('flex items-center gap-2 rounded-md border px-2 py-1 text-sm', f.outletIds.includes(o.id) && 'border-primary bg-primary/5')}>
                <input type="checkbox" checked={f.outletIds.includes(o.id)} onChange={() => set({ outletIds: toggle(f.outletIds, o.id) })} /> {o.name}<span className="text-xs text-muted-foreground">{o.type}</span>
              </label>
            ))}
          </div>
        </Field>
        <Field label="Their logins" hint="Users with the Vendor role. Linked logins see only their own outlets, products, stock and statements.">
          <div className="flex flex-wrap gap-2">
            {linkable.length === 0 && <span className="text-sm text-muted-foreground">No users with the Vendor role yet (Settings → Users).</span>}
            {linkable.map((u) => (
              <label key={u.id} className={cn('flex items-center gap-2 rounded-md border px-2 py-1 text-sm', f.userIds.includes(u.id) && 'border-primary bg-primary/5')}>
                <input type="checkbox" checked={f.userIds.includes(u.id)} onChange={() => set({ userIds: toggle(f.userIds, u.id) })} /> {u.fullName}<span className="text-xs text-muted-foreground">{u.username}</span>
              </label>
            ))}
          </div>
        </Field>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isActive} onChange={(e) => set({ isActive: e.target.checked })} /> Active</label>
        <Field label="Notes"><Textarea rows={2} value={f.notes} onChange={(e) => set({ notes: e.target.value })} /></Field>
      </fieldset>
      {can && <DialogFooter><Button type="submit" loading={save.isPending}>{v ? 'Save' : 'Create'}</Button></DialogFooter>}
    </form>
  )
}

function Contracts({ v }: { v: Vendor }) {
  const qc = useQueryClient()
  const can = useSession((s) => s.has)('vendors.manage')
  const [edit, setEdit] = useState<Contract | 'new' | null>(null)
  const [end, setEnd] = useState<Contract | null>(null)
  return (
    <div className="space-y-3">
      {can && <div className="flex justify-end"><Button size="sm" onClick={() => setEdit('new')}><Plus /> Contract</Button></div>}
      <Table>
        <THead><TR><TH>Contract</TH><TH>Dates</TH><TH>Terms</TH><TH>Status</TH><TH /></TR></THead>
        <TBody>
          {v.contracts.length === 0 && <EmptyRow colSpan={5}>No contract. Without one, statements carry no commission or rent.</EmptyRow>}
          {v.contracts.map((c) => (
            <TR key={c.id}>
              <TD className="font-mono text-xs">{c.number}</TD>
              <TD className="whitespace-nowrap text-sm">{fmtDate(c.startDate)} – {c.endDate ? fmtDate(c.endDate) : 'open'}</TD>
              <TD className="text-sm"><ContractLine c={c} />{c.securityDeposit > 0 && <div className="text-xs text-muted-foreground">Deposit {money(c.securityDeposit)}</div>}</TD>
              <TD><StatusBadge status={c.status} /></TD>
              <TD className="whitespace-nowrap text-right">{can && c.status === 'Active' && <><Button size="sm" variant="ghost" onClick={() => setEdit(c)}>Edit</Button><Button size="sm" variant="ghost" onClick={() => setEnd(c)}>End</Button></>}</TD>
            </TR>
          ))}
        </TBody>
      </Table>
      {edit && <ContractDialog vendorId={v.id} c={edit === 'new' ? null : edit} onClose={() => setEdit(null)} />}
      {end && <EndContractDialog vendorId={v.id} c={end} onClose={() => { setEnd(null); qc.invalidateQueries({ queryKey: ['vendor', v.id] }) }} />}
    </div>
  )
}

function ContractDialog({ vendorId, c, onClose }: { vendorId: string; c: Contract | null; onClose: () => void }) {
  const qc = useQueryClient()
  const [f, setF] = useState({ startDate: c?.startDate ?? todayIso(), endDate: c?.endDate ?? '', rent: String(c?.rent ?? 0), rentPeriod: (c?.rentPeriod ?? 'Monthly') as RentPeriod,
    share: String(c?.revenueSharePercent ?? 10), minimum: String(c?.minimumMonthlyCommission ?? 0), onNet: c?.commissionOnNetSales ?? true, deposit: String(c?.securityDeposit ?? 0), notes: c?.notes ?? '' })
  const set = (patch: Partial<typeof f>) => setF({ ...f, ...patch })
  const save = useMutation({
    mutationFn: () => {
      const body = { startDate: f.startDate, endDate: f.endDate || null, rent: Number(f.rent) || 0, rentPeriod: f.rentPeriod, revenueSharePercent: Number(f.share) || 0,
        minimumMonthlyCommission: Number(f.minimum) || 0, commissionOnNetSales: f.onNet, securityDeposit: Number(f.deposit) || 0, notes: f.notes.trim() || null }
      return c ? put<Contract>(`/api/vendors/${vendorId}/contracts/${c.id}`, body) : post<Contract>(`/api/vendors/${vendorId}/contracts`, body)
    },
    onSuccess: (x) => { toast.success(`Contract ${x.number} saved`); qc.invalidateQueries({ queryKey: ['vendor', vendorId] }); qc.invalidateQueries({ queryKey: ['vendors'] }); onClose() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={c ? `Contract ${c.number}` : 'New contract'} className="max-w-xl">
        <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Starts"><Input type="date" value={f.startDate} onChange={(e) => set({ startDate: e.target.value })} required /></Field>
            <Field label="Ends (blank: open)"><Input type="date" value={f.endDate} onChange={(e) => set({ endDate: e.target.value })} /></Field>
            <Field label="Rent"><Input type="number" min={0} step="0.01" value={f.rent} onChange={(e) => set({ rent: e.target.value })} /></Field>
            <Field label="Rent is per"><Select value={f.rentPeriod} onChange={(e) => set({ rentPeriod: e.target.value as RentPeriod })}><option>Monthly</option><option>Quarterly</option><option>Annual</option></Select></Field>
            <Field label="Hotel's share of sales (%)"><Input type="number" min={0} max={100} step="0.01" value={f.share} onChange={(e) => set({ share: e.target.value })} /></Field>
            <Field label="Minimum commission a month"><Input type="number" min={0} step="0.01" value={f.minimum} onChange={(e) => set({ minimum: e.target.value })} /></Field>
            <Field label="Security deposit"><Input type="number" min={0} step="0.01" value={f.deposit} onChange={(e) => set({ deposit: e.target.value })} /></Field>
            <label className="flex items-center gap-2 self-end pb-2 text-sm"><input type="checkbox" checked={f.onNet} onChange={(e) => set({ onNet: e.target.checked })} /> Commission on sales before tax</label>
          </div>
          <Field label="Notes"><Textarea rows={2} value={f.notes} onChange={(e) => set({ notes: e.target.value })} /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function EndContractDialog({ vendorId, c, onClose }: { vendorId: string; c: Contract; onClose: () => void }) {
  const [date, setDate] = useState(todayIso()); const [reason, setReason] = useState('')
  const end = useMutation({
    mutationFn: () => post<Contract>(`/api/vendors/${vendorId}/contracts/${c.id}/terminate`, { date, reason }),
    onSuccess: () => { toast.success(`Contract ${c.number} ended`); onClose() },
    onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`End contract ${c.number}`}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); end.mutate() }}>
          <Field label="Last day"><Input type="date" value={date} onChange={(e) => setDate(e.target.value)} required /></Field>
          <Field label="Reason"><Input value={reason} onChange={(e) => setReason(e.target.value)} required /></Field>
          <DialogFooter><Button type="submit" variant="destructive" loading={end.isPending}>End contract</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

const KINDS = ['Signed contract', 'Business registration', 'Tax clearance', 'Insurance', 'Health certificate', 'ID', 'Other']

function Documents({ v }: { v: Vendor }) {
  const qc = useQueryClient()
  const can = useSession((s) => s.has)('vendors.manage')
  const token = useSession((s) => s.accessToken)
  const [kind, setKind] = useState('Signed contract'); const [expires, setExpires] = useState('')
  const upload = useMutation({
    mutationFn: async (file: File) => {
      if (file.size > 5 * 1024 * 1024) throw new Error('Documents can be up to 5 MB.')
      const data = await new Promise<string>((res, rej) => { const r = new FileReader(); r.onload = () => res(String(r.result).split(',')[1] ?? ''); r.onerror = () => rej(r.error); r.readAsDataURL(file) })
      return post(`/api/vendors/${v.id}/documents`, { id: crypto.randomUUID(), name: file.name, kind, contentType: file.type || 'application/octet-stream', data, expiresOn: expires || null })
    },
    onSuccess: () => { toast.success('Document saved'); qc.invalidateQueries({ queryKey: ['vendor', v.id] }) },
    onError: (e) => toast.error(e.message),
  })
  const remove = useMutation({
    mutationFn: (id: string) => del(`/api/vendors/${v.id}/documents/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['vendor', v.id] }),
    onError: (e) => toast.error(e.message),
  })
  const open = async (id: string, name: string) => {
    const res = await fetch(`${apiBase()}/api/vendors/${v.id}/documents/${id}`, { headers: { Authorization: `Bearer ${token}` } })
    if (!res.ok) { toast.error('Could not open the document.'); return }
    const url = URL.createObjectURL(await res.blob())
    const a = document.createElement('a'); a.href = url; a.download = name; a.click(); setTimeout(() => URL.revokeObjectURL(url), 5000)
  }
  const today = todayIso()
  return (
    <div className="space-y-3">
      {can && (
        <div className="flex flex-wrap items-end gap-2">
          <Field label="Kind"><Select className="h-9" value={kind} onChange={(e) => setKind(e.target.value)}>{KINDS.map((k) => <option key={k}>{k}</option>)}</Select></Field>
          <Field label="Expires"><Input className="h-9" type="date" value={expires} onChange={(e) => setExpires(e.target.value)} /></Field>
          <label className={cn('inline-flex h-9 cursor-pointer items-center gap-2 rounded-md bg-primary px-3 text-sm font-medium text-primary-foreground', upload.isPending && 'opacity-60')}>
            <Upload className="h-4 w-4" /> Upload
            <input type="file" className="hidden" disabled={upload.isPending} onChange={(e) => { const file = e.target.files?.[0]; if (file) upload.mutate(file); e.target.value = '' }} />
          </label>
        </div>
      )}
      <Table>
        <THead><TR><TH>Document</TH><TH>Kind</TH><TH>Expires</TH><TH className="text-right">Size</TH><TH /></TR></THead>
        <TBody>
          {v.documents.length === 0 && <EmptyRow colSpan={5}>No documents on file.</EmptyRow>}
          {v.documents.map((d) => (
            <TR key={d.id}>
              <TD className="font-medium">{d.name}<div className="text-xs text-muted-foreground">{fmtDate(d.uploadedAt)}</div></TD>
              <TD className="text-sm">{d.kind}</TD>
              <TD className={cn('text-sm', d.expiresOn && d.expiresOn < today && 'text-destructive')}>{d.expiresOn ? <>{d.expiresOn < today && <FileX className="mr-1 inline h-3.5 w-3.5" />}{fmtDate(d.expiresOn)}</> : '—'}</TD>
              <TD className="text-right text-sm tabular-nums">{(d.size / 1024).toFixed(0)} KB</TD>
              <TD className="whitespace-nowrap text-right">
                <Button size="sm" variant="ghost" onClick={() => open(d.id, d.name)}><Download /></Button>
                {can && <Button size="sm" variant="ghost" onClick={() => remove.mutate(d.id)}><Trash2 /></Button>}
              </TD>
            </TR>
          ))}
        </TBody>
      </Table>
    </div>
  )
}

function Meters({ v }: { v: Vendor }) {
  const qc = useQueryClient()
  const can = useSession((s) => s.has)('vendors.utilities')
  const [f, setF] = useState({ kind: 'Electricity', serial: '', rate: '', fixedCharge: '0', initialReading: '0' })
  const add = useMutation({
    mutationFn: () => post('/api/vendors/meters', { vendorId: v.id, kind: f.kind, serial: f.serial, unit: null, rate: Number(f.rate) || 0, fixedCharge: Number(f.fixedCharge) || 0,
      initialReading: Number(f.initialReading) || 0, isActive: true }),
    onSuccess: () => { toast.success('Meter added'); setF({ ...f, serial: '' }); qc.invalidateQueries({ queryKey: ['vendor', v.id] }); qc.invalidateQueries({ queryKey: ['vendor-meters'] }) },
    onError: (e) => toast.error(e.message),
  })
  const toggle = useMutation({
    mutationFn: (m: Vendor['meters'][number]) => put(`/api/vendors/meters/${m.id}`, { ...m, isActive: !m.isActive }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['vendor', v.id] }),
    onError: (e) => toast.error(e.message),
  })
  return (
    <div className="space-y-3">
      <Table>
        <THead><TR><TH>Meter</TH><TH className="text-right">Rate</TH><TH className="text-right">Fixed/month</TH><TH className="text-right">Last reading</TH><TH /></TR></THead>
        <TBody>
          {v.meters.length === 0 && <EmptyRow colSpan={5}>No sub-meters.</EmptyRow>}
          {v.meters.map((m) => (
            <TR key={m.id} className={cn(!m.isActive && 'opacity-60')}>
              <TD><span className="font-mono text-sm">{m.serial}</span> <span className="text-xs text-muted-foreground">{m.kind}</span></TD>
              <TD className="text-right tabular-nums">{money(m.rate)}/{m.unit}</TD>
              <TD className="text-right tabular-nums">{m.fixedCharge ? money(m.fixedCharge) : '—'}</TD>
              <TD className="text-right tabular-nums">{m.lastReading ?? m.initialReading} {m.unit}<div className="text-xs text-muted-foreground">{m.lastReadingDate ? fmtDate(m.lastReadingDate) : 'starting reading'}</div></TD>
              <TD className="text-right">{can && <Button size="sm" variant="ghost" onClick={() => toggle.mutate(m)}>{m.isActive ? 'Retire' : 'Reuse'}</Button>}</TD>
            </TR>
          ))}
        </TBody>
      </Table>
      {can && (
        <form className="grid gap-2 sm:grid-cols-6" onSubmit={(e) => { e.preventDefault(); add.mutate() }}>
          <Select className="h-9" value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}><option>Electricity</option><option>Water</option><option>Gas</option></Select>
          <Input className="h-9" placeholder="Meter number" value={f.serial} onChange={(e) => setF({ ...f, serial: e.target.value })} required />
          <Input className="h-9" type="number" step="0.0001" min={0} placeholder="Rate per unit" value={f.rate} onChange={(e) => setF({ ...f, rate: e.target.value })} required />
          <Input className="h-9" type="number" step="0.01" min={0} placeholder="Fixed/month" value={f.fixedCharge} onChange={(e) => setF({ ...f, fixedCharge: e.target.value })} />
          <Input className="h-9" type="number" step="0.01" min={0} placeholder="Starting reading" value={f.initialReading} onChange={(e) => setF({ ...f, initialReading: e.target.value })} />
          <Button type="submit" size="sm" className="h-9" loading={add.isPending}><Plus /> Meter</Button>
        </form>
      )}
    </div>
  )
}

