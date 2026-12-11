import { Link } from 'react-router-dom'
import { ArrowUpRight } from 'lucide-react'
import { useSession } from '@/stores/session'
import { cn } from '@/lib/utils'

/**
 * A link from a form to the place where the thing it depends on is set up (categories before products, room types before rooms…).
 * With `missing` (nothing to choose from yet) it becomes a clear instruction instead of a quiet link. What was typed in the form is
 * kept as a draft, so coming back picks up where the person left off. Hidden from people who may not open that page.
 */
export function SetupLink({ to, children, missing, permission }: { to: string; children: string; missing?: boolean; permission?: string }) {
  const has = useSession((s) => s.has)
  if (permission && !has(permission)) return missing ? <span className="text-xs text-destructive">Ask a manager to set these up first.</span> : null
  return (
    <Link to={to} className={cn('inline-flex shrink-0 items-center gap-0.5 text-xs font-semibold underline-offset-2 hover:underline',
      missing ? 'rounded-md bg-primary px-2 py-1 text-primary-foreground no-underline hover:no-underline' : 'text-primary')}>
      {children}<ArrowUpRight className="h-3.5 w-3.5" aria-hidden />
    </Link>
  )
}
