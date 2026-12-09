import { useState } from 'react'
import { Navigate } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { AuthLayout } from './AuthLayout'
import { usePasswordLogin } from './useAuth'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { ErrorBox } from '@/components/ui/page'
import { api } from '@/lib/api'

export interface SetupStatus { needed: boolean; local: boolean }

export const useSetupStatus = () =>
  useQuery({ queryKey: ['setup-status'], queryFn: () => api<SetupStatus>('/api/setup', { auth: false }), staleTime: 30_000, retry: 1 })

/**
 * Sprint 5.4 — first run. A new server has no accounts and no default password: whoever opens it first names the business and makes the
 * owner account (on the server PC directly; from another device with the set-up code in setup-code.txt), then is signed straight in.
 */
export function SetupPage() {
  const status = useSetupStatus()
  const login = usePasswordLogin()
  const [f, setF] = useState({ businessName: '', propertyName: 'Main Property', fullName: '', username: '', password: '', confirm: '', pin: '', setupCode: '' })
  const [error, setError] = useState<unknown>(null)
  const [busy, setBusy] = useState(false)
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement>) => setF((x) => ({ ...x, [k]: e.target.value }))

  if (status.data && !status.data.needed) return <Navigate to="/login" replace />

  const mismatch = f.confirm.length > 0 && f.confirm !== f.password
  const submit = async (e: React.FormEvent) => {
    e.preventDefault()
    if (mismatch) return
    setBusy(true); setError(null)
    try {
      const body = { businessName: f.businessName, propertyName: f.propertyName || null, fullName: f.fullName, username: f.username.trim().toLowerCase(), password: f.password, pin: f.pin || null, setupCode: f.setupCode || null }
      await api('/api/setup', { method: 'POST', auth: false, body })
      login.mutate({ username: body.username, password: f.password })
    } catch (err) { setError(err) } finally { setBusy(false) }
  }

  return (
    <AuthLayout title="Set up Osampim" subtitle="Name the business and create the owner account. You can change everything later in Settings.">
      {status.isLoading ? <div className="py-8 text-center text-sm text-muted-foreground">Checking the server…</div> : (
        <form className="space-y-4" onSubmit={submit}>
          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="Business name"><Input autoFocus value={f.businessName} onChange={set('businessName')} placeholder="Akwaaba Lodge" required maxLength={120} /></Field>
            <Field label="Property" hint="This branch or site"><Input value={f.propertyName} onChange={set('propertyName')} maxLength={80} /></Field>
          </div>
          <Field label="Your name"><Input value={f.fullName} onChange={set('fullName')} autoComplete="name" required maxLength={100} /></Field>
          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="Username" hint="Letters and digits, no spaces"><Input value={f.username} onChange={set('username')} autoCapitalize="none" autoComplete="username" required maxLength={32} /></Field>
            <Field label="Till PIN" hint="4 to 6 digits, optional"><Input value={f.pin} onChange={set('pin')} inputMode="numeric" pattern="[0-9]{4,6}" maxLength={6} /></Field>
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="Password" hint="At least 8 characters, with a digit"><Input type="password" value={f.password} onChange={set('password')} autoComplete="new-password" required minLength={8} /></Field>
            <Field label="Password again" hint={mismatch ? 'The passwords are different.' : undefined}><Input type="password" value={f.confirm} onChange={set('confirm')} autoComplete="new-password" required aria-invalid={mismatch} /></Field>
          </div>
          {status.data && !status.data.local && (
            <Field label="Set-up code" hint="You are not on the server PC. Find the code in setup-code.txt in the server's folder.">
              <Input value={f.setupCode} onChange={set('setupCode')} autoCapitalize="characters" className="font-mono tracking-widest" required maxLength={12} />
            </Field>
          )}
          {(error || login.error) && <ErrorBox error={error ?? login.error} />}
          <Button type="submit" size="lg" className="w-full" loading={busy || login.isPending} disabled={mismatch}>Create the owner account</Button>
        </form>
      )}
    </AuthLayout>
  )
}
