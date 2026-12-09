import { useState } from 'react'
import { Link, Navigate } from 'react-router-dom'
import { AuthLayout } from './AuthLayout'
import { usePasswordLogin } from './useAuth'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { ErrorBox } from '@/components/ui/page'
import { useSession } from '@/stores/session'
import { useSetupStatus } from './SetupPage'

export function LoginPage() {
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const login = usePasswordLogin()
  const deviceKey = useSession((s) => s.deviceKey)
  const setup = useSetupStatus()

  if (setup.data?.needed) return <Navigate to="/setup" replace />
  return (
    <AuthLayout
      title="Sign in"
      subtitle={deviceKey ? 'This device is a registered terminal.' : 'Manager / back-office sign in'}
      footer={
        <>
          {deviceKey ? <Link to="/pin" className="underline">Use PIN instead</Link> : <Link to="/device-setup" className="underline">Set up this device as a terminal</Link>}
        </>
      }
    >
      <form
        className="space-y-4"
        onSubmit={(e) => { e.preventDefault(); login.mutate({ username, password }) }}
      >
        <Field label="Username">
          <Input autoFocus autoCapitalize="none" autoComplete="username" value={username} onChange={(e) => setUsername(e.target.value)} required />
        </Field>
        <Field label="Password">
          <Input type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} required />
        </Field>
        {login.error && <ErrorBox error={login.error} />}
        <Button type="submit" size="lg" className="w-full" loading={login.isPending}>Sign in</Button>
      </form>
    </AuthLayout>
  )
}
