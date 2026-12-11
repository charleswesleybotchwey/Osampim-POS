import { SetupLink } from '@/components/SetupLink'
import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Pencil, Plus, Printer, Ticket, Users } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { formatDateTime, uuid } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { brand } from '@/lib/branding'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import { Card, CardContent } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { qrSvg } from '@/features/hr/shared'
import { RemoveButton } from '@/components/RemoveButton'
import type { DayPass, Desk, Facility } from './types'

export const useFacilities = () => useQuery({ queryKey: ['mship-facilities'], queryFn: () => get<Facility[]>('/api/memberships/facilities') })
export const useDesk = () => useQuery({ queryKey: ['mship-desk'], queryFn: () => get<Desk>('/api/memberships/desk') })

// ===================== facilities =====================

interface FacilityForm { id?: string; code: string; name: string; description: string; dayPassEnabled: boolean; dayPassPrice: string; isActive: boolean; sortOrder: number; staffIds: string[] }

/** Sprint 5.5 — the places members use. Plans say which they cover; staff put at a facility work only there; non-members can buy a day pass. */
export function FacilitiesPage() {
  const qc = useQueryClient()
  const manage = useSession((s) => s.has)('memberships.manage')
  const list = useFacilities()
  const staff = useQuery({ queryKey: ['mship-staff-options'], enabled: manage, queryFn: () => get<{ id: string; name: string }[]>('/api/memberships/facilities/staff-options') })
  const [f, setF] = useState<FacilityForm | null>(null)
  const save = useMutation({
    mutationFn: () => {
      const body = { code: f!.code, name: f!.name, description: f!.description || null, dayPassEnabled: f!.dayPassEnabled, dayPassPrice: Number(f!.dayPassPrice || 0), isActive: f!.isActive, sortOrder: f!.sortOrder, staffIds: f!.staffIds }
      return f!.id ? put<Facility>(`/api/memberships/facilities/${f!.id}`, body) : post<Facility>('/api/memberships/facilities', body)
    },
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['mship-facilities'] }); qc.invalidateQueries({ queryKey: ['mship-desk'] }); setF(null); toast.success('Facility saved') },
    onError: (e) => toast.error(e.message),
  })
  const edit = (x?: Facility) => setF(x
    ? { id: x.id, code: x.code, name: x.name, description: x.description ?? '', dayPassEnabled: x.dayPassEnabled, dayPassPrice: x.dayPassPrice ? String(x.dayPassPrice) : '', isActive: x.isActive, sortOrder: x.sortOrder, staffIds: x.staffIds }
    : { code: '', name: '', description: '', dayPassEnabled: false, dayPassPrice: '', isActive: true, sortOrder: (list.data?.length ?? 0) * 10, staffIds: [] })
  const names = new Map((staff.data ?? []).map((s) => [s.id, s.name]))

  return (
    <>
      <PageHeader title="Facilities" description="The gym, pool, spa and so on. Each membership plan covers some or all of them, and people who are not members can buy a day pass at the desk."
        actions={manage && <Button onClick={() => edit()}><Plus /> New facility</Button>} />
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : list.data!.length === 0 ? (
        <Card><CardContent className="space-y-2 pt-5 text-sm">
          <p className="font-semibold">No facilities yet.</p>
          <p className="text-muted-foreground">Add one for each place people use (for example Gym, Swimming pool, Spa). Then say in each plan which ones it covers. Until you add facilities, every plan covers everything.</p>
        </CardContent></Card>
      ) : (
        <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
          {list.data!.map((x) => (
            <Card key={x.id} className={x.isActive ? '' : 'opacity-60'}>
              <CardContent className="space-y-2 pt-5">
                <div className="flex items-start justify-between gap-2">
                  <div><div className="text-lg font-bold">{x.name}</div><div className="font-mono text-xs text-muted-foreground">{x.code}</div></div>
                  {manage && <Button size="sm" variant="ghost" onClick={() => edit(x)} aria-label={`Edit ${x.name}`}><Pencil /></Button>}
                </div>
                {x.description && <p className="text-sm text-muted-foreground">{x.description}</p>}
                <div className="flex flex-wrap gap-2 text-sm">
                  {x.dayPassEnabled ? <Badge variant="accent">Day pass {formatMoney(x.dayPassPrice)}</Badge> : <Badge variant="secondary">Members only</Badge>}
                  <Badge variant="outline">{x.visitsToday} in today</Badge>
                  {!x.isActive && <Badge variant="outline">Closed</Badge>}
                </div>
                <div className="flex items-start gap-2 text-sm text-muted-foreground">
                  <Users className="mt-0.5 h-4 w-4 shrink-0" />
                  {x.staffIds.length ? x.staffIds.map((id) => names.get(id) ?? 'Someone').join(', ') : 'No staff of its own: anyone at a desk can check people in here.'}
                </div>
              </CardContent>
            </Card>
          ))}
        </div>
      )}
      {f && (
        <Dialog open onOpenChange={(o) => !o && setF(null)}>
          <DialogContent title={f.id ? `Edit ${f.name}` : 'New facility'}>
            <form data-draft className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
              <div className="grid gap-3 sm:grid-cols-[1fr_8rem]">
                <Field label="Name"><Input required autoFocus maxLength={64} placeholder="e.g. Gym" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
                <Field label="Code"><Input placeholder="Automatic" maxLength={16} className="font-mono uppercase" value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} /></Field>
              </div>
              <Field label="Description"><Textarea rows={2} maxLength={256} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} /></Field>
              <SwitchField label="Sell day passes to non-members" checked={f.dayPassEnabled} onCheckedChange={(v) => setF({ ...f, dayPassEnabled: v })} />
              {f.dayPassEnabled && <Field label="Day pass price"><Input required inputMode="decimal" value={f.dayPassPrice} onChange={(e) => setF({ ...f, dayPassPrice: e.target.value })} /></Field>}
              <Field label="Staff who work here" hint="They can check people in only here and see nothing else. Leave empty to let any desk check people in.">
                <div className="max-h-44 space-y-1 overflow-y-auto rounded-lg border bg-field p-2">
                  {(staff.data ?? []).length === 0 && <p className="px-1 text-xs text-muted-foreground">Nobody can check members in yet. Give someone the Facility Attendant role under Settings → Users.</p>}
                  {(staff.data ?? []).map((s) => (
                    <label key={s.id} className="flex items-center gap-2 rounded px-1 py-1 text-sm hover:bg-secondary">
                      <input type="checkbox" className="h-4 w-4 accent-[var(--primary)]" checked={f.staffIds.includes(s.id)}
                        onChange={(e) => setF({ ...f, staffIds: e.target.checked ? [...f.staffIds, s.id] : f.staffIds.filter((x) => x !== s.id) })} />
                      {s.name}
                    </label>
                  ))}
                </div>
              </Field>
              <SwitchField label="Open" checked={f.isActive} onCheckedChange={(v) => setF({ ...f, isActive: v })} />
              <DialogFooter>
                {f.id && <RemoveButton kind="facility" id={f.id} name={f.name} invalidate={[['mship-facilities'], ['mship-desk'], ['mship-plans']]} onDone={() => setF(null)} />}
                <Button type="button" variant="ghost" onClick={() => setF(null)}>Cancel</Button><Button type="submit" loading={save.isPending}>Save facility</Button>
              </DialogFooter>
            </form>
          </DialogContent>
        </Dialog>
      )}
    </>
  )
}

/** Plan editor: which facilities a plan covers (none ticked = all of them). */
export function PlanFacilities({ value, onChange }: { value: string[]; onChange: (v: string[]) => void }) {
  const list = useFacilities()
  const open = (list.data ?? []).filter((f) => f.isActive || value.includes(f.id))
  if (!open.length) return <Field label="Covers" hint="With no facilities set up, the plan covers the whole club." action={<SetupLink to="/memberships/facilities">Add facilities</SetupLink>}><span /></Field>
  return (
    <Field label="Covers" action={<SetupLink to="/memberships/facilities">Add a facility</SetupLink>} hint={value.length ? 'Members on this plan are turned away at the others.' : 'Nothing ticked: every facility.'}>
      <div className="flex flex-wrap gap-2">
        {open.map((f) => {
          const on = value.includes(f.id)
          return (
            <button type="button" key={f.id} onClick={() => onChange(on ? value.filter((x) => x !== f.id) : [...value, f.id])}
              className={on ? 'rounded-lg border border-primary bg-primary px-3 py-1.5 text-sm font-semibold text-primary-foreground' : 'rounded-lg border bg-field px-3 py-1.5 text-sm font-semibold hover:border-primary/60'}>
              {f.name}
            </button>
          )
        })}
      </div>
    </Field>
  )
}

// ===================== day passes =====================

export function printPass(p: DayPass) {
  const esc = (s: string) => s.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]!))
  const w = window.open('', '_blank', 'width=360,height=520')
  if (!w) return
  const when = new Date(p.validOn + 'T12:00:00').toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' })
  w.document.write(`<!doctype html><html><head><meta charset="utf-8"><title>${esc(p.number)}</title><style>
    @page { size: 80mm auto; margin: 4mm } body { margin: 0; font-family: system-ui, sans-serif; text-align: center; color: #111 }
    h1 { font-size: 13pt; margin: 0 0 1mm } .f { font-size: 18pt; font-weight: 800; margin: 3mm 0 1mm } .d { font-size: 11pt } .q { width: 44mm; margin: 4mm auto 2mm }
    .q svg { width: 100%; height: auto } .c { font: 700 14pt ui-monospace, monospace; letter-spacing: .15em } .s { font-size: 8.5pt; color: #555; margin-top: 3mm }
  </style></head><body><h1>${esc(useSession.getState().user?.branchName ?? brand().productName)}</h1><div>DAY PASS · ${esc(p.number)}</div>
  <div class="f">${esc(p.facilityName)}</div><div class="d">${esc(when)}</div><div class="d">${esc(p.fullName)}</div>
  <div class="q">${qrSvg(p.code, 4)}</div><div class="c">${esc(p.code)}</div><div class="s">One visit, on this day only. Paid ${esc(p.price.toFixed(2))}.</div>
  <script>window.onload=()=>{window.print()}</script></body></html>`)
  w.document.close()
}

export function SellPassDialog({ desk, facilityId, onClose, onSold }: { desk: Desk; facilityId: string; onClose: () => void; onSold: (p: DayPass) => void }) {
  const facility = desk.facilities.find((f) => f.id === facilityId)
  const [f, setF] = useState({ id: uuid(), fullName: '', phone: '', accountId: desk.accounts[0]?.id ?? '', reference: '' })
  const sell = useMutation({
    mutationFn: () => post<DayPass>('/api/memberships/day-passes', { id: f.id, facilityId, fullName: f.fullName, phone: f.phone || null, accountId: f.accountId, reference: f.reference || null }),
    onSuccess: (p) => { toast.success(`Day pass ${p.number} sold`); onSold(p) },
    onError: (e) => toast.error(e.message),
  })
  if (!facility) return null
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Day pass: ${facility.name}`} description={`One visit today for someone who is not a member. ${formatMoney(facility.dayPassPrice)}.`}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); sell.mutate() }}>
          <Field label="Visitor's name"><Input required autoFocus maxLength={128} value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} /></Field>
          <Field label="Phone" hint="Optional"><Input inputMode="tel" maxLength={32} value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} /></Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Paid into">
              <Select required value={f.accountId} onChange={(e) => setF({ ...f, accountId: e.target.value })}>
                {desk.accounts.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}
              </Select>
            </Field>
            <Field label="Reference" hint="Optional, e.g. MoMo ID"><Input maxLength={64} value={f.reference} onChange={(e) => setF({ ...f, reference: e.target.value })} /></Field>
          </div>
          {desk.accounts.length === 0 && <p className="text-sm text-destructive">No cash, bank or mobile money account is set up in Accounts.</p>}
          <DialogFooter><Button type="button" variant="ghost" onClick={onClose}>Cancel</Button><Button type="submit" loading={sell.isPending} disabled={!f.accountId}><Ticket /> Take {formatMoney(facility.dayPassPrice)}</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export function TodaysPasses({ facilityId, canManage }: { facilityId: string; canManage: boolean }) {
  const qc = useQueryClient()
  const passes = useQuery({ queryKey: ['mship-passes'], queryFn: () => get<DayPass[]>('/api/memberships/day-passes'), refetchInterval: 30_000 })
  const voidPass = useMutation({
    mutationFn: (p: DayPass) => post<DayPass>(`/api/memberships/day-passes/${p.id}/void`, { reason: 'Cancelled at the desk' }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['mship-passes'] }); toast.success('Pass cancelled') },
    onError: (e) => toast.error(e.message),
  })
  const rows = (passes.data ?? []).filter((p) => !facilityId || p.facilityId === facilityId)
  return (
    <div className="mt-8 max-w-3xl">
      <h2 className="mb-3 text-lg font-bold">Day passes today</h2>
      <Table>
        <THead><TR><TH>Pass</TH><TH>Visitor</TH><TH>Facility</TH><TH className="text-right">Paid</TH><TH>Status</TH><TH /></TR></THead>
        <TBody>
          {rows.length === 0 && <EmptyRow colSpan={6}>No day passes sold today.</EmptyRow>}
          {rows.map((p) => (
            <TR key={p.id}>
              <TD className="font-mono text-xs">{p.number}</TD>
              <TD>{p.fullName}<div className="text-xs text-muted-foreground">{formatDateTime(p.soldAt)} · {p.soldByName}</div></TD>
              <TD>{p.facilityName}</TD>
              <TD className="text-right tabular-nums">{formatMoney(p.price)}</TD>
              <TD>{p.voidedAt ? <Badge variant="outline">Cancelled</Badge> : p.usedAt ? <Badge variant="success">In</Badge> : <Badge variant="warning">Not used yet</Badge>}</TD>
              <TD className="whitespace-nowrap text-right">
                <Button size="sm" variant="ghost" onClick={() => printPass(p)} aria-label="Print pass"><Printer /></Button>
                {canManage && !p.usedAt && !p.voidedAt && <Button size="sm" variant="ghost" onClick={() => voidPass.mutate(p)}>Cancel</Button>}
              </TD>
            </TR>
          ))}
        </TBody>
      </Table>
    </div>
  )
}
