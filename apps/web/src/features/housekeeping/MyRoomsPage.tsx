import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ChevronDown, Moon, Star } from 'lucide-react'
import { get } from '@/lib/api'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { TaskPanel, STATUS_TONE } from './shared'
import type { HkTask } from './types'
import { KIND_LABEL, STATUS_LABEL } from './types'

/** The attendant's phone screen: my rooms in working order, tap one to open its checklist. Inspectors also see rooms waiting for them. */
export function MyRoomsPage() {
  const has = useSession((s) => s.has)
  const mine = useQuery({ queryKey: ['hk-tasks', 'mine'], queryFn: () => get<HkTask[]>('/api/housekeeping/tasks', { mine: true }), refetchInterval: 60_000 })
  const all = useQuery({ queryKey: ['hk-tasks', 'all'], enabled: has('housekeeping.inspect'), queryFn: () => get<HkTask[]>('/api/housekeeping/tasks'), refetchInterval: 60_000 })
  const [openId, setOpenId] = useState<string | null>(null)
  if (mine.isLoading) return <Loading />
  if (mine.error) return <ErrorBox error={mine.error} />
  const tasks = mine.data ?? []
  const todo = tasks.filter((t) => t.status !== 'Passed' && t.status !== 'Cleaned')
  const finished = tasks.filter((t) => t.status === 'Passed' || t.status === 'Cleaned')
  const inspect = (all.data ?? []).filter((t) => t.status === 'Cleaned')
  const current = todo.find((t) => t.status === 'InProgress')
  const row = (t: HkTask) => {
    const open = openId === t.id || (openId === null && current?.id === t.id)
    return (
      <div key={t.id} className={cn('overflow-hidden rounded-xl border bg-card', t.status === 'InProgress' && 'border-sky-400')}>
        <button className="flex w-full items-center gap-3 px-3 py-3 text-left" onClick={() => setOpenId(open ? '' : t.id)}>
          <span className="w-14 text-2xl font-bold">{t.roomNumber}</span>
          <div className="min-w-0 flex-1">
            <div className="flex items-center gap-1.5 text-sm font-medium">{KIND_LABEL[t.kind]}{t.priority && <Star className="h-4 w-4 text-destructive" />}{t.doNotDisturb && <Moon className="h-4 w-4 text-warning" />}</div>
            <div className="truncate text-xs text-muted-foreground">{t.roomType}{t.guestName ? ` · ${t.guestName}` : ''}{t.failCount ? ` · redo ×${t.failCount}` : ''}</div>
          </div>
          <span className={cn('rounded px-2 py-0.5 text-xs font-medium', STATUS_TONE[t.status])}>{STATUS_LABEL[t.status]}</span>
          <ChevronDown className={cn('h-4 w-4 transition', open && 'rotate-180')} />
        </button>
        {open && <div className="border-t p-3"><TaskPanel task={t} compact={t.status !== 'InProgress'} /></div>}
      </div>
    )
  }
  return (
    <div className="mx-auto max-w-2xl">
      <PageHeader title="My rooms" description={`${todo.length} to do · ${finished.length} done today. Rooms with a star have guests arriving: do them first.`} />
      <div className="space-y-2">
        {todo.length === 0 && <div className="rounded-xl border bg-card p-6 text-center text-sm text-muted-foreground">No rooms waiting for you.</div>}
        {todo.map(row)}
      </div>
      {has('housekeeping.inspect') && inspect.length > 0 && (
        <>
          <h3 className="mb-2 mt-6 text-xs font-semibold uppercase tracking-wide text-muted-foreground">Waiting for inspection</h3>
          <div className="space-y-2">{inspect.map(row)}</div>
        </>
      )}
      {finished.length > 0 && (
        <>
          <h3 className="mb-2 mt-6 text-xs font-semibold uppercase tracking-wide text-muted-foreground">Done today</h3>
          <div className="space-y-2 opacity-80">{finished.filter((t) => !inspect.some((i) => i.id === t.id)).map(row)}</div>
        </>
      )}
    </div>
  )
}
