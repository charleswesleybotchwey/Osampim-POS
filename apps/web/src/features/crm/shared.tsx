import { useEffect, useState } from 'react'
import { NavLink, Outlet } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Award, Search, UserPlus, X } from 'lucide-react'
import { get, post } from '@/lib/api'
import { cn } from '@/lib/utils'
import { formatMoney } from '@/lib/money'
import { useSession } from '@/stores/session'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Spinner } from '@/components/ui/page'
import type { GuestCard, LoyaltySettings, Staff, Tier, TierRef } from './types'

const TABS = [
  { to: 'guests', label: 'Guests', permission: 'crm.view' },
  { to: 'loyalty', label: 'Loyalty', permission: 'crm.view' },
  { to: 'vouchers', label: 'Vouchers & coupons', permission: 'crm.view' },
  { to: 'feedback', label: 'Feedback', permission: 'crm.view' },
  { to: 'campaigns', label: 'Messages', permission: 'crm.campaigns.send' },
]

export function CrmLayout() {
  const has = useSession((s) => s.has)
  return (
    <div className="space-y-5">
      <nav className="-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0">
        {TABS.filter((t) => has(t.permission)).map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>{t.label}</NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

export const money = (v: number) => formatMoney(v)
export const pts = (v: number) => `${Math.round(v).toLocaleString('en-GB')} pts`
export const fmtDate = (iso: string | null | undefined) => (iso ? new Date(iso.length === 10 ? iso + 'T12:00:00' : iso).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' }) : '—')
export const fmtDay = (iso: string) => new Date(iso.length === 10 ? iso + 'T12:00:00' : iso).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })
export const fmtWhen = (iso: string) => new Date(iso).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })
export const todayIso = () => { const d = new Date(); d.setMinutes(d.getMinutes() - d.getTimezoneOffset()); return d.toISOString().slice(0, 10) }
export const addDays = (iso: string, n: number) => { const d = new Date(iso + 'T12:00:00'); d.setDate(d.getDate() + n); return d.toISOString().slice(0, 10) }

export const useLoyaltySettings = () => useQuery({ queryKey: ['crm-loyalty-settings'], queryFn: () => get<LoyaltySettings>('/api/crm/loyalty/settings'), staleTime: 10 * 60_000 })
export const useTiers = () => useQuery({ queryKey: ['crm-tiers'], queryFn: () => get<Tier[]>('/api/crm/tiers'), staleTime: 60_000 })
export const useStaff = (enabled = true) => useQuery({ queryKey: ['crm-staff'], enabled, queryFn: () => get<Staff[]>('/api/crm/staff'), staleTime: 5 * 60_000 })

export function TierBadge({ tier, className }: { tier: TierRef | null | undefined; className?: string }) {
  if (!tier) return null
  return (
    <span className={cn('inline-flex items-center gap-1 whitespace-nowrap rounded-full border px-2 py-0.5 text-xs font-medium', className)} style={tier.color ? { borderColor: tier.color, color: tier.color } : undefined}>
      <Award className="h-3 w-3" />{tier.name}{tier.isVip && <span className="font-semibold">· VIP</span>}
    </span>
  )
}

/** One line about a guest: name, tier, points — used in pickers and on the POS bill. */
export function GuestLine({ g, onClear, className }: { g: GuestCard; onClear?: () => void; className?: string }) {
  return (
    <div className={cn('flex items-center gap-2 rounded-md border bg-secondary/40 px-2 py-1 text-sm', className)}>
      <div className="min-w-0 flex-1">
        <div className="flex flex-wrap items-center gap-1.5"><span className="truncate font-medium">{g.fullName}</span><TierBadge tier={g.tier} />{g.isVip && !g.tier?.isVip && <Badge variant="warning">VIP</Badge>}</div>
        <div className="truncate text-xs text-muted-foreground">
          {g.membershipNumber ? `${g.membershipNumber} · ${pts(g.pointsBalance)} (${money(g.pointsValue)})` : 'Not a member'}{g.preferences ? ` · ${g.preferences.split(',').join(', ')}` : ''}
        </div>
      </div>
      {onClear && <button type="button" onClick={onClear} className="text-muted-foreground hover:text-foreground" aria-label="Remove guest"><X className="h-4 w-4" /></button>}
    </div>
  )
}

/** Search guests by name, phone, e-mail or membership number; optionally add a new one (name + phone). */
export function GuestPicker({ open, onClose, onPick, allowCreate = true, title = 'Find guest' }: { open: boolean; onClose: () => void; onPick: (g: GuestCard) => void; allowCreate?: boolean; title?: string }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [q, setQ] = useState(''); const [debounced, setDebounced] = useState('')
  const [adding, setAdding] = useState(false)
  const [f, setF] = useState({ fullName: '', phone: '', email: '', enrol: true, consentSms: false, consentWhatsApp: false, consentEmail: false })
  useEffect(() => { const t = setTimeout(() => setDebounced(q.trim()), 250); return () => clearTimeout(t) }, [q])
  useEffect(() => { if (!open) { setQ(''); setAdding(false) } }, [open])
  const results = useQuery({ queryKey: ['crm-pick', debounced], enabled: open && debounced.length >= 2, queryFn: () => get<GuestCard[]>(`/api/crm/guests?search=${encodeURIComponent(debounced)}&take=20`) })
  const create = useMutation({
    mutationFn: () => post<GuestCard>('/api/crm/guests/quick', { ...f, phone: f.phone || null, email: f.email || null }),
    onSuccess: (g) => { qc.invalidateQueries({ queryKey: ['crm-guests'] }); toast.success(`${g.fullName} added${g.membershipNumber ? ` · ${g.membershipNumber}` : ''}`); onPick(g); onClose() },
    onError: (e) => toast.error(e.message),
  })
  const canCreate = allowCreate && (has('sales.sell') || has('crm.manage'))
  return (
    <Dialog open={open} onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={title} className="max-w-lg">
        {!adding ? (
          <div className="space-y-3">
            <div className="relative"><Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted-foreground" />
              <Input autoFocus className="pl-9" placeholder="Name, phone, e-mail or membership number" value={q} onChange={(e) => setQ(e.target.value)} /></div>
            <div className="max-h-80 space-y-1.5 overflow-y-auto">
              {results.isFetching && <div className="flex justify-center p-3"><Spinner /></div>}
              {results.data?.map((g) => (
                <button key={g.id} type="button" className="w-full text-left" onClick={() => { onPick(g); onClose() }}><GuestLine g={g} className="hover:border-accent" /></button>
              ))}
              {debounced.length >= 2 && results.data?.length === 0 && <div className="p-3 text-center text-sm text-muted-foreground">No guest found.</div>}
            </div>
            {canCreate && <Button type="button" variant="outline" className="w-full" onClick={() => { setAdding(true); setF({ ...f, fullName: /\d/.test(q) ? '' : q, phone: /\d/.test(q) ? q : '' }) }}><UserPlus /> New guest</Button>}
          </div>
        ) : (
          <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); create.mutate() }}>
            <Field label="Full name"><Input autoFocus required value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} /></Field>
            <div className="grid gap-3 sm:grid-cols-2">
              <Field label="Phone"><Input inputMode="tel" value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} /></Field>
              <Field label="E-mail"><Input type="email" value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} /></Field>
            </div>
            <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.enrol} onChange={(e) => setF({ ...f, enrol: e.target.checked })} /> Join the loyalty programme (membership number now)</label>
            <div className="rounded-md border p-2 text-sm">
              <div className="mb-1 text-xs text-muted-foreground">The guest agrees to receive offers by (ask, do not assume):</div>
              <div className="flex flex-wrap gap-4">
                <label className="flex items-center gap-2"><input type="checkbox" checked={f.consentSms} onChange={(e) => setF({ ...f, consentSms: e.target.checked })} /> SMS</label>
                <label className="flex items-center gap-2"><input type="checkbox" checked={f.consentWhatsApp} onChange={(e) => setF({ ...f, consentWhatsApp: e.target.checked })} /> WhatsApp</label>
                <label className="flex items-center gap-2"><input type="checkbox" checked={f.consentEmail} onChange={(e) => setF({ ...f, consentEmail: e.target.checked })} /> E-mail</label>
              </div>
            </div>
            <DialogFooter><Button type="button" variant="ghost" onClick={() => setAdding(false)}>Back</Button><Button type="submit" loading={create.isPending} disabled={!f.fullName.trim() || (!f.phone.trim() && !f.email.trim())}>Add guest</Button></DialogFooter>
          </form>
        )}
      </DialogContent>
    </Dialog>
  )
}

/** Prints a membership card (credit-card size) with the number as a barcode-friendly text block. */
export function printMemberCard(g: GuestCard, hotel = 'Osampim') {
  const esc = (s: string) => s.replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]!))
  const w = window.open('', '_blank', 'width=420,height=320')
  if (!w) return
  w.document.write(`<!doctype html><html><head><meta charset="utf-8"><title>${esc(g.membershipNumber ?? '')}</title><style>
    @page { size: 85.6mm 54mm; margin: 0 } body { margin: 0; font-family: system-ui, sans-serif }
    .c { width: 85.6mm; height: 54mm; box-sizing: border-box; padding: 5mm; border-radius: 3mm; background: ${g.tier?.color ?? '#1e293b'}; color: #fff; display: flex; flex-direction: column; justify-content: space-between }
    .h { font-size: 11pt; font-weight: 700; letter-spacing: .04em } .t { font-size: 8pt; opacity: .85 } .n { font: 600 15pt ui-monospace, monospace; letter-spacing: .12em } .g { font-size: 10pt }
  </style></head><body><div class="c"><div><div class="h">${esc(hotel)}</div><div class="t">${esc(g.tier?.name ?? 'Member')}</div></div>
  <div><div class="n">${esc(g.membershipNumber ?? '')}</div><div class="g">${esc(g.fullName)}</div></div></div><script>window.onload=()=>{window.print()}</script></body></html>`)
  w.document.close()
}
