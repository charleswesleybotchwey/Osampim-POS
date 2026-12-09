import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { BedDouble, CalendarHeart, CreditCard, Gift, MessageSquare, PartyPopper, Plus, Printer, ShoppingBag, Star, TrendingUp, UserCheck, Users } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { cn, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { TierBadge, fmtDate, fmtWhen, money, printMemberCard, pts, useTiers } from './shared'
import type { GuestCard, Profile, SaveProfile } from './types'
import { CustomFieldsPanel } from '@/features/automation/FieldsPage'

const SORTS = [{ v: '', l: 'Recent visits' }, { v: 'spend', l: 'Highest spend' }, { v: 'points', l: 'Most points' }, { v: 'visits', l: 'Most visits' }]

export function GuestsPage() {
  const has = useSession((s) => s.has)
  const tiers = useTiers()
  const [search, setSearch] = useState(''); const [q, setQ] = useState('')
  const [tier, setTier] = useState(''); const [members, setMembers] = useState(false); const [sort, setSort] = useState('')
  const [open, setOpen] = useState<string | null>(null); const [creating, setCreating] = useState(false)
  useEffect(() => { const t = setTimeout(() => setQ(search.trim()), 300); return () => clearTimeout(t) }, [search])
  const params = new URLSearchParams({ take: '200' }); if (q) params.set('search', q); if (tier) params.set('tierId', tier); if (members) params.set('members', 'true'); if (sort) params.set('sort', sort)
  const list = useQuery({ queryKey: ['crm-guests', q, tier, members, sort], queryFn: () => get<GuestCard[]>(`/api/crm/guests?${params}`) })
  return (
    <>
      <PageHeader title="Guests" description="One profile per guest across rooms, outlets and events: visits, spend, preferences, loyalty and consent."
        actions={has('crm.manage') && <Button onClick={() => setCreating(true)}><Plus /> Guest</Button>} />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <Input className="h-9 w-72" placeholder="Search name, phone, e-mail, member no." value={search} onChange={(e) => setSearch(e.target.value)} />
        <Select className="h-9 w-40" value={tier} onChange={(e) => setTier(e.target.value)}><option value="">All tiers</option>{tiers.data?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</Select>
        <Select className="h-9 w-44" value={sort} onChange={(e) => setSort(e.target.value)} disabled={!!q}>{SORTS.map((s) => <option key={s.v} value={s.v}>{s.l}</option>)}</Select>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={members} onChange={(e) => setMembers(e.target.checked)} /> Members only</label>
      </div>
      {list.isLoading ? <Loading /> : list.error ? <ErrorBox error={list.error} /> : (
        <Table>
          <THead><TR><TH>Guest</TH><TH>Member</TH><TH className="text-right">Visits</TH><TH className="text-right">Spend</TH><TH className="text-right">Points</TH><TH>Last visit</TH></TR></THead>
          <TBody>
            {list.data!.length === 0 && <EmptyRow colSpan={6}>{q ? 'No guest matches.' : 'Guests appear here after their first stay, bill or event — or add one.'}</EmptyRow>}
            {list.data!.map((g) => (
              <TR key={g.id} className="cursor-pointer" onClick={() => setOpen(g.id)}>
                <TD><div className="flex flex-wrap items-center gap-1.5 font-medium">{g.fullName}{g.isVip && <Badge variant="warning">VIP</Badge>}</div>
                  <div className="text-xs text-muted-foreground">{[g.phone, g.email, g.corporateName].filter(Boolean).join(' · ')}</div></TD>
                <TD>{g.membershipNumber ? <div className="space-y-0.5"><div className="font-mono text-xs">{g.membershipNumber}</div><TierBadge tier={g.tier} /></div> : <span className="text-xs text-muted-foreground">—</span>}</TD>
                <TD className="text-right tabular-nums">{g.visits}</TD><TD className="text-right tabular-nums">{money(g.totalSpend)}</TD>
                <TD className="text-right tabular-nums">{g.membershipNumber ? Math.round(g.pointsBalance).toLocaleString('en-GB') : ''}</TD>
                <TD className="text-sm">{fmtDate(g.lastVisitAt)}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {open && <ProfileDialog id={open} onClose={() => setOpen(null)} onOpen={setOpen} />}
      {creating && <EditGuestDialog profile={null} onClose={() => setCreating(false)} onSaved={(p) => { setCreating(false); setOpen(p.card.id) }} />}
    </>
  )
}

const CHANNEL_ICON = { Stay: BedDouble, Pos: ShoppingBag, Event: PartyPopper } as const

export function ProfileDialog({ id, onClose, onOpen }: { id: string; onClose: () => void; onOpen?: (id: string) => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const q = useQuery({ queryKey: ['crm-profile', id], queryFn: () => get<Profile>(`/api/crm/guests/${id}`) })
  const [tab, setTab] = useState<'overview' | 'activity' | 'points' | 'more'>('overview')
  const [dialog, setDialog] = useState<null | 'edit' | 'consent' | 'tier' | 'points'>(null)
  const refresh = (p: Profile) => { qc.setQueryData(['crm-profile', id], p); qc.invalidateQueries({ queryKey: ['crm-guests'] }) }
  const enrol = useMutation({ mutationFn: () => post<Profile>(`/api/crm/guests/${id}/enrol`), onSuccess: (p) => { refresh(p); toast.success(`Member ${p.card.membershipNumber}`) }, onError: (e) => toast.error(e.message) })
  const p = q.data
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={p ? p.card.fullName : 'Guest'} className="max-w-4xl">
        {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : p && (
          <div className="space-y-4">
            <div className="flex flex-wrap items-start justify-between gap-3">
              <div className="space-y-1">
                <div className="flex flex-wrap items-center gap-2"><TierBadge tier={p.card.tier} />{p.card.isVip && !p.card.tier?.isVip && <Badge variant="warning">VIP</Badge>}{p.tierLocked && <Badge variant="outline" title={p.tierNote ?? ''}>Tier fixed</Badge>}
                  {p.card.membershipNumber ? <span className="font-mono text-sm">{p.card.membershipNumber}</span> : <Badge variant="outline">Not a member</Badge>}</div>
                <div className="text-sm text-muted-foreground">{[p.card.phone, p.card.email, p.card.corporateName, p.nationality].filter(Boolean).join(' · ') || 'No contact details'}</div>
              </div>
              <div className="flex flex-wrap gap-2">
                {has('crm.manage') && <Button size="sm" variant="outline" onClick={() => setDialog('edit')}>Edit</Button>}
                {has('crm.manage') && <Button size="sm" variant="outline" onClick={() => setDialog('consent')}><MessageSquare /> Consent</Button>}
                {has('crm.manage') && !p.card.membershipNumber && <Button size="sm" onClick={() => enrol.mutate()} loading={enrol.isPending}><UserCheck /> Enrol</Button>}
                {p.card.membershipNumber && <Button size="sm" variant="outline" onClick={() => printMemberCard(p.card)}><Printer /> Card</Button>}
                {has('crm.loyalty.manage') && p.card.membershipNumber && <Button size="sm" variant="outline" onClick={() => setDialog('points')}><Star /> Points</Button>}
                {has('crm.loyalty.manage') && p.card.membershipNumber && <Button size="sm" variant="outline" onClick={() => setDialog('tier')}><TrendingUp /> Tier</Button>}
              </div>
            </div>
            <div className="grid grid-cols-2 gap-2 md:grid-cols-5">
              <Card className="p-3"><div className="text-xs text-muted-foreground">Visits</div><div className="text-lg font-semibold">{p.card.visits}</div><div className="text-xs text-muted-foreground">since {fmtDate(p.firstVisitAt)}</div></Card>
              <Card className="p-3"><div className="text-xs text-muted-foreground">Spend (all time)</div><div className="text-lg font-semibold tabular-nums">{money(p.card.totalSpend)}</div><div className="text-xs text-muted-foreground">{money(p.spendLast12Months)} in 12 months</div></Card>
              <Card className="p-3"><div className="text-xs text-muted-foreground">Points</div><div className="text-lg font-semibold tabular-nums">{Math.round(p.card.pointsBalance).toLocaleString('en-GB')}</div><div className="text-xs text-muted-foreground">worth {money(p.card.pointsValue)}</div></Card>
              <Card className="p-3"><div className="text-xs text-muted-foreground">Next tier</div><div className="text-lg font-semibold">{p.nextTier?.name ?? '—'}</div><div className="text-xs text-muted-foreground">{p.spendToNextTier != null ? `${money(p.spendToNextTier)} to go` : p.card.membershipNumber ? 'Top tier' : 'Enrol to earn'}</div></Card>
              <Card className="p-3"><div className="text-xs text-muted-foreground">Expiring (60 days)</div><div className={cn('text-lg font-semibold', p.pointsExpiringSoon > 0 && 'text-warning')}>{pts(p.pointsExpiringSoon)}</div><div className="text-xs text-muted-foreground">next {fmtDate(p.nextPointsExpiry)}</div></Card>
            </div>
            {p.possibleDuplicates.length > 0 && (
              <div className="rounded-md border border-warning/50 bg-warning/10 p-2 text-sm">Same phone or e-mail as: {p.possibleDuplicates.map((d, i) => <button key={d.id} className="font-medium underline" onClick={() => onOpen?.(d.id)}>{i > 0 && ', '}{d.fullName}</button>)}</div>
            )}
            <div className="flex gap-1 border-b">{([['overview', 'Overview'], ['activity', `History (${p.activity.length + p.stays.length})`], ['points', 'Points'], ['more', `Vouchers, feedback & messages`]] as const).map(([k, l]) => (
              <button key={k} onClick={() => setTab(k)} className={cn('-mb-px border-b-2 px-3 py-2 text-sm', tab === k ? 'border-primary font-medium' : 'border-transparent text-muted-foreground')}>{l}</button>))}</div>
            {tab === 'overview' && (
              <div className="grid gap-4 md:grid-cols-2">
                <div className="space-y-2 text-sm">
                  <div><span className="text-muted-foreground">Preferences: </span>{p.card.preferences ? p.card.preferences.split(',').map((t) => <Badge key={t} variant="secondary" className="mr-1">{t}</Badge>) : '—'}</div>
                  <div><span className="text-muted-foreground">Birthday: </span>{p.card.birthday ? fmtDate(p.card.birthday) : '—'} · <span className="text-muted-foreground">Anniversary: </span>{p.anniversary ? fmtDate(p.anniversary) : '—'}</div>
                  {p.address && <div><span className="text-muted-foreground">Address: </span>{p.address}</div>}
                  {p.crmNotes && <div className="rounded-md bg-muted p-2">{p.crmNotes}</div>}
                  {p.notes && <div className="text-muted-foreground">Front desk: {p.notes}</div>}
                </div>
                <div className="space-y-2 text-sm">
                  <div className="font-medium">Marketing consent</div>
                  {p.consent.doNotContact ? <Badge variant="destructive">Unsubscribed — no marketing</Badge> : (
                    <div className="flex gap-2">{(['sms', 'whatsApp', 'email'] as const).map((k) => <Badge key={k} variant={p.consent[k] ? 'success' : 'outline'}>{k === 'whatsApp' ? 'WhatsApp' : k === 'sms' ? 'SMS' : 'E-mail'} {p.consent[k] ? '✓' : '✗'}</Badge>)}</div>
                  )}
                  <div className="text-xs text-muted-foreground">{p.consent.updatedAt ? `Recorded ${fmtWhen(p.consent.updatedAt)} · ${p.consent.source}` : 'Never recorded — no messages are sent.'}</div>
                  {p.card.membershipNumber && <div className="text-xs text-muted-foreground">Member since {fmtDate(p.enrolledAt)} · earned {pts(p.pointsEarned)} · used {pts(p.pointsRedeemed)}</div>}
                  {p.tierNote && <div className="text-xs text-muted-foreground">Tier note: {p.tierNote}</div>}
                </div>
              </div>
            )}
            {tab === 'activity' && (
              <div className="max-h-[50vh] space-y-1 overflow-y-auto">
                {p.activity.length === 0 && p.stays.length === 0 && <div className="py-6 text-center text-sm text-muted-foreground">No visits yet.</div>}
                {p.activity.map((a) => { const I = CHANNEL_ICON[a.channel] ?? ShoppingBag; return (
                  <div key={a.id} className={cn('flex items-center gap-3 rounded-md border px-3 py-2 text-sm', a.reversal && 'bg-destructive/5')}>
                    <I className="h-4 w-4 shrink-0 text-muted-foreground" />
                    <div className="min-w-0 flex-1"><div className="truncate">{a.description}</div><div className="text-xs text-muted-foreground">{fmtWhen(a.occurredAt)} · {a.reference}</div></div>
                    <div className="text-right tabular-nums"><div className={cn(a.amount < 0 && 'text-destructive')}>{money(a.amount)}</div>{a.points !== 0 && <div className="text-xs text-muted-foreground">{a.points > 0 ? '+' : ''}{Math.round(a.points)} pts</div>}</div>
                  </div>) })}
                {p.stays.length > 0 && <div className="pt-2 text-xs font-medium uppercase text-muted-foreground">Bookings</div>}
                {p.stays.map((s) => (
                  <div key={s.reservationId} className="flex items-center gap-3 rounded-md border px-3 py-2 text-sm"><BedDouble className="h-4 w-4 text-muted-foreground" />
                    <div className="flex-1">{s.number} · {fmtDate(s.arrival)} – {fmtDate(s.departure)}{s.rooms && ` · room ${s.rooms}`}</div><Badge variant="outline">{s.status}</Badge><span className="tabular-nums">{money(s.total)}</span></div>
                ))}
              </div>
            )}
            {tab === 'points' && (
              <Table>
                <THead><TR><TH>When</TH><TH>What</TH><TH className="text-right">Points</TH><TH className="text-right">GH₵</TH><TH>Expires</TH></TR></THead>
                <TBody>
                  {p.points.length === 0 && <EmptyRow colSpan={5}>{p.card.membershipNumber ? 'No points yet.' : 'Enrol the guest to start earning points.'}</EmptyRow>}
                  {p.points.map((x) => (
                    <TR key={x.id}><TD className="whitespace-nowrap text-sm">{fmtWhen(x.at)}</TD><TD className="text-sm"><Badge variant={x.points > 0 ? 'success' : 'outline'} className="mr-1">{x.kind === 'RedeemReversal' ? 'Returned' : x.kind}</Badge>{x.description}<div className="text-xs text-muted-foreground">{x.byName}</div></TD>
                      <TD className={cn('text-right tabular-nums', x.points < 0 && 'text-destructive')}>{x.points > 0 ? '+' : ''}{Math.round(x.points).toLocaleString('en-GB')}</TD><TD className="text-right tabular-nums">{money(x.value)}</TD>
                      <TD className="text-sm">{x.remaining > 0 ? `${Math.round(x.remaining)} left · ${fmtDate(x.expiresOn)}` : ''}</TD></TR>
                  ))}
                </TBody>
              </Table>
            )}
            {tab === 'more' && (
              <div className="grid gap-4 md:grid-cols-3">
                <div className="space-y-1"><div className="flex items-center gap-1 text-sm font-medium"><Gift className="h-4 w-4" /> Vouchers</div>
                  {p.vouchers.length === 0 && <div className="text-sm text-muted-foreground">None.</div>}
                  {p.vouchers.map((v) => <div key={v.id} className="rounded-md border px-2 py-1 text-sm"><span className="font-mono">{v.code}</span> · {money(v.balance)} of {money(v.value)} <Badge variant="outline">{v.status}</Badge></div>)}</div>
                <div className="space-y-1"><div className="flex items-center gap-1 text-sm font-medium"><CalendarHeart className="h-4 w-4" /> Feedback</div>
                  {p.feedback.length === 0 && <div className="text-sm text-muted-foreground">None.</div>}
                  {p.feedback.map((f) => <div key={f.id} className="rounded-md border px-2 py-1 text-sm"><Badge variant={f.kind === 'Complaint' ? 'destructive' : f.kind === 'Compliment' ? 'success' : 'secondary'}>{f.kind}</Badge> {f.subject} <span className="text-xs text-muted-foreground">· {f.status} · {fmtDate(f.reportedAt)}</span></div>)}</div>
                <div className="space-y-1"><div className="flex items-center gap-1 text-sm font-medium"><MessageSquare className="h-4 w-4" /> Messages</div>
                  {p.messages.length === 0 && <div className="text-sm text-muted-foreground">None{has('crm.manage') ? '.' : ' visible to you.'}</div>}
                  {p.messages.map((m) => <div key={m.id} className="rounded-md border px-2 py-1 text-sm"><Badge variant="outline">{m.channel}</Badge> {m.subject ?? m.body.slice(0, 50)} <span className="text-xs text-muted-foreground">· {m.status} · {fmtWhen(m.queuedAt)}</span></div>)}</div>
              </div>
            )}
          </div>
        )}
        {p && dialog === 'edit' && <EditGuestDialog profile={p} onClose={() => setDialog(null)} onSaved={(x) => { refresh(x); setDialog(null) }} />}
        {p && dialog === 'consent' && <ConsentDialog p={p} onClose={() => setDialog(null)} onSaved={(x) => { refresh(x); setDialog(null) }} />}
        {p && dialog === 'tier' && <TierDialog p={p} onClose={() => setDialog(null)} onSaved={(x) => { refresh(x); setDialog(null) }} />}
        {p && dialog === 'points' && <PointsDialog p={p} onClose={() => setDialog(null)} onSaved={(x) => { refresh(x); setDialog(null) }} />}
      </DialogContent>
    </Dialog>
  )
}

export function EditGuestDialog({ profile, onClose, onSaved }: { profile: Profile | null; onClose: () => void; onSaved: (p: Profile) => void }) {
  const p = profile
  const [f, setF] = useState<SaveProfile>({
    fullName: p?.card.fullName ?? '', phone: p?.card.phone ?? '', email: p?.card.email ?? '', nationality: p?.nationality ?? 'Ghanaian', address: p?.address ?? '', corporateAccountId: p?.corporateAccountId ?? null,
    notes: p?.notes ?? '', birthday: p?.card.birthday ?? '', anniversary: p?.anniversary ?? '', preferences: p?.card.preferences?.split(',').join(', ') ?? '', crmNotes: p?.crmNotes ?? '',
  })
  const [enrol, setEnrol] = useState(!p); const [consent, setConsent] = useState({ email: false, sms: false, whatsApp: false })
  const save = useMutation({
    mutationFn: () => {
      const body: SaveProfile = { ...f, phone: f.phone || null, email: f.email || null, address: f.address || null, notes: f.notes || null, birthday: f.birthday || null, anniversary: f.anniversary || null,
        preferences: f.preferences || null, crmNotes: f.crmNotes || null, enrol: p ? null : enrol, consent: p ? null : (consent.email || consent.sms || consent.whatsApp ? { ...consent, source: 'Registration' } : null) }
      return p ? put<Profile>(`/api/crm/guests/${p.card.id}`, body) : post<Profile>('/api/crm/guests', body)
    },
    onSuccess: (x) => { toast.success('Guest saved'); onSaved(x) }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={p ? `Edit ${p.card.fullName}` : 'New guest'} className="max-w-2xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Full name"><Input required value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} /></Field>
            <Field label="Nationality"><Input value={f.nationality ?? ''} onChange={(e) => setF({ ...f, nationality: e.target.value })} /></Field>
            <Field label="Phone"><Input inputMode="tel" value={f.phone ?? ''} onChange={(e) => setF({ ...f, phone: e.target.value })} /></Field>
            <Field label="E-mail"><Input type="email" value={f.email ?? ''} onChange={(e) => setF({ ...f, email: e.target.value })} /></Field>
            <Field label="Birthday"><Input type="date" value={f.birthday ?? ''} onChange={(e) => setF({ ...f, birthday: e.target.value })} /></Field>
            <Field label="Wedding anniversary"><Input type="date" value={f.anniversary ?? ''} onChange={(e) => setF({ ...f, anniversary: e.target.value })} /></Field>
          </div>
          <Field label="Address"><Input value={f.address ?? ''} onChange={(e) => setF({ ...f, address: e.target.value })} /></Field>
          <Field label="Preferences" hint="Comma-separated, e.g. Non-smoking, High floor, No pork, Extra pillows"><Input value={f.preferences ?? ''} onChange={(e) => setF({ ...f, preferences: e.target.value })} /></Field>
          <Field label="Notes for staff (CRM)"><Textarea rows={2} value={f.crmNotes ?? ''} onChange={(e) => setF({ ...f, crmNotes: e.target.value })} /></Field>
          {!p && (
            <div className="space-y-2 rounded-md border p-3 text-sm">
              <label className="flex items-center gap-2"><input type="checkbox" checked={enrol} onChange={(e) => setEnrol(e.target.checked)} /> Join the loyalty programme</label>
              <div className="flex flex-wrap items-center gap-4"><span className="text-muted-foreground">Agrees to offers by:</span>
                {(['sms', 'whatsApp', 'email'] as const).map((k) => <label key={k} className="flex items-center gap-1"><input type="checkbox" checked={consent[k]} onChange={(e) => setConsent({ ...consent, [k]: e.target.checked })} />{k === 'sms' ? 'SMS' : k === 'whatsApp' ? 'WhatsApp' : 'E-mail'}</label>)}</div>
            </div>
          )}
          {p && <CustomFieldsPanel entity="guest" recordId={p.card.id} />}
          <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function ConsentDialog({ p, onClose, onSaved }: { p: Profile; onClose: () => void; onSaved: (p: Profile) => void }) {
  const [c, setC] = useState({ email: p.consent.email, sms: p.consent.sms, whatsApp: p.consent.whatsApp, source: '' })
  const save = useMutation({ mutationFn: () => post<Profile>(`/api/crm/guests/${p.card.id}/consent`, c), onSuccess: (x) => { toast.success('Consent recorded'); onSaved(x) }, onError: (e) => toast.error(e.message) })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Marketing consent">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <p className="text-sm text-muted-foreground">Only what the guest agreed to. Messages go only by the channels ticked; an unsubscribe stops all of them until the guest opts in again.</p>
          <div className="flex gap-4 text-sm">{(['sms', 'whatsApp', 'email'] as const).map((k) => <label key={k} className="flex items-center gap-2"><input type="checkbox" checked={c[k]} onChange={(e) => setC({ ...c, [k]: e.target.checked })} />{k === 'sms' ? 'SMS' : k === 'whatsApp' ? 'WhatsApp' : 'E-mail'}</label>)}</div>
          <Field label="How did the guest say so?"><Input required placeholder="Registration card, phone call, e-mail…" value={c.source} onChange={(e) => setC({ ...c, source: e.target.value })} /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending}>Record</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function TierDialog({ p, onClose, onSaved }: { p: Profile; onClose: () => void; onSaved: (p: Profile) => void }) {
  const tiers = useTiers()
  const [tierId, setTierId] = useState(p.tierLocked ? p.card.tier?.id ?? '' : ''); const [reason, setReason] = useState('')
  const save = useMutation({ mutationFn: () => post<Profile>(`/api/crm/guests/${p.card.id}/tier`, { tierId: tierId || null, reason }), onSuccess: (x) => { toast.success('Tier updated'); onSaved(x) }, onError: (e) => toast.error(e.message) })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Tier">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <p className="text-sm text-muted-foreground">Tiers follow the last 12 months' spend ({money(p.spendLast12Months)}). Fix one only for a reason, e.g. a VIP by arrangement.</p>
          <Field label="Tier"><Select value={tierId} onChange={(e) => setTierId(e.target.value)}><option value="">Follow spend (automatic)</option>{tiers.data?.filter((t) => t.isActive).map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</Select></Field>
          <Field label="Reason"><Input required value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function PointsDialog({ p, onClose, onSaved }: { p: Profile; onClose: () => void; onSaved: (p: Profile) => void }) {
  const [id] = useState(uuid()); const [points, setPoints] = useState(''); const [reason, setReason] = useState('')
  const save = useMutation({ mutationFn: () => post<Profile>(`/api/crm/guests/${p.card.id}/points`, { id, points: Number(points), reason }), onSuccess: (x) => { toast.success('Points adjusted'); onSaved(x) }, onError: (e) => toast.error(e.message) })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Adjust points">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <p className="text-sm text-muted-foreground">Balance {pts(p.card.pointsBalance)}. Use a negative number to take points away. Each point added is booked as loyalty cost.</p>
          <Field label="Points"><Input required type="number" step="1" value={points} onChange={(e) => setPoints(e.target.value)} /></Field>
          <Field label="Reason"><Input required placeholder="e.g. Points missed on a bill, goodwill" value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
          <DialogFooter><Button type="submit" loading={save.isPending} disabled={!Number(points)}><CreditCard /> Adjust</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export const GuestCount = ({ n }: { n: number }) => <span className="inline-flex items-center gap-1 text-sm text-muted-foreground"><Users className="h-4 w-4" />{n}</span>
