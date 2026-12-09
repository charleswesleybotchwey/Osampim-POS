import { useEffect, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Bell, CheckCheck, CheckCircle2 } from 'lucide-react'
import { get, post } from '@/lib/api'
import { getHub, startHub } from '@/lib/signalr'
import { cn, formatDateTime } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input } from '@/components/ui/input'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import type { FollowUp, InboxItem, InboxPage as Page } from './types'

const DOT: Record<InboxItem['severity'], string> = { info: 'bg-primary', warning: 'bg-warning', critical: 'bg-destructive' }

function useInbox(unread = false, take = 20) {
  return useQuery({ queryKey: ['inbox', unread, take], queryFn: () => get<Page>('/api/inbox', { unread, take }), refetchInterval: 120_000 })
}

/** The bell at the top of the screen: unread notices, pushed live from the server. */
export function InboxBell() {
  const qc = useQueryClient()
  const navigate = useNavigate()
  const user = useSession((s) => s.user)
  const q = useInbox(false, 8)
  useEffect(() => {
    const hub = getHub()
    const onNew = (m: InboxItem) => {
      qc.invalidateQueries({ queryKey: ['inbox'] })
      const show = m.severity === 'critical' ? toast.error : m.severity === 'warning' ? toast.warning : toast.info
      show(m.title, { description: m.body.length > 140 ? m.body.slice(0, 140) + '…' : m.body, duration: 10_000 })
    }
    hub.on('inbox', onNew)
    void startHub()
    return () => { hub.off('inbox', onNew) }
  }, [qc])
  const read = useMutation({ mutationFn: (id: string) => post(`/api/inbox/${id}/read`), onSuccess: () => qc.invalidateQueries({ queryKey: ['inbox'] }) })
  if (!user) return null
  const unread = q.data?.unread ?? 0
  const tasks = q.data?.openTasks ?? 0
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" size="sm" className="relative" aria-label={`Inbox, ${unread} unread`}>
          <Bell />
          {unread + tasks > 0 && <span className="absolute -right-0.5 -top-0.5 min-w-4 rounded-full bg-destructive px-1 text-center text-[10px] font-bold leading-4 text-white">{unread + tasks > 99 ? '99+' : unread + tasks}</span>}
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end" className="w-80">
        <DropdownMenuLabel>{unread ? `${unread} unread` : 'Nothing unread'}{tasks ? ` · ${tasks} open task${tasks === 1 ? '' : 's'}` : ''}</DropdownMenuLabel>
        <DropdownMenuSeparator />
        {(q.data?.items ?? []).slice(0, 6).map((m) => (
          <DropdownMenuItem key={m.id} onSelect={() => { if (!m.readAt) read.mutate(m.id); navigate(m.link ?? '/inbox') }} className="items-start">
            <span className={cn('mt-1.5 h-2 w-2 shrink-0 rounded-full', m.readAt ? 'bg-transparent' : DOT[m.severity])} />
            <span className="min-w-0"><span className={cn('block truncate', !m.readAt && 'font-semibold')}>{m.title}</span><span className="block text-xs text-muted-foreground">{formatDateTime(m.createdAt)}</span></span>
          </DropdownMenuItem>
        ))}
        {(q.data?.items.length ?? 0) === 0 && <div className="px-2 py-3 text-sm text-muted-foreground">No notices yet.</div>}
        <DropdownMenuSeparator />
        <DropdownMenuItem onSelect={() => navigate('/inbox')}>Open the inbox</DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  )
}

/** /inbox: every notice for me, and the follow-up tasks given to me. */
export function InboxPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const [unreadOnly, setUnreadOnly] = useState(false)
  const [allTasks, setAllTasks] = useState(false)
  const [doneTab, setDoneTab] = useState(false)
  const notices = useInbox(unreadOnly, 100)
  const tasks = useQuery({ queryKey: ['inbox-tasks', allTasks, doneTab], queryFn: () => get<FollowUp[]>('/api/inbox/tasks', { all: allTasks, done: doneTab }) })
  const [finishing, setFinishing] = useState<{ task: FollowUp; note: string } | null>(null)
  const refresh = () => { qc.invalidateQueries({ queryKey: ['inbox'] }); qc.invalidateQueries({ queryKey: ['inbox-tasks'] }) }
  const readAll = useMutation({ mutationFn: () => post('/api/inbox/read-all'), onSuccess: refresh })
  const read = useMutation({ mutationFn: (id: string) => post(`/api/inbox/${id}/read`), onSuccess: refresh })
  const done = useMutation({
    mutationFn: () => post(`/api/inbox/tasks/${finishing!.task.id}/done`, { note: finishing!.note || null }),
    onSuccess: () => { setFinishing(null); refresh(); toast.success('Task done') },
    onError: (e) => toast.error(e.message),
  })
  return (
    <div className="space-y-8">
      <section>
        <PageHeader title="Tasks" description="Follow-ups the rules gave you. Anyone the task was given to can mark it done."
          actions={<div className="flex gap-1">
            <Button size="sm" variant={doneTab ? 'outline' : 'default'} onClick={() => setDoneTab(false)}>Open</Button>
            <Button size="sm" variant={doneTab ? 'default' : 'outline'} onClick={() => setDoneTab(true)}>Done</Button>
            {has('automation.manage') && <Button size="sm" variant="outline" onClick={() => setAllTasks(!allTasks)}>{allTasks ? 'Only mine' : "Everyone's"}</Button>}
          </div>} />
        {tasks.isLoading ? <Loading /> : tasks.error ? <ErrorBox error={tasks.error} /> : (
          <div className="space-y-2">
            {tasks.data?.map((t) => (
              <div key={t.id} className={cn('flex flex-wrap items-start gap-3 rounded-lg border p-3', t.overdue && 'border-destructive/50')}>
                <div className="min-w-0 flex-1">
                  <div className="font-medium">{t.title}{t.overdue && <Badge variant="destructive" className="ml-2">Overdue</Badge>}</div>
                  {t.details && <p className="whitespace-pre-line text-sm text-muted-foreground">{t.details}</p>}
                  <div className="mt-1 text-xs text-muted-foreground">
                    {t.status === 'Open' ? `Due ${formatDateTime(t.dueAt)}` : `Done by ${t.doneByName}, ${formatDateTime(t.doneAt)}`} · for {t.assignedTo.join(', ')}{t.ruleName ? ` · rule "${t.ruleName}"` : ''}
                    {t.note && <> · "{t.note}"</>}
                  </div>
                </div>
                {t.link && <Link to={t.link} className="text-sm underline">Open</Link>}
                {t.status === 'Open' && <Button size="sm" onClick={() => setFinishing({ task: t, note: '' })}><CheckCircle2 /> Done</Button>}
              </div>
            ))}
            {tasks.data?.length === 0 && <p className="rounded-lg border p-4 text-sm text-muted-foreground">{doneTab ? 'No finished tasks yet.' : 'No open tasks.'}</p>}
          </div>
        )}
      </section>

      <section>
        <PageHeader title="Notices" actions={<div className="flex gap-1">
          <Button size="sm" variant="outline" onClick={() => setUnreadOnly(!unreadOnly)}>{unreadOnly ? 'Show all' : 'Unread only'}</Button>
          <Button size="sm" variant="outline" onClick={() => readAll.mutate()} loading={readAll.isPending} disabled={!notices.data?.unread}><CheckCheck /> Mark all read</Button>
        </div>} />
        {notices.isLoading ? <Loading /> : notices.error ? <ErrorBox error={notices.error} /> : (
          <div className="divide-y rounded-lg border">
            {notices.data?.items.map((m) => (
              <div key={m.id} className={cn('flex gap-3 p-3', !m.readAt && 'bg-secondary/40')}>
                <span className={cn('mt-1.5 h-2.5 w-2.5 shrink-0 rounded-full', DOT[m.severity])} />
                <div className="min-w-0 flex-1">
                  <div className={cn(!m.readAt && 'font-semibold')}>{m.title}</div>
                  <p className="whitespace-pre-line text-sm text-muted-foreground">{m.body}</p>
                  <div className="mt-1 text-xs text-muted-foreground">{formatDateTime(m.createdAt)}</div>
                </div>
                <div className="flex shrink-0 flex-col items-end gap-1">
                  {m.link && <Link to={m.link} className="text-sm underline" onClick={() => !m.readAt && read.mutate(m.id)}>Open</Link>}
                  {!m.readAt && <button className="text-xs text-muted-foreground underline" onClick={() => read.mutate(m.id)}>Mark read</button>}
                </div>
              </div>
            ))}
            {notices.data?.items.length === 0 && <p className="p-4 text-sm text-muted-foreground">{unreadOnly ? 'Nothing unread.' : 'No notices yet. Notices come from rules (Settings → Rules) and from the system, such as a time clock going offline.'}</p>}
          </div>
        )}
      </section>

      <Dialog open={!!finishing} onOpenChange={(o) => !o && setFinishing(null)}>
        {finishing && (
          <DialogContent title={finishing.task.title}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); done.mutate() }}>
              <Input placeholder="What was done (optional)" maxLength={512} value={finishing.note} onChange={(e) => setFinishing({ ...finishing, note: e.target.value })} />
              <DialogFooter><Button type="submit" loading={done.isPending}>Mark done</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </div>
  )
}
