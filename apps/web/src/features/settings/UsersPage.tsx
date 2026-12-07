import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Pencil, KeyRound, Hash, Search } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import type { Branch, Outlet, Paged, Role, User } from './types'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { SwitchField } from '@/components/ui/switch'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { useSession } from '@/stores/session'
import { formatDateTime } from '@/lib/utils'

type Form = { username: string; fullName: string; password: string; pin: string; email: string; phone: string; isActive: boolean; branchId: string; allowedOutletIds: string[]; roles: string[]; mustChangePassword: boolean }

export function UsersPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('identity.users.manage'))
  const [search, setSearch] = useState('')
  const [includeInactive, setIncludeInactive] = useState(false)
  const users = useQuery({ queryKey: ['users', search, includeInactive], queryFn: () => get<Paged<User>>('/api/users', { search, includeInactive, pageSize: 200 }) })
  const roles = useQuery({ queryKey: ['roles'], queryFn: () => get<Role[]>('/api/roles') })
  const branches = useQuery({ queryKey: ['branches'], queryFn: () => get<Branch[]>('/api/branches') })
  const outlets = useQuery({ queryKey: ['outlets'], queryFn: () => get<Outlet[]>('/api/outlets') })
  const [edit, setEdit] = useState<{ id?: string; form: Form } | null>(null)
  const [secret, setSecret] = useState<{ user: User; kind: 'password' | 'pin'; value: string } | null>(null)

  const invalidate = () => qc.invalidateQueries({ queryKey: ['users'] })
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: Form }) => {
      const body = { ...form, branchId: form.branchId || null, pin: form.pin || null, email: form.email || null, phone: form.phone || null }
      return id ? put(`/api/users/${id}`, body) : post('/api/users', body)
    },
    onSuccess: () => { toast.success('User saved'); invalidate(); setEdit(null) },
    onError: (e) => toast.error(e.message),
  })
  const setSecretMut = useMutation({
    mutationFn: ({ user, kind, value }: NonNullable<typeof secret>) =>
      kind === 'password' ? post(`/api/users/${user.id}/password`, { newPassword: value, mustChangePassword: true }) : post(`/api/users/${user.id}/pin`, { pin: value || null }),
    onSuccess: () => { toast.success('Saved'); invalidate(); setSecret(null) },
    onError: (e) => toast.error(e.message),
  })

  if (users.isLoading || roles.isLoading) return <Loading />
  if (users.error) return <ErrorBox error={users.error} />

  const blank: Form = { username: '', fullName: '', password: '', pin: '', email: '', phone: '', isActive: true, branchId: branches.data?.find((b) => b.isDefault)?.id ?? '', allowedOutletIds: [], roles: [], mustChangePassword: true }

  return (
    <>
      <PageHeader title="Users" description="Staff accounts. PINs are for quick sign-in on POS terminals." actions={can && <Button onClick={() => setEdit({ form: blank })}><Plus /> User</Button>} />
      <div className="mb-4 flex flex-wrap items-center gap-3">
        <div className="relative w-full sm:w-72">
          <Search className="absolute left-3 top-3 h-4 w-4 text-muted-foreground" />
          <Input className="pl-9" placeholder="Search name or username" value={search} onChange={(e) => setSearch(e.target.value)} />
        </div>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={includeInactive} onChange={(e) => setIncludeInactive(e.target.checked)} /> Show inactive</label>
      </div>
      <Table>
        <THead><TR><TH>Name</TH><TH>Username</TH><TH>Roles</TH><TH>PIN</TH><TH>Last login</TH><TH>Status</TH><TH /></TR></THead>
        <TBody>
          {users.data?.items.map((u) => (
            <TR key={u.id}>
              <TD className="font-medium">{u.fullName}</TD>
              <TD className="font-mono text-xs">{u.username}</TD>
              <TD className="space-x-1">{u.roles.map((r) => <Badge key={r} variant="secondary">{r}</Badge>)}</TD>
              <TD>{u.hasPin ? 'Set' : '—'}</TD>
              <TD className="text-muted-foreground">{formatDateTime(u.lastLoginAt)}</TD>
              <TD>{u.isActive ? <Badge variant="success">Active</Badge> : <Badge variant="destructive">Inactive</Badge>}</TD>
              <TD className="text-right whitespace-nowrap">
                {can && (
                  <>
                    <Button variant="ghost" size="sm" title="Reset password" onClick={() => setSecret({ user: u, kind: 'password', value: '' })}><KeyRound /></Button>
                    <Button variant="ghost" size="sm" title="Set PIN" onClick={() => setSecret({ user: u, kind: 'pin', value: '' })}><Hash /></Button>
                    <Button variant="ghost" size="sm" onClick={() => setEdit({ id: u.id, form: { ...blank, username: u.username, fullName: u.fullName, email: u.email ?? '', phone: u.phone ?? '', isActive: u.isActive, branchId: u.branchId ?? '', allowedOutletIds: u.allowedOutletIds, roles: u.roles } })}><Pencil /></Button>
                  </>
                )}
              </TD>
            </TR>
          ))}
          {users.data?.items.length === 0 && <EmptyRow colSpan={7}>No users found.</EmptyRow>}
        </TBody>
      </Table>

      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit user' : 'New user'} className="max-w-xl">
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <div className="grid gap-3 sm:grid-cols-2">
                <Field label="Full name"><Input value={edit.form.fullName} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, fullName: e.target.value } })} required /></Field>
                <Field label="Username"><Input value={edit.form.username} disabled={!!edit.id} autoCapitalize="none" onChange={(e) => setEdit({ ...edit, form: { ...edit.form, username: e.target.value.toLowerCase() } })} required minLength={3} /></Field>
                {!edit.id && (
                  <>
                    <Field label="Password" hint="Min 8 characters; user must change it at first login"><Input type="password" value={edit.form.password} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, password: e.target.value } })} required minLength={8} /></Field>
                    <Field label="PIN (optional)" hint="4–6 digits for POS sign-in"><Input inputMode="numeric" pattern="[0-9]{4,6}" value={edit.form.pin} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, pin: e.target.value.replace(/\D/g, '') } })} /></Field>
                  </>
                )}
                <Field label="Email"><Input type="email" value={edit.form.email} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, email: e.target.value } })} /></Field>
                <Field label="Phone"><Input value={edit.form.phone} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, phone: e.target.value } })} /></Field>
                <Field label="Branch" hint="Empty = all branches (HQ)">
                  <Select value={edit.form.branchId} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, branchId: e.target.value, allowedOutletIds: [] } })}>
                    <option value="">All branches</option>
                    {branches.data?.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}
                  </Select>
                </Field>
              </div>
              <Field label="Roles">
                <div className="grid grid-cols-2 gap-1 rounded-lg border p-2 sm:grid-cols-3">
                  {roles.data?.map((r) => (
                    <label key={r.id} className="flex items-center gap-2 rounded px-2 py-1 text-sm hover:bg-secondary">
                      <input type="checkbox" checked={edit.form.roles.includes(r.name)} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, roles: e.target.checked ? [...edit.form.roles, r.name] : edit.form.roles.filter((x) => x !== r.name) } })} />
                      {r.name}
                    </label>
                  ))}
                </div>
              </Field>
              {edit.form.branchId && (
                <Field label="Allowed outlets" hint="None selected = all outlets in the branch">
                  <div className="grid grid-cols-2 gap-1 rounded-lg border p-2 sm:grid-cols-3">
                    {outlets.data?.filter((o) => o.branchId === edit.form.branchId).map((o) => (
                      <label key={o.id} className="flex items-center gap-2 rounded px-2 py-1 text-sm hover:bg-secondary">
                        <input type="checkbox" checked={edit.form.allowedOutletIds.includes(o.id)} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, allowedOutletIds: e.target.checked ? [...edit.form.allowedOutletIds, o.id] : edit.form.allowedOutletIds.filter((x) => x !== o.id) } })} />
                        {o.name}
                      </label>
                    ))}
                  </div>
                </Field>
              )}
              <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => setEdit({ ...edit, form: { ...edit.form, isActive: v } })} />
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>

      <Dialog open={!!secret} onOpenChange={(o) => !o && setSecret(null)}>
        {secret && (
          <DialogContent title={secret.kind === 'password' ? `Reset password — ${secret.user.fullName}` : `Set PIN — ${secret.user.fullName}`}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); setSecretMut.mutate(secret) }}>
              {secret.kind === 'password' ? (
                <Field label="New password" hint="The user will be asked to change it at next login"><Input type="password" minLength={8} required value={secret.value} onChange={(e) => setSecret({ ...secret, value: e.target.value })} autoFocus /></Field>
              ) : (
                <Field label="PIN" hint="4–6 digits. Leave empty to remove PIN access."><Input inputMode="numeric" value={secret.value} onChange={(e) => setSecret({ ...secret, value: e.target.value.replace(/\D/g, '').slice(0, 6) })} autoFocus /></Field>
              )}
              <DialogFooter><Button type="submit" loading={setSecretMut.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}
