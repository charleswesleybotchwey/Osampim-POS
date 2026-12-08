import { useMemo, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ListPlus, Users, Moon, Star, LogOut, Ban, Plus } from 'lucide-react'
import { post, put } from '@/lib/api'
import { cn, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Select, Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Switch } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { TaskPanel, useBoard, useStaff, STATUS_TONE } from './shared'
import type { HkRoom, HkTaskKind } from './types'
import { KIND_LABEL, STATUS_LABEL } from './types'

const HK_TONE = { Dirty: 'border-warning bg-warning/10', Clean: 'border-sky-400 bg-sky-500/5', Inspected: 'border-success bg-success/10' } as const
type Filter = 'all' | 'dirty' | 'ready' | 'occupied' | 'inspect' | 'unassigned'

/** The housekeeping board: every room by floor with its cleaning state, who has it, and what is happening in it today. */
export function BoardPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const board = useBoard()
  const [filter, setFilter] = useState<Filter>('all')
  const [open, setOpen] = useState<HkRoom | null>(null)
  const [autoOpen, setAutoOpen] = useState(false)
  const canAssign = has('housekeeping.assign')
  const generate = useMutation({
    mutationFn: () => post<{ departures: number; stayovers: number; total: number }>('/api/housekeeping/tasks/generate'),
    onSuccess: (r) => { toast.success(r.total ? `${r.departures} departure and ${r.stayovers} stay-over clean${r.total === 1 ? '' : 's'} added` : 'The list is already up to date'); qc.invalidateQueries({ queryKey: ['hk-board'] }) },
    onError: (e) => toast.error(e.message),
  })
  const rooms = useMemo(() => (board.data?.rooms ?? []).filter((r) => {
    switch (filter) {
      case 'dirty': return r.housekeeping === 'Dirty'
      case 'ready': return r.housekeeping !== 'Dirty' && !r.occupied && !r.block
      case 'occupied': return r.occupied
      case 'inspect': return r.task?.status === 'Cleaned'
      case 'unassigned': return !!r.task && !r.task.assignedTo && r.task.status === 'Pending'
      default: return true
    }
  }), [board.data, filter])
  if (board.isLoading) return <Loading />
  if (board.error) return <ErrorBox error={board.error} />
  const b = board.data!
  const floors = [...new Set(rooms.map((r) => r.floor))].sort((x, y) => x - y)
  const live = open ? b.rooms.find((r) => r.roomId === open.roomId) ?? open : null
  const chips: { key: Filter; label: string; n: number }[] = [
    { key: 'all', label: 'All', n: b.rooms.length }, { key: 'dirty', label: 'Dirty', n: b.dirty }, { key: 'ready', label: 'Ready to sell', n: b.rooms.filter((r) => r.housekeeping !== 'Dirty' && !r.occupied && !r.block).length },
    { key: 'occupied', label: 'Occupied', n: b.rooms.filter((r) => r.occupied).length }, { key: 'inspect', label: 'To inspect', n: b.awaitingInspection },
    { key: 'unassigned', label: 'Unassigned', n: b.rooms.filter((r) => r.task && !r.task.assignedTo && r.task.status === 'Pending').length },
  ]

  return (
    <>
      <PageHeader title="Housekeeping" description={`${b.dirty} dirty · ${b.clean} clean · ${b.inspected} inspected · ${b.pending} to do · ${b.inProgress} being cleaned · ${b.awaitingInspection} awaiting inspection`}
        actions={canAssign && <div className="flex gap-2">
          <Button variant="outline" onClick={() => generate.mutate()} loading={generate.isPending}><ListPlus /> Build today's list</Button>
          <Button onClick={() => setAutoOpen(true)}><Users /> Assign rooms</Button>
        </div>} />
      <div className="mb-4 flex flex-wrap gap-1.5">
        {chips.map((c) => (
          <button key={c.key} onClick={() => setFilter(c.key)} className={cn('rounded-full border px-3 py-1 text-sm', filter === c.key ? 'border-primary bg-primary text-primary-foreground' : 'bg-card')}>
            {c.label} <span className="opacity-70">{c.n}</span>
          </button>
        ))}
      </div>
      {floors.length === 0 && <div className="py-10 text-center text-sm text-muted-foreground">No rooms match.</div>}
      <div className="space-y-5">
        {floors.map((f) => (
          <section key={f}>
            <h3 className="mb-2 text-xs font-semibold uppercase tracking-wide text-muted-foreground">Floor {f}</h3>
            <div className="grid grid-cols-2 gap-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-6">
              {rooms.filter((r) => r.floor === f).map((r) => (
                <button key={r.roomId} onClick={() => setOpen(r)} className={cn('rounded-xl border-2 p-2.5 text-left transition hover:shadow', r.block ? 'border-border bg-muted opacity-70' : HK_TONE[r.housekeeping])}>
                  <div className="flex items-start justify-between gap-1">
                    <span className="text-lg font-bold leading-none">{r.number}</span>
                    <span className="flex gap-1">
                      {r.arrivalToday && <span title="Arrival today"><Star className="h-4 w-4 text-destructive" /></span>}
                      {r.departureToday && <span title="Departing today"><LogOut className="h-4 w-4 text-muted-foreground" /></span>}
                      {r.doNotDisturb && <span title="Do not disturb"><Moon className="h-4 w-4 text-warning" /></span>}
                      {r.block && <span title={r.block}><Ban className="h-4 w-4" /></span>}
                    </span>
                  </div>
                  <div className="mt-1 truncate text-xs text-muted-foreground">{r.roomType} · {r.occupied ? r.guestName ?? 'Occupied' : 'Vacant'}</div>
                  <div className="mt-1.5 flex items-center justify-between gap-1">
                    <span className="text-xs font-medium">{r.housekeeping}</span>
                    {r.task && r.task.status !== 'Passed' && <span className={cn('truncate rounded px-1.5 text-[10px] font-medium', STATUS_TONE[r.task.status])}>{STATUS_LABEL[r.task.status]}</span>}
                  </div>
                  {r.task?.assignedName && r.task.status !== 'Passed' && <div className="mt-0.5 truncate text-[11px] text-muted-foreground">{r.task.assignedName}</div>}
                </button>
              ))}
            </div>
          </section>
        ))}
      </div>
      {live && <RoomDialog room={live} onClose={() => setOpen(null)} />}
      <AutoAssignDialog open={autoOpen} onClose={() => setAutoOpen(false)} />
    </>
  )
}

function RoomDialog({ room, onClose }: { room: HkRoom; onClose: () => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const staff = useStaff()
  const [kind, setKind] = useState<HkTaskKind>(room.occupied ? 'Stayover' : 'Departure')
  const [notes, setNotes] = useState('')
  const refresh = () => qc.invalidateQueries({ queryKey: ['hk-board'] })
  const dnd = useMutation({ mutationFn: (on: boolean) => put(`/api/housekeeping/rooms/${room.roomId}/dnd`, { on }), onSuccess: refresh, onError: (e) => toast.error(e.message) })
  const assign = useMutation({ mutationFn: (userId: string | null) => post('/api/housekeeping/tasks/assign', { taskIds: [room.task!.id], userId }), onSuccess: () => { refresh(); qc.invalidateQueries({ queryKey: ['hk-staff'] }) }, onError: (e) => toast.error(e.message) })
  const create = useMutation({
    mutationFn: () => post('/api/housekeeping/tasks', { id: uuid(), roomId: room.roomId, kind, priority: room.arrivalToday, notes: notes.trim() || null }),
    onSuccess: () => { toast.success(`Room ${room.number} added to the list`); setNotes(''); refresh() },
    onError: (e) => toast.error(e.message),
  })
  const open = room.task && room.task.status !== 'Passed'
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={`Room ${room.number}`}>
        <div className="space-y-4">
          <div className="text-sm text-muted-foreground">
            {room.roomType} · floor {room.floor} · <b className="text-foreground">{room.housekeeping}</b> · {room.occupied ? `occupied${room.guestName ? ` by ${room.guestName}` : ''}` : 'vacant'}
            {room.arrivalToday && ' · arrival today'}{room.departureToday && ' · leaving today'}{room.block && ` · ${room.block}`}
          </div>
          {room.occupied && has('housekeeping.tasks') && (
            <label className="flex items-center justify-between rounded-lg border px-3 py-2 text-sm">
              <span className="flex items-center gap-2"><Moon className="h-4 w-4" /> Do not disturb</span>
              <Switch checked={room.doNotDisturb} onCheckedChange={(v) => dnd.mutate(v)} />
            </label>
          )}
          {open && room.task ? (
            <>
              {has('housekeeping.assign') && (
                <Field label="Attendant">
                  <Select value={room.task.assignedTo ?? ''} onChange={(e) => assign.mutate(e.target.value || null)}>
                    <option value="">Not assigned</option>
                    {staff.data?.map((s) => <option key={s.id} value={s.id}>{s.name} · {s.credits} pts</option>)}
                  </Select>
                </Field>
              )}
              <TaskPanel task={room.task} />
            </>
          ) : has('housekeeping.assign') ? (
            <form className="space-y-3 rounded-lg border p-3" onSubmit={(e) => { e.preventDefault(); create.mutate() }}>
              <div className="text-sm font-medium">{room.task?.status === 'Passed' ? 'Inspected today. Add another job?' : 'No job on this room.'}</div>
              <div className="grid grid-cols-2 gap-2">
                <Select value={kind} onChange={(e) => setKind(e.target.value as HkTaskKind)}>{(Object.keys(KIND_LABEL) as HkTaskKind[]).map((k) => <option key={k} value={k}>{KIND_LABEL[k]}</option>)}</Select>
                <Input placeholder="Note (optional)" value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={256} />
              </div>
              <Button type="submit" loading={create.isPending}><Plus /> Add to the list</Button>
            </form>
          ) : <p className="text-sm text-muted-foreground">No cleaning job open.</p>}
        </div>
      </DialogContent>
    </Dialog>
  )
}

function AutoAssignDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const qc = useQueryClient()
  const staff = useStaff()
  const [picked, setPicked] = useState<string[]>([])
  const run = useMutation({
    mutationFn: () => post<{ assigned: number }>('/api/housekeeping/tasks/auto-assign', { userIds: picked }),
    onSuccess: (r) => { toast.success(r.assigned ? `${r.assigned} room${r.assigned === 1 ? '' : 's'} shared out` : 'Nothing left to assign'); qc.invalidateQueries({ queryKey: ['hk-board'] }); qc.invalidateQueries({ queryKey: ['hk-staff'] }); onClose() },
    onError: (e) => toast.error(e.message),
  })
  if (!open) return null
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Assign rooms">
        <p className="text-sm text-muted-foreground">Pick who is on shift. Unassigned rooms are shared out by workload (departure 3 points, stay-over 2, touch-up 1, deep clean 5), arrivals first, keeping each attendant on one stretch of rooms.</p>
        <div className="mt-3 divide-y rounded-lg border">
          {staff.data?.length === 0 && <div className="p-3 text-sm text-muted-foreground">No one has the housekeeping tasks permission yet (Settings → Roles).</div>}
          {staff.data?.map((s) => (
            <label key={s.id} className="flex cursor-pointer items-center justify-between px-3 py-2 text-sm">
              <span className="flex items-center gap-2"><input type="checkbox" className="h-4 w-4" checked={picked.includes(s.id)} onChange={(e) => setPicked(e.target.checked ? [...picked, s.id] : picked.filter((x) => x !== s.id))} />{s.name}</span>
              <span className="text-muted-foreground">{s.jobs} rooms · {s.credits} pts · {s.done} done</span>
            </label>
          ))}
        </div>
        <DialogFooter><Button onClick={() => run.mutate()} disabled={picked.length === 0} loading={run.isPending}>Share out rooms</Button></DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
