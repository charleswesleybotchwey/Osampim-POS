import { useEffect, useState } from 'react'
import { Link, Navigate } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { Delete } from 'lucide-react'
import { AuthLayout } from './AuthLayout'
import { usePinLogin } from './useAuth'
import { api } from '@/lib/api'
import { kvGet, kvSet } from '@/lib/db'
import { useSession } from '@/stores/session'
import { Button } from '@/components/ui/button'
import { ErrorBox } from '@/components/ui/page'
import { cn } from '@/lib/utils'

type TerminalUser = { id: string; username: string; fullName: string }

export function PinLoginPage() {
  const deviceKey = useSession((s) => s.deviceKey)
  const [selected, setSelected] = useState<TerminalUser | null>(null)
  const [pin, setPin] = useState('')
  const login = usePinLogin()

  const users = useQuery({
    queryKey: ['terminal-users', deviceKey],
    enabled: !!deviceKey,
    queryFn: async () => {
      try {
        const list = await api<TerminalUser[]>('/api/auth/terminal-users', { auth: false, query: { deviceKey } })
        await kvSet('terminal.users', list)
        return list
      } catch (e) {
        const cached = await kvGet<TerminalUser[]>('terminal.users')
        if (cached) return cached
        throw e
      }
    },
  })

  useEffect(() => {
    if (selected && pin.length >= 4 && pin.length <= 6 && !login.isPending && pin.length === 4) {
      // auto-submit at 4 digits for speed; users with longer PINs press Enter
      login.mutate({ username: selected.username, pin }, { onError: () => setPin('') })
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [pin])

  if (!deviceKey) return <Navigate to="/device-setup" replace />

  const press = (d: string) => setPin((p) => (p.length < 6 ? p + d : p))

  return (
    <AuthLayout title={selected ? selected.fullName : 'Who is working?'} subtitle={selected ? 'Enter your PIN' : 'Tap your name'} footer={<Link to="/login" className="underline">Sign in with password</Link>}>
      {!selected ? (
        <div className="grid grid-cols-2 gap-2 sm:grid-cols-3">
          {users.isLoading && <div className="col-span-full text-sm text-muted-foreground">Loading…</div>}
          {users.error && <div className="col-span-full"><ErrorBox error={users.error} /></div>}
          {users.data?.map((u) => (
            <button key={u.id} onClick={() => setSelected(u)} className="rounded-xl border bg-card p-4 text-left text-sm font-medium shadow-sm transition hover:border-accent hover:bg-secondary min-h-16">
              {u.fullName}
              <div className="text-xs font-normal text-muted-foreground">{u.username}</div>
            </button>
          ))}
          {users.data?.length === 0 && <div className="col-span-full text-sm text-muted-foreground">No users have PIN access on this terminal.</div>}
        </div>
      ) : (
        <div className="pos-mode space-y-4">
          <div className="flex justify-center gap-3 py-2">
            {Array.from({ length: 6 }).map((_, i) => (
              <div key={i} className={cn('h-4 w-4 rounded-full border-2', i < pin.length ? 'bg-accent border-accent' : 'border-muted-foreground/40', i >= 4 && pin.length < 5 && 'opacity-40')} />
            ))}
          </div>
          {login.error && <ErrorBox error={login.error} />}
          <div className="grid grid-cols-3 gap-2">
            {['1', '2', '3', '4', '5', '6', '7', '8', '9'].map((d) => (
              <Button key={d} variant="outline" size="xl" onClick={() => press(d)} disabled={login.isPending}>{d}</Button>
            ))}
            <Button variant="ghost" size="xl" onClick={() => { setSelected(null); setPin('') }}>Back</Button>
            <Button variant="outline" size="xl" onClick={() => press('0')} disabled={login.isPending}>0</Button>
            <Button variant="ghost" size="xl" onClick={() => setPin((p) => p.slice(0, -1))} aria-label="Delete"><Delete /></Button>
          </div>
          {pin.length > 4 && (
            <Button size="lg" className="w-full" loading={login.isPending} onClick={() => login.mutate({ username: selected.username, pin }, { onError: () => setPin('') })}>Sign in</Button>
          )}
        </div>
      )}
    </AuthLayout>
  )
}
