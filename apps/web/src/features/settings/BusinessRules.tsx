import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { SlidersHorizontal } from 'lucide-react'
import { get, put } from '@/lib/api'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Card, CardContent, CardHeader, CardTitle, CardDescription } from '@/components/ui/card'
import { ErrorBox, Loading } from '@/components/ui/page'
import { useSession } from '@/stores/session'

interface SettingDto { branchId?: string | null; key: string; value: string; description?: string | null }
const GROUP: Record<string, string> = { pos: 'Point of sale', kitchen: 'Kitchen & bar', frontdesk: 'Front desk', inventory: 'Inventory', receipt: 'Receipts', crm: 'Guests and messages', payments: 'Payment gateway', gra: 'GRA E-VAT' }

/** Company-wide settings (the seeded keys and their descriptions). Branch overrides keep working from the API. */
export function BusinessRules() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('org.settings.manage'))
  const q = useQuery({ queryKey: ['settings'], queryFn: () => get<SettingDto[]>('/api/settings') })
  const [values, setValues] = useState<Record<string, string>>({})
  const rows = (q.data ?? []).filter((s) => !s.branchId)
  useEffect(() => { if (q.data) setValues(Object.fromEntries(q.data.filter((s) => !s.branchId).map((s) => [s.key, s.value]))) }, [q.data])
  const save = useMutation({
    mutationFn: () => put('/api/settings', { branchId: null, values: Object.fromEntries(rows.filter((r) => values[r.key] !== r.value).map((r) => [r.key, values[r.key]])) }),
    onSuccess: () => { toast.success('Settings saved'); qc.invalidateQueries({ queryKey: ['settings'] }); qc.invalidateQueries({ queryKey: ['pos-config'] }); qc.invalidateQueries({ queryKey: ['kitchen-config'] }) },
    onError: (e) => toast.error(e.message),
  })
  const dirty = rows.some((r) => values[r.key] !== undefined && values[r.key] !== r.value)
  const groups = Object.entries(rows.reduce<Record<string, SettingDto[]>>((a, s) => { const g = s.key.split('.')[0]; (a[g] ??= []).push(s); return a }, {}))

  return (
    <Card className="mb-6">
      <CardHeader className="flex-row items-start justify-between space-y-0">
        <div>
          <CardTitle className="flex items-center gap-2"><SlidersHorizontal className="h-4 w-4" /> Business rules</CardTitle>
          <CardDescription>Company-wide settings for selling, the kitchen, the front desk and stock.</CardDescription>
        </div>
        {can && <Button disabled={!dirty} loading={save.isPending} onClick={() => save.mutate()}>Save</Button>}
      </CardHeader>
      <CardContent>
        {q.isLoading && <Loading />}
        {q.error && <ErrorBox error={q.error} />}
        <div className="space-y-5">
          {groups.map(([g, list]) => (
            <section key={g}>
              <h3 className="mb-2 text-xs font-semibold uppercase tracking-wide text-muted-foreground">{GROUP[g] ?? g}</h3>
              <div className="divide-y rounded-lg border">
                {list.map((s) => {
                  const v = values[s.key] ?? s.value
                  const bool = s.value === 'true' || s.value === 'false'
                  return (
                    <div key={s.key} className="flex flex-col gap-2 px-3 py-2 sm:flex-row sm:items-center sm:justify-between">
                      <div className="min-w-0">
                        <div className="font-mono text-xs">{s.key}</div>
                        {s.description && <div className="text-sm text-muted-foreground">{s.description}</div>}
                      </div>
                      {bool
                        ? <Select className="w-full sm:w-28" disabled={!can} value={v} onChange={(e) => setValues({ ...values, [s.key]: e.target.value })}><option value="true">Yes</option><option value="false">No</option></Select>
                        : <Input className="w-full sm:w-56" disabled={!can} value={v} onChange={(e) => setValues({ ...values, [s.key]: e.target.value })} />}
                    </div>
                  )
                })}
              </div>
            </section>
          ))}
        </div>
      </CardContent>
    </Card>
  )
}
