import { useEffect, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { Loader2, Monitor, RefreshCw, Server, Smartphone } from 'lucide-react'
import { AuthLayout } from './AuthLayout'
import { useDeviceSetup } from './useAuth'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { ErrorBox } from '@/components/ui/page'
import { api, apiBase } from '@/lib/api'
import { chooseServer, discoverServers, type FoundServer } from '@/lib/discovery'
import { isDesktopApp } from '@/lib/printer'
import { useSession } from '@/stores/session'

/** A request this device sent and is waiting on (kept across reloads, so closing the app while waiting loses nothing). */
interface Pending { id: string; code: string; key: string; base: string; name: string }
const PENDING = 'osampim.join'
type JoinState = 'pending' | 'approved' | 'declined' | 'expired'

const newKey = () => Array.from(crypto.getRandomValues(new Uint8Array(16)), (b) => b.toString(16).padStart(2, '0')).join('').toUpperCase()
const platform = () => (isDesktopApp() ? 'windows' : /android/i.test(navigator.userAgent) ? 'android' : /iphone|ipad/i.test(navigator.userAgent) ? 'ios' : 'web')
const loadPending = (): Pending | null => { try { return JSON.parse(localStorage.getItem(PENDING) ?? 'null') } catch { return null } }
const setBase = (base: string) => {
  if (base && (isDesktopApp() || base !== window.location.origin)) localStorage.setItem('osampim.apiBase', base)
  else localStorage.removeItem('osampim.apiBase')
}

/**
 * Sprint 5.4 — a till or phone joins by asking: it finds the server (the desktop app looks on the network by itself; a phone is already
 * on the server's page, usually from the QR code under Settings → Terminals), sends its name, shows a short code and waits for a manager
 * to approve it. The old way, typing a device key, stays under "I have a device key".
 */
export function DeviceSetupPage() {
  const navigate = useNavigate()
  const desktop = isDesktopApp()
  const setup = useDeviceSetup()
  const existing = useSession((s) => s.deviceKey)
  const [mode, setMode] = useState<'ask' | 'key'>('ask')
  const [servers, setServers] = useState<FoundServer[] | null>(null)
  const [searching, setSearching] = useState(false)
  const [server, setServer] = useState(apiBase() || (desktop ? '' : window.location.origin))
  const [manual, setManual] = useState(false)
  const [name, setName] = useState(desktop ? 'Till' : /android|iphone/i.test(navigator.userAgent) ? 'Phone' : 'Tablet')
  const [pending, setPending] = useState<Pending | null>(loadPending)
  const [status, setStatus] = useState<JoinState>('pending')
  const [error, setError] = useState<unknown>(null)
  const [busy, setBusy] = useState(false)
  const [key, setKey] = useState('')

  const search = async () => {
    setSearching(true); setError(null)
    try {
      const found = await discoverServers()
      setServers(found)
      if (found.length === 1 && !server) setServer(found[0].url)
      if (found.length === 0) setManual(true)
    } catch (e) { setError(e); setManual(true) } finally { setSearching(false) }
  }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { if (desktop && !pending) void search() }, [])

  // Waiting for a manager: ask every two seconds.
  useEffect(() => {
    if (!pending || status !== 'pending') return
    let stop = false
    const tick = async () => {
      try {
        const r = await api<{ status: JoinState; terminal?: string }>(`/api/terminals/join/${pending.id}/status`, { method: 'POST', auth: false, body: { deviceKey: pending.key } })
        if (stop) return
        if (r.status === 'approved') {
          setStatus('approved')
          setup.mutate(pending.key, { onSuccess: () => { localStorage.removeItem(PENDING); navigate('/pin', { replace: true }) } })
        } else if (r.status !== 'pending') { setStatus(r.status); localStorage.removeItem(PENDING) }
      } catch { /* the server may be restarting: keep asking */ }
    }
    void tick()
    const t = setInterval(tick, 2000)
    return () => { stop = true; clearInterval(t) }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [pending, status])

  const ask = async (e: React.FormEvent) => {
    e.preventDefault()
    const base = server.trim().replace(/\/$/, '')
    if (desktop && !base) { setError(new Error('Choose the server first.')); return }
    setBusy(true); setError(null)
    try {
      setBase(base)
      const found = servers?.find((s) => s.url === base)
      if (found) chooseServer(found)
      const k = newKey()
      const r = await api<{ id: string; code: string }>('/api/terminals/join', { method: 'POST', auth: false, body: { deviceName: name.trim(), platform: platform(), deviceKey: k } })
      const p = { id: r.id, code: r.code, key: k, base, name: name.trim() }
      localStorage.setItem(PENDING, JSON.stringify(p))
      setStatus('pending'); setPending(p)
    } catch (err) { setError(err) } finally { setBusy(false) }
  }

  const startOver = () => { localStorage.removeItem(PENDING); setPending(null); setStatus('pending') }

  if (pending) {
    return (
      <AuthLayout title={status === 'approved' ? 'Approved' : status === 'pending' ? 'Waiting for approval' : status === 'declined' ? 'Not approved' : 'Request expired'}
        subtitle={status === 'pending' ? 'Ask a manager to approve this device: the bell at the top of their screen, or Settings → Terminals.' : undefined}>
        <div className="space-y-5 text-center">
          {status === 'pending' && (
            <>
              <div className="text-sm text-muted-foreground">They will see this code next to <b className="text-foreground">{pending.name}</b>:</div>
              <div className="font-mono text-5xl font-extrabold tracking-[0.3em] text-primary">{pending.code}</div>
              <div className="flex items-center justify-center gap-2 text-sm text-muted-foreground"><Loader2 className="h-4 w-4 animate-spin" /> Waiting…</div>
            </>
          )}
          {status === 'approved' && (setup.error ? <ErrorBox error={setup.error} /> : <div className="flex items-center justify-center gap-2 text-sm"><Loader2 className="h-4 w-4 animate-spin" /> Getting this till ready…</div>)}
          {status === 'declined' && <p className="text-sm text-muted-foreground">A manager declined this device. Check with them, then ask again.</p>}
          {status === 'expired' && <p className="text-sm text-muted-foreground">Nobody answered within 30 minutes, or the server restarted. Ask again.</p>}
          {status !== 'approved' && <Button variant="outline" className="w-full" onClick={startOver}>{status === 'pending' ? 'Cancel' : 'Ask again'}</Button>}
        </div>
      </AuthLayout>
    )
  }

  if (mode === 'key') {
    return (
      <AuthLayout title="Set up with a device key" subtitle="Enter the key shown when the terminal was created under Settings → Terminals."
        footer={<button className="underline" onClick={() => setMode('ask')}>Ask to join instead</button>}>
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); setBase(server.trim().replace(/\/$/, '')); setup.mutate(key.trim(), { onSuccess: () => navigate('/pin', { replace: true }) }) }}>
          <Field label="Server address" hint="Desktop app: http://<server-ip>:5000"><Input value={server} onChange={(e) => setServer(e.target.value)} placeholder="http://192.168.1.10:5000" /></Field>
          <Field label="Device key"><Input autoFocus autoCapitalize="characters" className="font-mono tracking-widest" value={key} onChange={(e) => setKey(e.target.value)} required /></Field>
          {setup.error && <ErrorBox error={setup.error} />}
          <Button type="submit" size="lg" className="w-full" loading={setup.isPending}>Register device</Button>
        </form>
      </AuthLayout>
    )
  }

  return (
    <AuthLayout title="Connect this device" subtitle="Name it and ask to join. A manager approves it in one tap."
      footer={<span className="space-x-3"><button className="underline" onClick={() => setMode('key')}>I have a device key</button><Link to="/login" className="underline">Sign in without a terminal</Link></span>}>
      <form className="space-y-4" onSubmit={ask}>
        {desktop ? (
          <div className="space-y-2">
            <div className="flex items-center justify-between">
              <span className="text-sm font-semibold text-foreground/80">Server</span>
              <button type="button" className="flex items-center gap-1 text-xs font-semibold text-primary" onClick={search} disabled={searching}>
                <RefreshCw className={searching ? 'h-3.5 w-3.5 animate-spin' : 'h-3.5 w-3.5'} /> Look again
              </button>
            </div>
            {searching && !servers && <div className="flex items-center gap-2 rounded-lg border bg-field px-3 py-3 text-sm text-muted-foreground"><Loader2 className="h-4 w-4 animate-spin" /> Looking for the server on this network…</div>}
            {servers?.map((s) => (
              <button type="button" key={s.id + s.url} onClick={() => { setServer(s.url); setManual(false) }}
                className={`flex w-full items-center gap-3 rounded-lg border px-3 py-2.5 text-left ${server === s.url ? 'border-primary bg-primary/10' : 'bg-field hover:border-primary/50'}`}>
                <Server className="h-5 w-5 shrink-0 text-primary" />
                <span className="min-w-0 flex-1"><span className="block truncate text-sm font-semibold">{s.name}</span><span className="block truncate text-xs text-muted-foreground">{s.url} · version {s.version}</span></span>
              </button>
            ))}
            {servers && servers.length === 0 && <p className="text-xs text-muted-foreground">No server answered. Check that this PC is on the hotel network and the server PC is on, or type its address.</p>}
            {manual || (servers && servers.length === 0)
              ? <Input value={server} onChange={(e) => setServer(e.target.value)} placeholder="http://192.168.1.10:5000" aria-label="Server address" />
              : <button type="button" className="text-xs text-muted-foreground underline" onClick={() => setManual(true)}>Type the address instead</button>}
          </div>
        ) : (
          <div className="flex items-center gap-3 rounded-lg border bg-field px-3 py-2.5 text-sm">
            <Server className="h-5 w-5 text-primary" /><span className="truncate">{server}</span>
          </div>
        )}
        <Field label="Name this device" hint="As staff call it, e.g. Bar till or Front desk tablet">
          <div className="relative">
            {desktop ? <Monitor className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted-foreground" /> : <Smartphone className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-muted-foreground" />}
            <Input className="pl-9" value={name} onChange={(e) => setName(e.target.value)} required minLength={2} maxLength={60} />
          </div>
        </Field>
        {error ? <ErrorBox error={error} /> : null}
        <Button type="submit" size="lg" className="w-full" loading={busy}>Ask to join</Button>
        {existing && (
          <Button type="button" variant="ghost" className="w-full" onClick={() => useSession.getState().setDeviceKey(null)}>Remove this device's current registration</Button>
        )}
      </form>
    </AuthLayout>
  )
}
