import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Pencil, Trash2 } from 'lucide-react'
import { del, get, post, put } from '@/lib/api'
import type { Category } from './types'
import { useOutlets } from '@/features/reports/shared'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { SwitchField } from '@/components/ui/switch'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { useSession } from '@/stores/session'
import { cn } from '@/lib/utils'

export interface HappyHour { id: string; outletId?: string | null; name: string; days: number; startTime: string; endTime: string; discountPct: number; categoryIds: string[]; isActive: boolean; activeNow: boolean }
type Form = Omit<HappyHour, 'id' | 'activeNow'>

// Bit 0 = Sunday, matching .NET DayOfWeek.
const DAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']
const hhmm = (t: string) => t.slice(0, 5)
export const daysLabel = (mask: number) => (mask === 127 ? 'Every day' : mask === 62 ? 'Weekdays' : mask === 65 ? 'Weekends' : DAYS.filter((_, i) => mask & (1 << i)).join(', ') || 'Never')

/** Timed discounts (e.g. 50% off beers, Fri–Sat 17:00–19:00). Prices are applied when an item is rung up inside the window. */
export function HappyHoursPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('catalogue.prices.manage'))
  const q = useQuery({ queryKey: ['happy-hours'], queryFn: () => get<HappyHour[]>('/api/happy-hours') })
  const cats = useQuery({ queryKey: ['categories'], queryFn: () => get<Category[]>('/api/catalogue/categories', { includeInactive: true }) })
  const outlets = useOutlets()
  const [edit, setEdit] = useState<{ id?: string; form: Form } | null>(null)
  const save = useMutation({
    mutationFn: ({ id, form }: { id?: string; form: Form }) => {
      const body = { ...form, startTime: `${hhmm(form.startTime)}:00`, endTime: `${hhmm(form.endTime)}:00`, outletId: form.outletId || null }
      return id ? put(`/api/happy-hours/${id}`, body) : post('/api/happy-hours', body)
    },
    onSuccess: () => { toast.success('Happy hour saved'); qc.invalidateQueries({ queryKey: ['happy-hours'] }); setEdit(null) },
    onError: (e) => toast.error(e.message),
  })
  const remove = useMutation({
    mutationFn: (id: string) => del(`/api/happy-hours/${id}`),
    onSuccess: () => { toast.success('Happy hour deleted'); qc.invalidateQueries({ queryKey: ['happy-hours'] }) },
    onError: (e) => toast.error(e.message),
  })
  if (q.isLoading) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const catName = (id: string) => cats.data?.find((c) => c.id === id)?.name ?? '…'
  const outletName = (id?: string | null) => (id ? outlets.data?.find((o) => o.id === id)?.name ?? 'One outlet' : 'All outlets')
  const set = <K extends keyof Form>(k: K, v: Form[K]) => edit && setEdit({ ...edit, form: { ...edit.form, [k]: v } })
  const blank: Form = { outletId: null, name: '', days: 127, startTime: '17:00', endTime: '19:00', discountPct: 20, categoryIds: [], isActive: true }

  return (
    <>
      <PageHeader title="Happy hours" description="Timed discounts by category. A line is priced when it is rung up; a window like 22:00–02:00 runs past midnight." actions={can && <Button onClick={() => setEdit({ form: blank })}><Plus /> Happy hour</Button>} />
      <Table>
        <THead><TR><TH>Name</TH><TH>When</TH><TH>Discount</TH><TH>Applies to</TH><TH>Outlet</TH><TH>Status</TH><TH /></TR></THead>
        <TBody>
          {q.data?.map((h) => (
            <TR key={h.id}>
              <TD className="font-medium">{h.name}</TD>
              <TD>{daysLabel(h.days)} · {hhmm(h.startTime)}–{hhmm(h.endTime)}</TD>
              <TD>{h.discountPct}% off</TD>
              <TD className="max-w-xs truncate">{h.categoryIds.length ? h.categoryIds.map(catName).join(', ') : 'Everything'}</TD>
              <TD>{outletName(h.outletId)}</TD>
              <TD>{!h.isActive ? <Badge variant="secondary">Off</Badge> : h.activeNow ? <Badge variant="success">On now</Badge> : <Badge variant="outline">Scheduled</Badge>}</TD>
              <TD className="text-right whitespace-nowrap">
                {can && <>
                  <Button variant="ghost" size="sm" onClick={() => setEdit({ id: h.id, form: { outletId: h.outletId ?? null, name: h.name, days: h.days, startTime: hhmm(h.startTime), endTime: hhmm(h.endTime), discountPct: h.discountPct, categoryIds: h.categoryIds, isActive: h.isActive } })}><Pencil /></Button>
                  <Button variant="ghost" size="sm" onClick={() => { if (confirm(`Delete "${h.name}"?`)) remove.mutate(h.id) }}><Trash2 /></Button>
                </>}
              </TD>
            </TR>
          ))}
          {q.data?.length === 0 && <EmptyRow colSpan={7}>No happy hours yet.</EmptyRow>}
        </TBody>
      </Table>
      <Dialog open={!!edit} onOpenChange={(o) => !o && setEdit(null)}>
        {edit && (
          <DialogContent title={edit.id ? 'Edit happy hour' : 'New happy hour'}>
            <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); if (!edit.form.days) return toast.error('Pick at least one day'); save.mutate(edit) }}>
              <Field label="Name" hint="Shown on the bill line, e.g. “Beer o'clock”"><Input value={edit.form.name} onChange={(e) => set('name', e.target.value)} required maxLength={64} autoFocus /></Field>
              <Field label="Days">
                <div className="flex flex-wrap gap-1.5">
                  {DAYS.map((d, i) => {
                    const on = (edit.form.days & (1 << i)) !== 0
                    return <button type="button" key={d} onClick={() => set('days', edit.form.days ^ (1 << i))} className={cn('h-9 w-12 rounded-md border text-sm font-medium', on ? 'border-primary bg-primary text-primary-foreground' : 'bg-background')}>{d}</button>
                  })}
                </div>
              </Field>
              <div className="grid grid-cols-3 gap-3">
                <Field label="From"><Input type="time" value={edit.form.startTime} onChange={(e) => set('startTime', e.target.value)} required /></Field>
                <Field label="Until"><Input type="time" value={edit.form.endTime} onChange={(e) => set('endTime', e.target.value)} required /></Field>
                <Field label="Discount %"><Input type="number" min={1} max={100} step="0.5" value={edit.form.discountPct} onChange={(e) => set('discountPct', Number(e.target.value))} required /></Field>
              </div>
              <Field label="Categories" hint="None selected means everything on the menu">
                <div className="flex max-h-40 flex-wrap gap-1.5 overflow-y-auto">
                  {cats.data?.filter((c) => c.isActive).map((c) => {
                    const on = edit.form.categoryIds.includes(c.id)
                    return <button type="button" key={c.id} onClick={() => set('categoryIds', on ? edit.form.categoryIds.filter((x) => x !== c.id) : [...edit.form.categoryIds, c.id])} className={cn('rounded-full border px-3 py-1 text-sm', on ? 'border-primary bg-primary text-primary-foreground' : 'bg-background')}>{c.name}</button>
                  })}
                </div>
              </Field>
              {outlets.data && (
                <Field label="Outlet">
                  <Select value={edit.form.outletId ?? ''} onChange={(e) => set('outletId', e.target.value || null)}>
                    <option value="">All outlets</option>
                    {outlets.data.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}
                  </Select>
                </Field>
              )}
              <SwitchField label="Active" checked={edit.form.isActive} onCheckedChange={(v) => set('isActive', v)} />
              <DialogFooter><Button type="submit" loading={save.isPending}>Save</Button></DialogFooter>
            </form>
          </DialogContent>
        )}
      </Dialog>
    </>
  )
}
