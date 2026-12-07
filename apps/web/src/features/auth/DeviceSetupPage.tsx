import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { AuthLayout } from './AuthLayout'
import { useDeviceSetup } from './useAuth'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { ErrorBox } from '@/components/ui/page'
import { apiBase } from '@/lib/api'
import { useSession } from '@/stores/session'

export function DeviceSetupPage() {
  const navigate = useNavigate()
  const [key, setKey] = useState('')
  const isDesktopApp = !/^https?:\/\/(?!tauri)/.test(window.location.origin)
  const [server, setServer] = useState(apiBase() || (isDesktopApp ? 'http://localhost:5000' : window.location.origin))
  const setup = useDeviceSetup()
  const existing = useSession((s) => s.deviceKey)

  return (
    <AuthLayout title="Set up this device" subtitle="Enter the device key a manager created under Settings → Terminals." footer={<Link to="/login" className="underline">Skip — sign in without a terminal</Link>}>
      <form
        className="space-y-4"
        onSubmit={(e) => {
          e.preventDefault()
          const base = server.trim().replace(/\/$/, '')
          if (base && (isDesktopApp || base !== window.location.origin)) localStorage.setItem('osampim.apiBase', base)
          else localStorage.removeItem('osampim.apiBase')
          setup.mutate(key.trim(), { onSuccess: () => navigate('/pin', { replace: true }) })
        }}
      >
        <Field label="Server address" hint="Leave as is when the app is opened from the server itself. Desktop app: http://<server-ip>:5000">
          <Input value={server} onChange={(e) => setServer(e.target.value)} />
        </Field>
        <Field label="Device key">
          <Input autoFocus autoCapitalize="characters" className="font-mono tracking-widest" value={key} onChange={(e) => setKey(e.target.value)} required />
        </Field>
        {setup.error && <ErrorBox error={setup.error} />}
        {setup.data && (
          <div className="rounded-lg border border-success/40 bg-success/10 p-3 text-sm">
            Registered as <b>{setup.data.terminal.code} · {setup.data.terminal.name}</b> in {setup.data.outlet.name}, {setup.data.branch.name}.
          </div>
        )}
        <Button type="submit" size="lg" className="w-full" loading={setup.isPending}>Register device</Button>
        {existing && (
          <Button type="button" variant="ghost" className="w-full" onClick={() => { useSession.getState().setDeviceKey(null); setKey('') }}>
            Remove current registration
          </Button>
        )}
      </form>
    </AuthLayout>
  )
}
