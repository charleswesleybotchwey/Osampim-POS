import { useQuery } from '@tanstack/react-query'
import { toast } from 'sonner'
import { CheckCircle2, Copy, Globe, RefreshCw } from 'lucide-react'
import { get } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'

interface Tailscale { installed: boolean; signedIn: boolean; on: boolean; address?: string | null; network?: string | null }
interface RemoteAccess { kind: 'online' | 'onsite'; address?: string | null; local: string[]; tailscale?: Tailscale | null }

function Address({ url, note }: { url: string; note: string }) {
  const copy = () => navigator.clipboard?.writeText(url).then(() => toast.success('Address copied'), () => toast.error('Could not copy. Select the address and copy it.'))
  return (
    <div className="flex flex-wrap items-center gap-x-3 gap-y-1 rounded-md border border-border px-3 py-2">
      <code className="break-all text-sm font-semibold">{url}</code>
      <span className="text-xs text-muted-foreground">{note}</span>
      <Button type="button" size="sm" variant="ghost" className="ml-auto" onClick={copy}><Copy /> Copy</Button>
    </div>
  )
}

/** Where this server can be opened from: the property's network, privately from outside with Tailscale, or anywhere when it is an online server. */
export function RemoteAccessCard() {
  const q = useQuery({ queryKey: ['remote-access'], queryFn: () => get<RemoteAccess>('/api/system/remote-access') })
  const d = q.data
  if (!d) return null
  const ts = d.tailscale
  return (
    <Card className="mb-6">
      <CardHeader className="flex-row items-start justify-between space-y-0">
        <div>
          <CardTitle className="flex items-center gap-2"><Globe className="h-4 w-4" /> Opening Osampim from outside
            {d.kind === 'online' ? <Badge variant="success">Online server</Badge> : ts?.on ? <Badge variant="success">Remote access on</Badge> : <Badge variant="secondary">This network only</Badge>}
          </CardTitle>
          <CardDescription>
            {d.kind === 'online'
              ? 'This is an online server: staff and owners open the same address from anywhere, on any network.'
              : 'This server is a PC at the property. Tills and phones on the same network reach it directly; Tailscale adds private access from anywhere.'}
          </CardDescription>
        </div>
        <Button variant="outline" size="sm" onClick={() => q.refetch()} disabled={q.isFetching}><RefreshCw className={q.isFetching ? 'animate-spin' : ''} /> Check again</Button>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {d.kind === 'online' && d.address && (
          <>
            <Address url={d.address} note="Open this on any phone, tablet or PC" />
            <p className="text-muted-foreground">The desktop till app asks for this address the first time it starts. Each device still has to be approved under Settings, Terminals. Tills keep selling for a while if the internet drops and send their sales when it returns.</p>
          </>
        )}
        {d.kind === 'onsite' && (
          <>
            {d.local.map((u) => <Address key={u} url={u} note="On the property's network" />)}
            {ts?.on && ts.address && (
              <>
                <Address url={ts.address} note="From anywhere, on devices signed in to your Tailscale" />
                <p className="flex items-start gap-2 text-muted-foreground"><CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-emerald-600" />
                  <span>Remote access is on{ts.network ? ` for ${ts.network}` : ''}. To give someone access, install Tailscale on their phone or laptop and sign in with the same account, or invite them from the Tailscale admin page. Nothing is open to the public internet.</span></p>
              </>
            )}
            {ts && !ts.on && (
              <div className="rounded-md bg-muted/50 p-3">
                <p className="font-semibold">Turn on private remote access (free, with Tailscale)</p>
                <ol className="mt-1.5 list-decimal space-y-1 pl-5 text-muted-foreground">
                  <li className={ts.installed ? 'line-through' : ''}>On the server PC, install Tailscale from tailscale.com/download.</li>
                  <li className={ts.signedIn ? 'line-through' : ''}>Open Tailscale on the server PC and sign in with the owner's account.</li>
                  <li>On the server PC open the Start menu, Osampim, <span className="font-semibold text-foreground">Turn on remote access</span>. It shows the address when it is done.</li>
                  <li>Install Tailscale on each phone or laptop that needs access and sign in with the same account.</li>
                </ol>
                <p className="mt-2 text-xs text-muted-foreground">Step 3 has to be done at the server PC itself; it cannot be switched on from this page.</p>
              </div>
            )}
          </>
        )}
      </CardContent>
    </Card>
  )
}
