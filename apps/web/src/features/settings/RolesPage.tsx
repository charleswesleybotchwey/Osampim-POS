import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Pencil, Trash2 } from 'lucide-react'
import { del, get, post, put } from '@/lib/api'
import type { Role } from './types'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Card, CardContent, CardHeader, CardTitle, CardDescription } from '@/components/ui/card'
import { useSession } from '@/stores/session'

type Form = { name: string; description: string; permissions: string[] }

export function RolesPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('identity.roles.manage'))
  const roles = useQuery({ queryKey: ['roles'], queryFn: () => get<Role[]>('/api/roles') })
  const permissions = useQuery({ queryKey: ['permissions'], queryFn: () => get<string[]>('/api/roles/permissions') })
  const [edit, setEdit] = useState<{ id?: string; isSystem?: boolean; form: Form } | null>(null)

  const groups = useMemo(() => {
    const g: Record<string, string[]> = {}
    for (const p of permissions.data ?? []) (g[p.split('.')[0]] ??= []).push(p)
    return g
  }, [permissions.data])

  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: Form }) => (id ? put(`/api/roles/${id}`, form) : post('/api/roles', form)),
    onSuccess: () => { toast.success('Role saved'); qc.invalidateQueries({ queryKey: ['roles'] }); setEdit(null) },
    onError: (e) => toast.error(e.message),
  })
  const remove = useMutation({
    mutationFn: (id: string) => del(`/api/roles/${id}`),
    onSuccess: () => { toast.success('Role deleted'); qc.invalidateQueries({ queryKey: ['roles'] }) },
    onError: (e) => toast.error(e.message),
  })

  if (roles.isLoading || permissions.isLoading) return <Loading />
  if (roles.error) return <ErrorBox error={roles.error} />

  return (
    <>
      <PageHeader title="Roles & permissions" description="Built-in roles can be edited but not deleted." actions={can && <Button onClick={() => setEdit({ form: { name: '', description: '', permissions: [] } })}><Plus /> Role</Button>} />
      <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
        {roles.data?.map((r) => (
          <Card key={r.id}>
            <CardHeader className="pb-3">
              <div className="flex items-start justify-between gap-2">
                <div>
                  <CardTitle className="flex items-center gap-2">{r.name} {r.isSystem && <Badge variant="secondary">Built-in</Badge>}</CardTitle>
                  <CardDescription className="mt-1">{r.description}</CardDescription>
                </div>
                {can && (
                  <div className="flex shrink-0">
                    <Button variant="ghost" size="sm" onClick={() => setEdit({ id: r.id, isSystem: r.isSystem, form: { name: r.name, description: r.description ?? '', permissions: r.permissions } })}><Pencil /></Button>
                    {!r.isSystem && <Button variant="ghost" size="sm" onClick={() => { if (confirm(`Delete role "${r.name}"?`)) remove.mutate(r.id) }}><Trash2 /></Button>}
                  </div>
                )}
              </div>
            </CardHeader>
            <CardContent className="text-sm text-muted-foreground">
              {r.permissions.includes('*') ? 'All permissions' : `${r.permissions.length} permissions`} · {r.userCount} user{r.userCount === 1 ? '' : 's'}
            </CardContent>
          </Card>
        ))}
      </div>

      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit role' : 'New role'} className="max-w-2xl">
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate(edit) }}>
              <div className="grid gap-3 sm:grid-cols-2">
                <Field label="Name"><Input value={edit.form.name} disabled={edit.isSystem} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, name: e.target.value } })} required /></Field>
                <Field label="Description"><Input value={edit.form.description} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, description: e.target.value } })} /></Field>
              </div>
              {edit.form.permissions.includes('*') ? (
                <div className="rounded-lg border bg-muted p-3 text-sm">This role has every permission.</div>
              ) : (
                <div className="max-h-[50dvh] space-y-3 overflow-y-auto rounded-lg border p-3">
                  {Object.entries(groups).map(([group, perms]) => {
                    const all = perms.every((p) => edit.form.permissions.includes(p))
                    return (
                      <div key={group}>
                        <label className="flex items-center gap-2 text-sm font-semibold capitalize">
                          <input type="checkbox" checked={all} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, permissions: e.target.checked ? Array.from(new Set([...edit.form.permissions, ...perms])) : edit.form.permissions.filter((p) => !perms.includes(p)) } })} />
                          {group}
                        </label>
                        <div className="mt-1 grid grid-cols-1 gap-1 pl-5 sm:grid-cols-2">
                          {perms.map((p) => (
                            <label key={p} className="flex items-center gap-2 text-sm">
                              <input type="checkbox" checked={edit.form.permissions.includes(p)} onChange={(e) => setEdit({ ...edit, form: { ...edit.form, permissions: e.target.checked ? [...edit.form.permissions, p] : edit.form.permissions.filter((x) => x !== p) } })} />
                              <span className="font-mono text-xs">{p.slice(group.length + 1)}</span>
                            </label>
                          ))}
                        </div>
                      </div>
                    )
                  })}
                </div>
              )}
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}
