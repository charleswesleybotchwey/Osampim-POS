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

/** Settings that take one of a few words: shown as a drop-down (value, label). */
const CHOICES: Record<string, [string, string][]> = {
  'crm.messaging.mode': [['live', 'Live: send messages'], ['simulate', 'Simulate: mark sent, send nothing'], ['off', 'Off: hold in the queue']],
  'gra.evat.mode': [['off', 'Off'], ['simulate', 'Simulate (training stamp)'], ['staging', 'GRA test server'], ['live', 'Live']],
  'procurement.budget_control': [['warn', 'Warn'], ['block', 'Block (refuse to go over)'], ['off', 'Off']],
  'receipt.paper_width_mm': [['58', '58 mm'], ['80', '80 mm']],
}
const DAYS: [string, string][] = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'].map((d) => [d, d])
/** Settings that are a list of some of a few words: shown as tick boxes, saved comma-separated in this order. */
const MULTI: Record<string, [string, string][]> = {
  'frontdesk.weekend_days': DAYS,
  'hr.work_days': DAYS,
  'crm.loyalty.channels': [['Stay', 'Room stays'], ['Pos', 'Outlet bills'], ['Event', 'Events']],
}
const TIMES = new Set(['frontdesk.checkin_time', 'frontdesk.checkout_time'])
const isNumber = (v: string) => v.trim() !== '' && /^-?\d+(\.\d+)?$/.test(v.trim())

function Editor({ s, value, disabled, onChange }: { s: SettingDto; value: string; disabled: boolean; onChange: (v: string) => void }) {
  const choices = CHOICES[s.key]
  if (choices) {
    const known = choices.some(([v]) => v === value)
    return (
      <Select className="w-full sm:w-56" disabled={disabled} value={value} onChange={(e) => onChange(e.target.value)}>
        {!known && <option value={value}>{value || '(not set)'}</option>}
        {choices.map(([v, label]) => <option key={v} value={v}>{label}</option>)}
      </Select>
    )
  }
  const multi = MULTI[s.key]
  if (multi) {
    const picked = new Set(value.split(',').map((x) => x.trim()).filter(Boolean))
    const toggle = (v: string) => {
      const next = new Set(picked)
      if (next.has(v)) next.delete(v); else next.add(v)
      onChange(multi.map(([o]) => o).filter((o) => next.has(o)).join(','))
    }
    return (
      <div className="flex flex-wrap gap-1.5 sm:justify-end">
        {multi.map(([v, label]) => (
          <label key={v} className={`flex cursor-pointer items-center gap-1.5 rounded-md border px-2 py-1 text-sm ${picked.has(v) ? 'border-primary bg-primary/10' : ''} ${disabled ? 'cursor-not-allowed opacity-60' : ''}`}>
            <input type="checkbox" className="h-3.5 w-3.5" disabled={disabled} checked={picked.has(v)} onChange={() => toggle(v)} />{label}
          </label>
        ))}
      </div>
    )
  }
  if (TIMES.has(s.key)) return <Input type="time" className="w-full sm:w-36" disabled={disabled} value={value} onChange={(e) => onChange(e.target.value)} />
  if (isNumber(s.value)) return <Input inputMode="decimal" className="w-full sm:w-36 text-right" disabled={disabled} value={value} onChange={(e) => onChange(e.target.value)} />
  return <Input className="w-full sm:w-56" disabled={disabled} value={value} onChange={(e) => onChange(e.target.value)} />
}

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
                  const bool = ['true', 'false'].includes(s.value.trim().toLowerCase())
                  return (
                    <div key={s.key} className="flex flex-col gap-2 px-3 py-2 sm:flex-row sm:items-center sm:justify-between">
                      <div className="min-w-0">
                        <div className="font-mono text-xs">{s.key}</div>
                        {s.description && <div className="text-sm text-muted-foreground">{s.description}</div>}
                      </div>
                      {bool
                        ? <Select className="w-full sm:w-28" disabled={!can} value={v.trim().toLowerCase()} onChange={(e) => setValues({ ...values, [s.key]: e.target.value })}><option value="true">Yes</option><option value="false">No</option></Select>
                        : <Editor s={s} value={v} disabled={!can} onChange={(nv) => setValues({ ...values, [s.key]: nv })} />}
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
