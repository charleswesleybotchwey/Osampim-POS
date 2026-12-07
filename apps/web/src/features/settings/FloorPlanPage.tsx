import { useEffect, useMemo, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Plus, Save, Trash2, Copy } from 'lucide-react'
import { get, put } from '@/lib/api'
import { cn, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { PLAN_H, PLAN_W, useWaiters } from '@/features/pos/tables'
import type { Area, DiningTable, FloorPlan, TableShape } from '@/features/pos/types'
import type { Outlet } from './types'

const SNAP = 10
const snap = (n: number) => Math.round(n / SNAP) * SNAP

/** Draw each outlet's floor: areas, and tables dragged into place. Saved as a whole; tables with open bills cannot be removed. */
export function FloorPlanPage() {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const canEdit = has('sales.tables.layout')
  const outlets = useQuery({ queryKey: ['outlets'], queryFn: () => get<Outlet[]>('/api/outlets') })
  const eligible = (outlets.data ?? []).filter((o) => o.isActive && o.trackTables)
  const [outletId, setOutletId] = useState('')
  useEffect(() => { if (!outletId && eligible[0]) setOutletId(eligible[0].id) }, [eligible, outletId])
  const plan = useQuery({ queryKey: ['floor-plan', outletId], enabled: !!outletId, queryFn: () => get<FloorPlan>('/api/tables/plan', { outletId }) })
  const waiters = useWaiters(outletId || null)
  const [areas, setAreas] = useState<Area[]>([])
  const [tables, setTables] = useState<DiningTable[]>([])
  const [area, setArea] = useState('')
  const [sel, setSel] = useState<string | null>(null)
  const [dirty, setDirty] = useState(false)
  useEffect(() => {
    if (!plan.data) return
    setAreas(plan.data.areas); setTables(plan.data.tables); setDirty(false); setSel(null)
    setArea((a) => (plan.data!.areas.some((x) => x.id === a) ? a : plan.data!.areas[0]?.id ?? ''))
  }, [plan.data])

  const canvas = useRef<HTMLDivElement>(null)
  const drag = useRef<{ id: string; dx: number; dy: number; scale: number } | null>(null)
  const selected = tables.find((t) => t.id === sel) ?? null
  const visible = useMemo(() => tables.filter((t) => t.areaId === area), [tables, area])
  const patch = (id: string, p: Partial<DiningTable>) => { setTables((ts) => ts.map((t) => (t.id === id ? { ...t, ...p } : t))); setDirty(true) }

  const onDown = (e: React.PointerEvent, t: DiningTable) => {
    if (!canEdit || !canvas.current) return
    const rect = canvas.current.getBoundingClientRect(); const scale = PLAN_W / rect.width
    drag.current = { id: t.id, dx: (e.clientX - rect.left) * scale - t.x, dy: (e.clientY - rect.top) * scale - t.y, scale }
    ;(e.target as HTMLElement).setPointerCapture(e.pointerId); setSel(t.id)
  }
  const onMove = (e: React.PointerEvent) => {
    const d = drag.current; if (!d || !canvas.current) return
    const rect = canvas.current.getBoundingClientRect()
    const t = tables.find((x) => x.id === d.id)!
    patch(d.id, { x: Math.min(PLAN_W - t.width, Math.max(0, snap((e.clientX - rect.left) * d.scale - d.dx))), y: Math.min(PLAN_H - t.height, Math.max(0, snap((e.clientY - rect.top) * d.scale - d.dy))) })
  }
  const onUp = () => { drag.current = null }

  const nextName = () => {
    const nums = tables.map((t) => Number(t.name.replace(/\D/g, ''))).filter((n) => !Number.isNaN(n))
    const prefix = tables[0]?.name.replace(/\d+$/, '') || 'T'
    return `${prefix}${(nums.length ? Math.max(...nums) : 0) + 1}`
  }
  const addTable = (shape: TableShape = 'Square', from?: DiningTable) => {
    if (!area) return toast.error('Add an area first')
    const t: DiningTable = { id: uuid(), outletId, areaId: area, name: nextName(), seats: from?.seats ?? 4, shape: from?.shape ?? shape, x: Math.min(PLAN_W - 100, (from?.x ?? 20) + (from ? 30 : 0)), y: Math.min(PLAN_H - 100, (from?.y ?? 20) + (from ? 30 : 0)),
      width: from?.width ?? (shape === 'Rectangle' ? 180 : 100), height: from?.height ?? (shape === 'Rectangle' ? 90 : 100), needsClearing: false, isActive: true }
    setTables((ts) => [...ts, t]); setSel(t.id); setDirty(true)
  }
  const addArea = () => {
    const name = prompt('Name of the area (e.g. Terrace, VIP lounge)')?.trim(); if (!name) return
    const a: Area = { id: uuid(), outletId, name, sortOrder: areas.length + 1, isActive: true }
    setAreas([...areas, a]); setArea(a.id); setDirty(true)
  }
  const renameArea = () => { const a = areas.find((x) => x.id === area); const name = a && prompt('Rename area', a.name)?.trim(); if (a && name) { setAreas(areas.map((x) => (x.id === a.id ? { ...x, name } : x))); setDirty(true) } }
  const removeArea = () => {
    if (tables.some((t) => t.areaId === area)) return toast.error('Move or remove the tables in this area first')
    setAreas(areas.filter((a) => a.id !== area)); setArea(areas.find((a) => a.id !== area)?.id ?? ''); setDirty(true)
  }

  const save = useMutation({
    mutationFn: () => put<FloorPlan>(`/api/tables/plan?outletId=${outletId}`, {
      areas: areas.map((a, i) => ({ id: a.id, name: a.name, sortOrder: i + 1 })),
      tables: tables.map((t) => ({ id: t.id, areaId: t.areaId, name: t.name, seats: t.seats, shape: t.shape, x: t.x, y: t.y, width: t.width, height: t.height })),
    }),
    onSuccess: (p) => { qc.setQueryData(['floor-plan', outletId], p); qc.invalidateQueries({ queryKey: ['table-board'] }); toast.success('Floor plan saved') },
  })
  const assign = useMutation({
    mutationFn: ({ ids, waiterId }: { ids: string[]; waiterId: string | null }) => put('/api/tables/waiters', { tableIds: ids, waiterId }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['floor-plan', outletId] }); toast.success('Section updated') }, onError: (e) => toast.error(e.message),
  })

  return (
    <>
      <PageHeader title="Floor plans" description="Areas and tables for each restaurant or bar outlet. Drag tables into place; waiters see the same plan on the POS with live status."
        actions={canEdit && <Button disabled={!dirty} loading={save.isPending} onClick={() => save.mutate()}><Save /> Save plan</Button>} />
      {outlets.isLoading && <Loading />}
      {outlets.data && eligible.length === 0 && <div className="rounded-lg border p-4 text-sm text-muted-foreground">No outlet keeps tables. Switch on “Track tables” for a restaurant or bar under Branches & outlets.</div>}
      {eligible.length > 0 && (
        <div className="space-y-3">
          <div className="flex flex-wrap items-center gap-2">
            <Select className="h-9 w-56" value={outletId} onChange={(e) => { if (!dirty || confirm('Discard unsaved changes?')) setOutletId(e.target.value) }}>{eligible.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}</Select>
            <div className="flex flex-wrap gap-1">{areas.map((a) => <Button key={a.id} size="sm" variant={area === a.id ? 'default' : 'secondary'} onClick={() => { setArea(a.id); setSel(null) }}>{a.name}</Button>)}</div>
            {canEdit && <><Button size="sm" variant="outline" onClick={addArea}><Plus /> Area</Button>{area && <Button size="sm" variant="ghost" onClick={renameArea}>Rename</Button>}{area && <Button size="sm" variant="ghost" onClick={removeArea}>Remove area</Button>}</>}
          </div>
          {plan.error && <ErrorBox error={plan.error} />}
          {save.error && <ErrorBox error={save.error} />}
          <div className="grid gap-4 lg:grid-cols-[1fr_280px]">
            <div className="min-w-0">
              <div ref={canvas} className="relative w-full touch-none select-none overflow-hidden rounded-xl border bg-[radial-gradient(hsl(var(--border))_1px,transparent_1px)] [background-size:20px_20px]"
                style={{ aspectRatio: `${PLAN_W} / ${PLAN_H}` }} onPointerMove={onMove} onPointerUp={onUp} onPointerCancel={onUp} onClick={(e) => e.target === canvas.current && setSel(null)}>
                {visible.map((t) => (
                  <div key={t.id} onPointerDown={(e) => onDown(e, t)}
                    className={cn('absolute flex cursor-move flex-col items-center justify-center border-2 bg-card text-center shadow-sm', t.shape === 'Round' ? 'rounded-full' : 'rounded-xl', sel === t.id ? 'border-primary ring-4 ring-primary/30' : 'border-border')}
                    style={{ left: `${(t.x / PLAN_W) * 100}%`, top: `${(t.y / PLAN_H) * 100}%`, width: `${(t.width / PLAN_W) * 100}%`, height: `${(t.height / PLAN_H) * 100}%` }}>
                    <span className="text-sm font-bold">{t.name}</span><span className="text-[10px] text-muted-foreground">{t.seats} seats</span>
                    {t.waiterName && <span className="hidden max-w-full truncate px-1 text-[10px] text-accent-foreground sm:block">{t.waiterName}</span>}
                  </div>
                ))}
                {visible.length === 0 && area && <div className="absolute inset-0 flex items-center justify-center text-sm text-muted-foreground">No tables in this area yet.</div>}
              </div>
              {canEdit && (
                <div className="mt-2 flex flex-wrap gap-2">
                  <Button size="sm" variant="outline" onClick={() => addTable('Square')}><Plus /> Square table</Button>
                  <Button size="sm" variant="outline" onClick={() => addTable('Round')}><Plus /> Round table</Button>
                  <Button size="sm" variant="outline" onClick={() => addTable('Rectangle')}><Plus /> Long table</Button>
                </div>
              )}
            </div>
            <div className="space-y-3 rounded-xl border p-3">
              {!selected ? <div className="text-sm text-muted-foreground">Select a table to edit it. {tables.length} table(s) in this outlet.</div> : (
                <>
                  <div className="grid grid-cols-2 gap-2">
                    <Field label="Name"><Input value={selected.name} disabled={!canEdit} onChange={(e) => patch(selected.id, { name: e.target.value })} /></Field>
                    <Field label="Seats"><Input type="number" min={1} max={50} value={selected.seats} disabled={!canEdit} onChange={(e) => patch(selected.id, { seats: Number(e.target.value) || 1 })} /></Field>
                    <Field label="Shape"><Select value={selected.shape} disabled={!canEdit} onChange={(e) => patch(selected.id, { shape: e.target.value as TableShape })}><option value="Square">Square</option><option value="Round">Round</option><option value="Rectangle">Rectangle</option></Select></Field>
                    <Field label="Area"><Select value={selected.areaId} disabled={!canEdit} onChange={(e) => patch(selected.id, { areaId: e.target.value })}>{areas.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</Select></Field>
                    <Field label="Width"><Input type="number" min={40} max={300} step={10} value={selected.width} disabled={!canEdit} onChange={(e) => patch(selected.id, { width: Number(e.target.value) || 80 })} /></Field>
                    <Field label="Depth"><Input type="number" min={40} max={300} step={10} value={selected.height} disabled={!canEdit} onChange={(e) => patch(selected.id, { height: Number(e.target.value) || 80 })} /></Field>
                  </div>
                  {has('sales.tables.manage') && plan.data?.tables.some((t) => t.id === selected.id) && (
                    <Field label="Waiter's section">
                      <Select value={selected.waiterId ?? ''} onChange={(e) => assign.mutate({ ids: [selected.id], waiterId: e.target.value || null })}>
                        <option value="">Nobody</option>{waiters.data?.map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}
                      </Select>
                    </Field>
                  )}
                  {canEdit && <div className="flex gap-2"><Button size="sm" variant="outline" onClick={() => addTable(selected.shape, selected)}><Copy /> Duplicate</Button>
                    <Button size="sm" variant="destructive" onClick={() => { setTables(tables.filter((t) => t.id !== selected.id)); setSel(null); setDirty(true) }}><Trash2 /> Remove</Button></div>}
                </>
              )}
              {has('sales.tables.manage') && area && waiters.data && visible.length > 0 && (
                <Field label="Give all tables in this area to">
                  <Select value="" onChange={(e) => e.target.value && assign.mutate({ ids: visible.filter((t) => plan.data?.tables.some((p) => p.id === t.id)).map((t) => t.id), waiterId: e.target.value === '-' ? null : e.target.value })}>
                    <option value="">Choose…</option><option value="-">Nobody</option>{waiters.data.map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}
                  </Select>
                </Field>
              )}
            </div>
          </div>
        </div>
      )}
    </>
  )
}
