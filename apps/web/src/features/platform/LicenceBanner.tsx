import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { ShieldAlert, X } from 'lucide-react'
import { get } from '@/lib/api'
import { useSession } from '@/stores/session'
import { cn } from '@/lib/utils'
import type { Licence } from './types'

/** Shown above every page while on trial, near or past the end of the licence. */
export function LicenceBanner() {
  const has = useSession((s) => s.has)
  const [hidden, setHidden] = useState(() => sessionStorage.getItem('osampim.licence-banner') === '1')
  const q = useQuery({ queryKey: ['licence'], queryFn: () => get<Licence>('/api/platform/licence'), staleTime: 15 * 60_000, retry: 0 })
  const l = q.data
  if (!l || hidden) return null
  const show = l.status === 'Grace' || l.status === 'Expired' || l.status === 'TrialEnded' || (l.status === 'Trial' && (l.daysLeft ?? 99) <= 14) || (l.status === 'Active' && (l.daysLeft ?? 99) <= 30)
  if (!show) return null
  const severe = l.status === 'Expired' || l.status === 'TrialEnded' || l.status === 'Grace'
  return (
    <div className={cn('mb-4 flex items-start gap-3 rounded-lg border px-4 py-2.5 text-sm', severe ? 'border-destructive/40 bg-destructive/10 text-destructive' : 'border-warning/50 bg-warning/15')}>
      <ShieldAlert className="mt-0.5 h-4 w-4 shrink-0" />
      <div className="flex-1">
        {l.message}{' '}
        {has('system.licence.manage') && <Link to="/settings/licence" className="font-medium underline underline-offset-2">Licence settings</Link>}
      </div>
      {!severe && (
        <button aria-label="Hide until next sign-in" className="opacity-70 hover:opacity-100" onClick={() => { sessionStorage.setItem('osampim.licence-banner', '1'); setHidden(true) }}>
          <X className="h-4 w-4" />
        </button>
      )}
    </div>
  )
}
