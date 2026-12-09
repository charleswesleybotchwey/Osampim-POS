import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Cake, Heart, Plus, RefreshCw } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { TierBadge, fmtDate, money, pts, useLoyaltySettings } from './shared'
import { ProfileDialog } from './GuestsPage'
import type { LoyaltyDashboard, Tier } from './types'

export function LoyaltyPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const cfg = useLoyaltySettings()
  const q = useQuery({ queryKey: ['crm-loyalty'], queryFn: () => get<LoyaltyDashboard>('/api/crm/loyalty/dashboard') })
  const [edit, setEdit] = useState<Tier | 'new' | null>(null); const [open, setOpen] = useState<string | null>(null)
  const upkeep = useMutation({ mutationFn: () => post<{ summary: string }>('/api/crm/upkeep'), onSuccess: (r) => { toast.success(r.summary); qc.invalidateQueries({ queryKey: ['crm-loyalty'] }) }, onError: (e) => toast.error(e.message) })
  const d = q.data
  return (
    <>
      <PageHeader title="Loyalty programme" description="Members earn points on stays, outlet bills and events, climb tiers by their last 12 months' spend, and pay with points at the till."
        actions={has('crm.loyalty.manage') && <><Button variant="outline" onClick={() => upkeep.mutate()} loading={upkeep.isPending} title="Expire old points and vouchers, move tiers, queue today's greetings"><RefreshCw /> Run daily upkeep</Button>
          <Button onClick={() => setEdit('new')}><Plus /> Tier</Button></>} />
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : d && (
        <div className="space-y-5">
          <div className="grid grid-cols-2 gap-3 md:grid-cols-5">
            <Card className="p-4"><div className="text-xs text-muted-foreground">Members</div><div className="text-2xl font-semibold">{d.members}</div><div className="text-xs text-muted-foreground">+{d.newMembers30} in 30 days</div></Card>
            <Card className="p-4"><div className="text-xs text-muted-foreground">Points outstanding</div><div className="text-2xl font-semibold tabular-nums">{Math.round(d.pointsOutstanding).toLocaleString('en-GB')}</div><div className="text-xs text-muted-foreground">liability {money(d.liabilityValue)}</div></Card>
            <Card className="p-4"><div className="text-xs text-muted-foreground">Earned · used (30 days)</div><div className="text-2xl font-semibold tabular-nums">{Math.round(d.earned30).toLocaleString('en-GB')}</div><div className="text-xs text-muted-foreground">{pts(d.redeemed30)} used</div></Card>
            <Card className="p-4"><div className="text-xs text-muted-foreground">Expiring in 60 days</div><div className="text-2xl font-semibold tabular-nums">{Math.round(d.expiring60).toLocaleString('en-GB')}</div><div className="text-xs text-muted-foreground">points</div></Card>
            <Card className="p-4"><div className="text-xs text-muted-foreground">Repeat guests</div><div className="text-2xl font-semibold">{d.repeatRatePercent}%</div><div className="text-xs text-muted-foreground">came more than once</div></Card>
          </div>
          {cfg.data && (
            <div className="rounded-md border bg-muted/40 p-3 text-sm">
              Members earn <b>{cfg.data.pointsPerCedi} point{cfg.data.pointsPerCedi === 1 ? '' : 's'} per GH₵1</b> on {cfg.data.channels.map((c) => (c === 'Pos' ? 'outlet bills' : c === 'Stay' ? 'stays' : 'events')).join(', ')}; a point is worth <b>{money(cfg.data.pointValue)}</b>
              {' '}({money(cfg.data.pointValue * 100)} per 100), usable from {cfg.data.minRedeem} points{cfg.data.expiryMonths > 0 ? `, expiring after ${cfg.data.expiryMonths} months` : ', never expiring'}{cfg.data.enrolBonus > 0 ? `; ${cfg.data.enrolBonus} welcome points` : ''}.
              {has('org.settings.manage') && <> Change it under <Link to="/settings/system" className="underline">Settings → System</Link> (crm.loyalty.*).</>}
            </div>
          )}
          <div className="grid gap-5 lg:grid-cols-[1.4fr_1fr]">
            <div className="space-y-2">
              <h3 className="font-semibold">Tiers</h3>
              <Table>
                <THead><TR><TH>Tier</TH><TH className="text-right">From (12-month spend)</TH><TH className="text-right">Earn</TH><TH>Benefits</TH><TH className="text-right">Members</TH></TR></THead>
                <TBody>
                  {d.tiers.length === 0 && <EmptyRow colSpan={5}>No tiers yet. Members earn at the base rate; add tiers to reward the best guests.</EmptyRow>}
                  {d.tiers.map((t) => (
                    <TR key={t.id} className={has('crm.loyalty.manage') ? 'cursor-pointer' : ''} onClick={() => has('crm.loyalty.manage') && setEdit(t)}>
                      <TD><TierBadge tier={{ id: t.id, name: t.name, color: t.color, isVip: t.isVip }} />{!t.isActive && <Badge variant="outline" className="ml-1">inactive</Badge>}</TD>
                      <TD className="text-right tabular-nums">{money(t.minSpend)}</TD><TD className="text-right">×{t.earnMultiplier}</TD><TD className="min-w-48 text-sm text-muted-foreground">{t.benefits}</TD><TD className="text-right">{t.members}</TD>
                    </TR>
                  ))}
                </TBody>
              </Table>
              <h3 className="pt-3 font-semibold">Best guests</h3>
              <Table>
                <THead><TR><TH>Guest</TH><TH className="text-right">Visits</TH><TH className="text-right">Spend</TH><TH className="text-right">Points</TH></TR></THead>
                <TBody>
                  {d.topGuests.length === 0 && <EmptyRow colSpan={4}>No spend recorded yet.</EmptyRow>}
                  {d.topGuests.map((g) => <TR key={g.id} className="cursor-pointer" onClick={() => setOpen(g.id)}><TD><span className="font-medium">{g.fullName}</span> <TierBadge tier={g.tier} /></TD><TD className="text-right">{g.visits}</TD><TD className="text-right tabular-nums">{money(g.totalSpend)}</TD><TD className="text-right tabular-nums">{Math.round(g.pointsBalance).toLocaleString('en-GB')}</TD></TR>)}
                </TBody>
              </Table>
            </div>
            <Card className="h-fit space-y-2 p-4">
              <h3 className="font-semibold">Birthdays and anniversaries (14 days)</h3>
              {d.upcoming.length === 0 && <div className="text-sm text-muted-foreground">None coming up.</div>}
              {d.upcoming.map((u) => (
                <button key={u.guestId + u.kind} onClick={() => setOpen(u.guestId)} className="flex w-full items-center gap-2 rounded-md border px-2 py-1.5 text-left text-sm hover:border-accent">
                  {u.kind === 'Birthday' ? <Cake className="h-4 w-4 text-accent" /> : <Heart className="h-4 w-4 text-destructive" />}
                  <span className="flex-1"><span className="font-medium">{u.fullName}</span>{u.tier && <span className="text-xs text-muted-foreground"> · {u.tier}</span>}</span>
                  <span className={u.inDays === 0 ? 'font-semibold text-accent' : 'text-muted-foreground'}>{u.inDays === 0 ? 'Today' : u.inDays === 1 ? 'Tomorrow' : fmtDate(u.date)}</span>
                </button>
              ))}
              <p className="text-xs text-muted-foreground">Greetings go out automatically when a birthday or anniversary campaign is switched on (Messages).</p>
            </Card>
          </div>
        </div>
      )}
      {edit && <TierDialog tier={edit === 'new' ? null : edit} onClose={() => setEdit(null)} />}
      {open && <ProfileDialog id={open} onClose={() => setOpen(null)} onOpen={setOpen} />}
    </>
  )
}

function TierDialog({ tier, onClose }: { tier: Tier | null; onClose: () => void }) {
  const qc = useQueryClient()
  const [f, setF] = useState({ name: tier?.name ?? '', rank: tier?.rank ?? 1, minSpend: tier?.minSpend ?? 0, earnMultiplier: tier?.earnMultiplier ?? 1, isVip: tier?.isVip ?? false, benefits: tier?.benefits ?? '', color: tier?.color ?? '#d97706', isActive: tier?.isActive ?? true })
  const save = useMutation({
    mutationFn: () => (tier ? put(`/api/crm/tiers/${tier.id}`, f) : post('/api/crm/tiers', f)),
    onSuccess: () => { toast.success('Tier saved'); qc.invalidateQueries({ queryKey: ['crm-loyalty'] }); qc.invalidateQueries({ queryKey: ['crm-tiers'] }); onClose() }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={tier ? tier.name : 'New tier'}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-[1fr_6rem_5rem]">
            <Field label="Name"><Input required value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
            <Field label="Rank"><Input type="number" min={1} value={f.rank} onChange={(e) => setF({ ...f, rank: Number(e.target.value) })} /></Field>
            <Field label="Colour"><Input type="color" className="h-10 p-1" value={f.color} onChange={(e) => setF({ ...f, color: e.target.value })} /></Field>
          </div>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="From 12-month spend (GH₵)"><Input type="number" min={0} step="0.01" value={f.minSpend} onChange={(e) => setF({ ...f, minSpend: Number(e.target.value) })} /></Field>
            <Field label="Points multiplier"><Input type="number" min={0.1} max={10} step="0.1" value={f.earnMultiplier} onChange={(e) => setF({ ...f, earnMultiplier: Number(e.target.value) })} /></Field>
          </div>
          <Field label="Benefits"><Textarea rows={2} value={f.benefits} onChange={(e) => setF({ ...f, benefits: e.target.value })} /></Field>
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isVip} onChange={(e) => setF({ ...f, isVip: e.target.checked })} /> Members in this tier are VIPs at the front desk</label>
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} /> Active</label>
          <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
