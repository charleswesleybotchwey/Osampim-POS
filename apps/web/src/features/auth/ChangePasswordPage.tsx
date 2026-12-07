import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useMutation } from '@tanstack/react-query'
import { toast } from 'sonner'
import { AuthLayout } from './AuthLayout'
import { post } from '@/lib/api'
import { useSession } from '@/stores/session'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { ErrorBox } from '@/components/ui/page'

export function ChangePasswordPage() {
  const navigate = useNavigate()
  const { user, setUser } = useSession()
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [confirm, setConfirm] = useState('')
  const change = useMutation({
    mutationFn: () => post('/api/auth/change-password', { currentPassword: current, newPassword: next }),
    onSuccess: () => {
      if (user) setUser({ ...user, mustChangePassword: false })
      toast.success('Password changed')
      navigate('/', { replace: true })
    },
  })
  const mismatch = confirm.length > 0 && next !== confirm

  return (
    <AuthLayout title="Change password" subtitle={user?.mustChangePassword ? 'You must set a new password before continuing.' : undefined}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); if (!mismatch) change.mutate() }}>
        <Field label="Current password"><Input type="password" value={current} onChange={(e) => setCurrent(e.target.value)} required autoFocus /></Field>
        <Field label="New password" hint="At least 8 characters"><Input type="password" value={next} onChange={(e) => setNext(e.target.value)} minLength={8} required /></Field>
        <Field label="Confirm new password"><Input type="password" value={confirm} onChange={(e) => setConfirm(e.target.value)} required /></Field>
        {mismatch && <p className="text-sm text-destructive">Passwords do not match.</p>}
        {change.error && <ErrorBox error={change.error} />}
        <div className="flex gap-2">
          {!user?.mustChangePassword && <Button type="button" variant="outline" className="flex-1" onClick={() => navigate(-1)}>Cancel</Button>}
          <Button type="submit" className="flex-1" loading={change.isPending}>Save</Button>
        </div>
      </form>
    </AuthLayout>
  )
}
