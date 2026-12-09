import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Cake, Sparkles } from 'lucide-react'
import { get } from '@/lib/api'
import { useSession } from '@/stores/session'
import { Badge } from '@/components/ui/badge'
import { TierBadge, fmtDate, money } from './shared'
import { ProfileDialog } from './GuestsPage'
import type { GuestCard } from './types'

/** What CRM knows about a guest, for the front desk (booking, check-in) and events: tier, history, preferences, a birthday during the stay. */
export function GuestInsight({ guestId, from, to }: { guestId: string | null | undefined; from?: string; to?: string }) {
  const has = useSession((s) => s.has); const online = useSession((s) => s.online)
  const [open, setOpen] = useState(false)
  const q = useQuery({ queryKey: ['pos-guest', guestId], enabled: !!guestId && has('crm.view') && online, staleTime: 60_000, queryFn: () => get<GuestCard>(`/api/crm/guests/card?guestId=${guestId}`) })
  const g = q.data
  if (!g) return null
  const bday = g.birthday && from && to ? (() => {
    const y = Number(from.slice(0, 4)); const md = g.birthday!.slice(4)
    return [`${y}${md}`, `${y + 1}${md}`].some((d) => d >= from && d <= to)
  })() : false
  return (
    <div className="space-y-1 rounded-lg border border-accent/40 bg-accent/5 p-3 text-sm">
      <div className="flex flex-wrap items-center gap-2"><Sparkles className="h-4 w-4 text-accent" />
        {g.visits > 0 ? <span><b>{g.visits}</b> visit{g.visits === 1 ? '' : 's'} · {money(g.totalSpend)} · last {fmtDate(g.lastVisitAt)}</span> : <span>First visit</span>}
        <TierBadge tier={g.tier} />{g.membershipNumber && <span className="font-mono text-xs">{g.membershipNumber} · {Math.round(g.pointsBalance).toLocaleString('en-GB')} pts</span>}
        {has('crm.view') && <button type="button" className="ml-auto text-xs underline" onClick={() => setOpen(true)}>Profile</button>}
      </div>
      {g.preferences && <div className="flex flex-wrap gap-1">{g.preferences.split(',').map((t) => <Badge key={t} variant="secondary">{t}</Badge>)}</div>}
      {bday && <div className="flex items-center gap-1 text-accent"><Cake className="h-4 w-4" /> Birthday during the stay ({fmtDate(g.birthday)})</div>}
      {open && <ProfileDialog id={g.id} onClose={() => setOpen(false)} />}
    </div>
  )
}
