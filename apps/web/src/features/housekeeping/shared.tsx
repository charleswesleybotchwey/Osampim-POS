import { useEffect, useState } from 'react'
import { NavLink, Outlet } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Check, Play, SkipForward, ShieldCheck, ShieldX, Moon, Star } from 'lucide-react'
import { get, post } from '@/lib/api'
import { getHub } from '@/lib/signalr'
import { cn, formatDateTime } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import type { HkBoard, HkTask, HkTaskStatus, Staff } from './types'
import { KIND_LABEL, STATUS_LABEL } from './types'

const TABS = [
  { to: 'rooms', label: 'Rooms', permission: 'housekeeping.view' },
  { to: 'my', label: 'My rooms', permission: 'housekeeping.tasks' },
  { to: 'minibar', label: 'Minibar', permission: 'housekeeping.view' },
  { to: 'laundry', label: 'Guest laundry', permission: 'housekeeping.view' },
  { to: 'linen', label: 'Linen', permission: 'housekeeping.view' },
  { to: 'lost-found', label: 'Lost & found', permission: 'housekeeping.view' },
  { to: 'setup', label: 'Setup', permission: 'housekeeping.assign' },
]

/** Tabs plus live updates: room changes refresh the board, and attendants hear about new rooms and failed inspections. */
export function HousekeepingLayout() {
  const has = useSession((s) => s.has)
  const qc = useQueryClient()
  useEffect(() => {
    const hub = getHub()
    const refresh = () => { qc.invalidateQueries({ queryKey: ['hk-board'] }); qc.invalidateQueries({ queryKey: ['hk-tasks'] }) }
    const assigned = (p: { count: number; rooms: string[] }) => { toast.info(`You have ${p.count} new room${p.count === 1 ? '' : 's'}: ${p.rooms.join(', ')}`); refresh() }
    const failed = (p: { room: string; note?: string }) => { toast.error(`Room ${p.room} failed inspection${p.note ? `: ${p.note}` : ''}`, { duration: 15_000 }); refresh() }
    hub.on('housekeeping.room', refresh); hub.on('housekeeping.assigned', assigned); hub.on('housekeeping.failed', failed)
    return () => { hub.off('housekeeping.room', refresh); hub.off('housekeeping.assigned', assigned); hub.off('housekeeping.failed', failed) }
  }, [qc])
  return (
    <div className="space-y-5">
      <nav className="-mx-3 flex gap-1 overflow-x-auto px-3 pb-1 md:mx-0 md:px-0">
        {TABS.filter((t) => has(t.permission)).map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => cn('whitespace-nowrap rounded-full px-4 py-2 text-sm font-medium transition-colors', isActive ? 'bg-primary text-primary-foreground' : 'bg-secondary text-secondary-foreground hover:bg-secondary/70')}>
            {t.label}
          </NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}

export const useBoard = () => useQuery({ queryKey: ['hk-board'], queryFn: () => get<HkBoard>('/api/housekeeping/board'), refetchInterval: 60_000 })
export const useStaff = () => useQuery({ queryKey: ['hk-staff'], queryFn: () => get<Staff[]>('/api/housekeeping/staff') })

export const STATUS_TONE: Record<HkTaskStatus, string> = {
  Pending: 'bg-warning/20 text-foreground', InProgress: 'bg-sky-500/15 text-sky-700 dark:text-sky-300', Cleaned: 'bg-accent/20 text-foreground',
  Passed: 'bg-success/15 text-success', Skipped: 'bg-secondary text-muted-foreground',
}

/** All the moves on one task: start, tick the checklist, cleaned, skip, inspect. Used on the board and on "My rooms". */
export function TaskPanel({ task, onChanged, compact = false }: { task: HkTask; onChanged?: (t: HkTask) => void; compact?: boolean }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const me = useSession((s) => s.user?.id)
  const [mode, setMode] = useState<null | 'skip' | 'fail'>(null)
  const [text, setText] = useState('')
  const mine = task.assignedTo === me || has('housekeeping.assign')
  const canWork = has('housekeeping.tasks') && mine
  const act = useMutation({
    mutationFn: ({ path, body }: { path: string; body?: unknown }) => post<HkTask>(`/api/housekeeping/tasks/${task.id}/${path}`, body),
    onSuccess: (t) => { qc.invalidateQueries({ queryKey: ['hk-board'] }); qc.invalidateQueries({ queryKey: ['hk-tasks'] }); setMode(null); setText(''); onChanged?.(t) },
    onError: (e) => toast.error(e.message),
  })
  const done = task.items.filter((i) => i.done).length
  const working = task.status === 'InProgress'
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <span className={cn('rounded px-2 py-0.5 text-xs font-medium', STATUS_TONE[task.status])}>{STATUS_LABEL[task.status]}</span>
        <span className="font-medium">{KIND_LABEL[task.kind]}</span>
        {task.priority && <Badge variant="destructive"><Star className="mr-1 h-3 w-3" />Arrival today</Badge>}
        {task.doNotDisturb && <Badge variant="warning"><Moon className="mr-1 h-3 w-3" />DND</Badge>}
        <span className="text-muted-foreground">{task.assignedName ?? 'Not assigned'}</span>
      </div>
      {task.failCount > 0 && task.inspectionNote && task.status !== 'Passed' && <div className="rounded-md bg-destructive/10 px-3 py-2 text-sm text-destructive">Redo: {task.inspectionNote}</div>}
      {task.skipReason && task.status === 'Skipped' && <div className="rounded-md bg-secondary px-3 py-2 text-sm">Skipped: {task.skipReason}</div>}
      {task.notes && <div className="text-sm italic text-muted-foreground">{task.notes}</div>}
      {(!compact || working) && task.items.length > 0 && (
        <div>
          <div className="mb-1 text-xs text-muted-foreground">Checklist {done}/{task.items.length}</div>
          <ul className="divide-y rounded-lg border">
            {task.items.map((i) => (
              <li key={i.id}>
                <button disabled={!canWork || !working || act.isPending} onClick={() => act.mutate({ path: `items/${i.id}/toggle` })}
                  className={cn('flex w-full items-center gap-3 px-3 py-2.5 text-left text-sm disabled:cursor-default', i.done && 'text-muted-foreground line-through')}>
                  <span className={cn('flex h-5 w-5 shrink-0 items-center justify-center rounded border', i.done ? 'border-success bg-success text-white' : 'border-input')}>{i.done && <Check className="h-3.5 w-3.5" />}</span>
                  {i.label}
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}
      {mode ? (
        <form className="space-y-2" onSubmit={(e) => { e.preventDefault(); if (!text.trim()) return; mode === 'skip' ? act.mutate({ path: 'skip', body: { reason: text.trim() } }) : act.mutate({ path: 'inspect', body: { passed: false, note: text.trim() } }) }}>
          <Field label={mode === 'skip' ? 'Why skip it?' : 'What needs redoing?'}><Input autoFocus value={text} onChange={(e) => setText(e.target.value)} placeholder={mode === 'skip' ? 'DND sign, guest asked to come later…' : 'Dust under the bed, towels missing…'} /></Field>
          <div className="flex gap-2"><Button type="button" variant="outline" onClick={() => setMode(null)}>Back</Button><Button type="submit" variant={mode === 'fail' ? 'destructive' : 'default'} disabled={!text.trim()} loading={act.isPending}>{mode === 'skip' ? 'Skip room' : 'Send back'}</Button></div>
        </form>
      ) : (
        <div className="flex flex-wrap gap-2">
          {canWork && (task.status === 'Pending' || task.status === 'Skipped') && <Button size="lg" className="flex-1" onClick={() => act.mutate({ path: 'start' })} loading={act.isPending}><Play /> Start</Button>}
          {canWork && working && <Button size="lg" className="flex-1" disabled={done < task.items.length} onClick={() => act.mutate({ path: 'cleaned' })} loading={act.isPending}><Check /> Room cleaned</Button>}
          {canWork && (task.status === 'Pending' || working) && <Button size="lg" variant="outline" onClick={() => setMode('skip')}><SkipForward /> Skip</Button>}
          {has('housekeeping.inspect') && task.status === 'Cleaned' && <>
            <Button size="lg" className="flex-1" onClick={() => act.mutate({ path: 'inspect', body: { passed: true, note: null } })} loading={act.isPending}><ShieldCheck /> Pass</Button>
            <Button size="lg" variant="destructive" onClick={() => setMode('fail')}><ShieldX /> Fail</Button>
          </>}
        </div>
      )}
      {!compact && (task.startedAt || task.cleanedAt || task.inspectedAt) && (
        <div className="text-xs text-muted-foreground">
          {task.startedAt && <>Started {formatDateTime(task.startedAt)}. </>}{task.cleanedAt && <>Cleaned {formatDateTime(task.cleanedAt)}. </>}
          {task.inspectedAt && <>Inspected by {task.inspectorName ?? '—'} {formatDateTime(task.inspectedAt)}.</>}
        </div>
      )}
    </div>
  )
}
