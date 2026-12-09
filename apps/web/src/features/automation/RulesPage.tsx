import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Bell, ClipboardList, FlaskConical, History, MessageSquare, Pencil, Plus, Trash2, X } from 'lucide-react'
import { del, get, post, put } from '@/lib/api'
import { formatDateTime } from '@/lib/utils'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Switch, SwitchField } from '@/components/ui/switch'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { OPS, type ActionKind, type Catalogue, type Condition, type Rule, type RuleAction, type RuleRun, type SaveRule, type TestResult, type TriggerDef } from './types'

const ACTION_LABEL: Record<ActionKind, string> = { notify: 'Tell people (inbox)', message: 'Send a message', task: 'Give someone a task' }
const ACTION_ICON = { notify: Bell, message: MessageSquare, task: ClipboardList }

function newAction(kind: ActionKind): RuleAction {
  if (kind === 'message') return { kind, channel: 'Sms', to: '', subject: '', body: '' }
  if (kind === 'task') return { kind, roleIds: [], userIds: [], title: '', body: '', dueHours: 24 }
  return { kind, roleIds: [], userIds: [], title: '', body: '', severity: 'info' }
}

function emptyRule(t: TriggerDef): SaveRule {
  return { name: '', branchId: null, trigger: t.key, matchAll: true, conditions: [], actions: [{ ...newAction('notify'), title: t.example }], active: true, cooldownMinutes: 0 }
}

/** Settings → Rules: managers' when–if–then rules. Rules act after the event (a notice, a message, a task); they never block the till or change records. */
export function RulesPage() {
  const qc = useQueryClient()
  const cat = useQuery({ queryKey: ['automation-catalogue'], queryFn: () => get<Catalogue>('/api/automation/catalogue') })
  const rules = useQuery({ queryKey: ['automation-rules'], queryFn: () => get<Rule[]>('/api/automation/rules') })
  const [edit, setEdit] = useState<{ id?: string; rule: SaveRule } | null>(null)
  const [runsOf, setRunsOf] = useState<Rule | null>(null)
  const onError = (e: Error) => toast.error(e.message)
  const toggle = useMutation({ mutationFn: (r: Rule) => post(`/api/automation/rules/${r.id}/active?on=${!r.active}`), onSuccess: () => qc.invalidateQueries({ queryKey: ['automation-rules'] }), onError })
  const remove = useMutation({ mutationFn: (id: string) => del(`/api/automation/rules/${id}`), onSuccess: () => qc.invalidateQueries({ queryKey: ['automation-rules'] }), onError })

  if (cat.isLoading || rules.isLoading) return <Loading />
  if (cat.error || rules.error) return <ErrorBox error={cat.error ?? rules.error} />
  const c = cat.data!
  const list = rules.data ?? []
  return (
    <>
      <PageHeader title="Rules" description="When something happens, and the conditions you set hold, Osampim tells the right people, sends a message or hands someone a follow-up task. Rules never stop a sale or change a record."
        actions={<Button onClick={() => setEdit({ rule: emptyRule(c.triggers[0]) })}><Plus /> Rule</Button>} />
      <Table>
        <THead><TR><TH>On</TH><TH>Rule</TH><TH>When</TH><TH>Then</TH><TH>Ran</TH><TH /></TR></THead>
        <TBody>
          {list.map((r) => (
            <TR key={r.id} className={r.active ? '' : 'opacity-60'}>
              <TD><Switch checked={r.active} onCheckedChange={() => toggle.mutate(r)} aria-label={r.active ? 'Turn off' : 'Turn on'} /></TD>
              <TD className="font-medium">{r.name}{r.lastError && <div className="text-xs font-normal text-destructive">Last run failed: {r.lastError}</div>}</TD>
              <TD className="text-sm">{r.triggerLabel}{r.conditions.length > 0 && <span className="text-muted-foreground"> · {r.conditions.length} condition{r.conditions.length === 1 ? '' : 's'}</span>}</TD>
              <TD><div className="flex gap-1">{r.actions.map((a, i) => { const I = ACTION_ICON[a.kind]; return <Badge key={i} variant="secondary" title={ACTION_LABEL[a.kind]}><I className="mr-1 h-3 w-3" />{a.kind === 'message' ? a.channel : a.kind === 'task' ? 'Task' : 'Notice'}</Badge> })}</div></TD>
              <TD className="text-sm">{r.runCount}×<div className="text-xs text-muted-foreground">{r.lastRunAt ? formatDateTime(r.lastRunAt) : 'Not yet'}</div></TD>
              <TD className="whitespace-nowrap text-right">
                <Button size="sm" variant="ghost" title="History" onClick={() => setRunsOf(r)}><History /></Button>
                <Button size="sm" variant="ghost" title="Edit" onClick={() => setEdit({ id: r.id, rule: { name: r.name, branchId: r.branchId ?? null, trigger: r.trigger, matchAll: r.matchAll, conditions: r.conditions, actions: r.actions, active: r.active, cooldownMinutes: r.cooldownMinutes } })}><Pencil /></Button>
                <Button size="sm" variant="ghost" title="Delete" onClick={() => { if (confirm(`Delete the rule "${r.name}"?`)) remove.mutate(r.id) }}><Trash2 /></Button>
              </TD>
            </TR>
          ))}
          {list.length === 0 && <EmptyRow colSpan={6}>No rules yet. For example: when a refund is GH₵500 or more, tell the general manager.</EmptyRow>}
        </TBody>
      </Table>
      {edit && <RuleEditor catalogue={c} id={edit.id} initial={edit.rule} onClose={() => setEdit(null)} />}
      <RunsDialog rule={runsOf} onClose={() => setRunsOf(null)} />
    </>
  )
}

function People({ catalogue, roleIds, userIds, onChange }: { catalogue: Catalogue; roleIds: string[]; userIds: string[]; onChange: (roles: string[], users: string[]) => void }) {
  const chips = [...roleIds.map((id) => ({ id, kind: 'role' as const, name: catalogue.roles.find((r) => r.id === id)?.name ?? '?' })), ...userIds.map((id) => ({ id, kind: 'user' as const, name: catalogue.users.find((u) => u.id === id)?.name ?? '?' }))]
  return (
    <div className="space-y-2">
      <div className="flex flex-wrap gap-1">
        {chips.map((c) => (
          <span key={c.kind + c.id} className="inline-flex items-center gap-1 rounded-full bg-secondary px-2 py-0.5 text-xs">
            {c.kind === 'role' ? `Everyone who is ${c.name}` : c.name}
            <button type="button" aria-label={`Remove ${c.name}`} onClick={() => onChange(roleIds.filter((x) => x !== c.id), userIds.filter((x) => x !== c.id))}><X className="h-3 w-3" /></button>
          </span>
        ))}
        {chips.length === 0 && <span className="text-xs text-muted-foreground">Nobody chosen yet.</span>}
      </div>
      <div className="grid gap-2 sm:grid-cols-2">
        <Select value="" onChange={(e) => e.target.value && onChange([...roleIds, e.target.value], userIds)}>
          <option value="">Add a role…</option>
          {catalogue.roles.filter((r) => !roleIds.includes(r.id)).map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
        </Select>
        <Select value="" onChange={(e) => e.target.value && onChange(roleIds, [...userIds, e.target.value])}>
          <option value="">Add a person…</option>
          {catalogue.users.filter((u) => !userIds.includes(u.id)).map((u) => <option key={u.id} value={u.id}>{u.name}</option>)}
        </Select>
      </div>
    </div>
  )
}

function RuleEditor({ catalogue, id, initial, onClose }: { catalogue: Catalogue; id?: string; initial: SaveRule; onClose: () => void }) {
  const qc = useQueryClient()
  const [r, setR] = useState<SaveRule>(initial)
  const [sample, setSample] = useState<Record<string, string>>({})
  const [test, setTest] = useState<TestResult | null>(null)
  const trigger = catalogue.triggers.find((t) => t.key === r.trigger)!
  const set = (p: Partial<SaveRule>) => { setR({ ...r, ...p }); setTest(null) }
  const setCond = (i: number, p: Partial<Condition>) => set({ conditions: r.conditions.map((c, j) => (j === i ? { ...c, ...p } : c)) })
  const setAction = (i: number, p: Partial<RuleAction>) => set({ actions: r.actions.map((a, j) => (j === i ? { ...a, ...p } : a)) })
  const areas = useMemo(() => [...new Set(catalogue.triggers.map((t) => t.area))], [catalogue])
  const save = useMutation({
    mutationFn: () => (id ? put<Rule>(`/api/automation/rules/${id}`, r) : post<Rule>('/api/automation/rules', r)),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['automation-rules'] }); toast.success('Rule saved'); onClose() },
    onError: (e) => toast.error(e.message),
  })
  const tryIt = useMutation({ mutationFn: () => post<TestResult>('/api/automation/rules/test', { rule: r, values: sample }), onSuccess: setTest, onError: (e) => toast.error(e.message) })
  const placeholders = trigger.fields.map((f) => `{${f.name}}`).join(' ')

  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={id ? 'Edit rule' : 'New rule'} className="max-w-3xl">
        <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-[1fr_14rem]">
            <Field label="Name"><Input value={r.name} maxLength={128} placeholder="Big refunds to the GM" onChange={(e) => set({ name: e.target.value })} required /></Field>
            <Field label="Branch"><Select value={r.branchId ?? ''} onChange={(e) => set({ branchId: e.target.value || null })}><option value="">Every branch</option>{catalogue.branches.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</Select></Field>
          </div>

          <section className="space-y-2">
            <h3 className="text-sm font-semibold">When</h3>
            <Select value={r.trigger} onChange={(e) => { const t = catalogue.triggers.find((x) => x.key === e.target.value)!; set({ trigger: t.key, conditions: [] }); setSample({}) }}>
              {areas.map((a) => <optgroup key={a} label={a}>{catalogue.triggers.filter((t) => t.area === a).map((t) => <option key={t.key} value={t.key}>{t.label}</option>)}</optgroup>)}
            </Select>
          </section>

          <section className="space-y-2">
            <div className="flex items-center gap-2">
              <h3 className="text-sm font-semibold">If</h3>
              {r.conditions.length > 1 && <Select className="w-auto" value={r.matchAll ? 'all' : 'any'} onChange={(e) => set({ matchAll: e.target.value === 'all' })}><option value="all">all of these hold</option><option value="any">any of these holds</option></Select>}
            </div>
            {r.conditions.length === 0 && <p className="text-sm text-muted-foreground">Always (no conditions).</p>}
            {r.conditions.map((c, i) => {
              const f = trigger.fields.find((x) => x.name === c.field) ?? trigger.fields[0]
              return (
                <div key={i} className="grid grid-cols-[1fr_9rem_1fr_auto] gap-2">
                  <Select value={c.field} onChange={(e) => { const nf = trigger.fields.find((x) => x.name === e.target.value)!; setCond(i, { field: nf.name, op: OPS[nf.type][0].value, value: nf.type === 'yesno' ? 'true' : '' }) }}>
                    {trigger.fields.map((x) => <option key={x.name} value={x.name}>{x.label}</option>)}
                  </Select>
                  <Select value={c.op} onChange={(e) => setCond(i, { op: e.target.value })}>{OPS[f.type].map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}</Select>
                  {f.type === 'yesno'
                    ? <Select value={c.value} onChange={(e) => setCond(i, { value: e.target.value })}><option value="true">yes</option><option value="false">no</option></Select>
                    : <Input value={c.value} inputMode={f.type === 'number' ? 'decimal' : undefined} maxLength={200} onChange={(e) => setCond(i, { value: e.target.value })} required />}
                  <Button type="button" variant="ghost" size="sm" aria-label="Remove condition" onClick={() => set({ conditions: r.conditions.filter((_, j) => j !== i) })}><X /></Button>
                </div>
              )
            })}
            {r.conditions.length < 10 && <Button type="button" variant="outline" size="sm" onClick={() => { const f = trigger.fields[0]; set({ conditions: [...r.conditions, { field: f.name, op: OPS[f.type][0].value, value: f.type === 'yesno' ? 'true' : '' }] }) }}><Plus /> Condition</Button>}
          </section>

          <section className="space-y-3">
            <h3 className="text-sm font-semibold">Then</h3>
            <p className="text-xs text-muted-foreground">In titles and messages, these are filled in: {placeholders} {'{rule}'}</p>
            {r.actions.map((a, i) => {
              const I = ACTION_ICON[a.kind]
              return (
                <div key={i} className="space-y-2 rounded-lg border p-3">
                  <div className="flex items-center gap-2">
                    <I className="h-4 w-4" />
                    <Select className="w-auto" value={a.kind} onChange={(e) => setAction(i, newAction(e.target.value as ActionKind))}>{(Object.keys(ACTION_LABEL) as ActionKind[]).map((k) => <option key={k} value={k}>{ACTION_LABEL[k]}</option>)}</Select>
                    {r.actions.length > 1 && <Button type="button" variant="ghost" size="sm" className="ml-auto" aria-label="Remove action" onClick={() => set({ actions: r.actions.filter((_, j) => j !== i) })}><X /></Button>}
                  </div>
                  {a.kind === 'message' ? (
                    <>
                      <div className="grid gap-2 sm:grid-cols-[9rem_1fr]">
                        <Select value={a.channel ?? 'Sms'} onChange={(e) => setAction(i, { channel: e.target.value as RuleAction['channel'] })}><option value="Sms">SMS</option><option value="WhatsApp">WhatsApp</option><option value="Email">E-mail</option></Select>
                        <Input value={a.to ?? ''} maxLength={128} placeholder={a.channel === 'Email' ? 'manager@hotel.com' : '024 123 4567'} onChange={(e) => setAction(i, { to: e.target.value })} required />
                      </div>
                      {a.channel === 'Email' && <Input value={a.subject ?? ''} maxLength={128} placeholder="Subject" onChange={(e) => setAction(i, { subject: e.target.value })} required />}
                      <Textarea rows={2} maxLength={1000} value={a.body ?? ''} placeholder={trigger.example} onChange={(e) => setAction(i, { body: e.target.value })} required />
                      <p className="text-xs text-muted-foreground">Sent through the e-mail, SMS and WhatsApp services set up for this server (the same ones guest messages use).</p>
                    </>
                  ) : (
                    <>
                      <People catalogue={catalogue} roleIds={a.roleIds ?? []} userIds={a.userIds ?? []} onChange={(roleIds, userIds) => setAction(i, { roleIds, userIds })} />
                      <Input value={a.title ?? ''} maxLength={200} placeholder={a.kind === 'task' ? 'Call the guest back about {details}' : trigger.example} onChange={(e) => setAction(i, { title: e.target.value })} required />
                      <Textarea rows={2} maxLength={2000} value={a.body ?? ''} placeholder="More detail (optional)" onChange={(e) => setAction(i, { body: e.target.value })} />
                      {a.kind === 'notify'
                        ? <Select className="w-auto" value={a.severity ?? 'info'} onChange={(e) => setAction(i, { severity: e.target.value as RuleAction['severity'] })}><option value="info">For information</option><option value="warning">Warning</option><option value="critical">Urgent</option></Select>
                        : <Field label="Due within (hours)"><Input type="number" min={1} max={720} className="w-28" value={a.dueHours ?? 24} onChange={(e) => setAction(i, { dueHours: Number(e.target.value) })} /></Field>}
                    </>
                  )}
                </div>
              )
            })}
            {r.actions.length < 5 && <Button type="button" variant="outline" size="sm" onClick={() => set({ actions: [...r.actions, newAction('notify')] })}><Plus /> Action</Button>}
          </section>

          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Quiet time (minutes)" hint="After acting, wait this long before acting again; 0 acts every time"><Input type="number" min={0} max={1440} value={r.cooldownMinutes} onChange={(e) => set({ cooldownMinutes: Number(e.target.value) })} /></Field>
            <div className="flex items-end"><SwitchField label="Rule is on" checked={r.active} onCheckedChange={(v) => set({ active: v })} /></div>
          </div>

          <details className="rounded-lg border p-3">
            <summary className="cursor-pointer text-sm font-semibold"><FlaskConical className="mr-1 inline h-4 w-4" />Try it</summary>
            <p className="mt-2 text-xs text-muted-foreground">Make up an event and see what the rule would do. Nothing is sent.</p>
            <div className="mt-2 grid gap-2 sm:grid-cols-3">
              {trigger.fields.map((f) => (
                <Field key={f.name} label={f.label}>{f.type === 'yesno'
                  ? <Select value={sample[f.name] ?? 'false'} onChange={(e) => setSample({ ...sample, [f.name]: e.target.value })}><option value="false">no</option><option value="true">yes</option></Select>
                  : <Input value={sample[f.name] ?? ''} inputMode={f.type === 'number' ? 'decimal' : undefined} onChange={(e) => setSample({ ...sample, [f.name]: e.target.value })} />}</Field>
              ))}
            </div>
            <Button type="button" variant="outline" size="sm" className="mt-2" onClick={() => tryIt.mutate()} loading={tryIt.isPending}>Try</Button>
            {test && (test.problem ? <p className="mt-2 text-sm text-destructive">{test.problem}</p> : (
              <div className="mt-2 space-y-1 text-sm">
                <div className={test.matches ? 'font-medium text-success' : 'font-medium text-muted-foreground'}>{test.matches ? 'The rule would act:' : 'The rule would not act.'}</div>
                {test.conditions.map((c, i) => <div key={i} className="text-xs">{c}</div>)}
                {test.matches && test.actions.map((a, i) => <div key={i} className="rounded bg-secondary px-2 py-1 text-xs">{a}</div>)}
              </div>
            ))}
          </details>

          <DialogFooter><Button type="submit" loading={save.isPending}>Save rule</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function RunsDialog({ rule, onClose }: { rule: Rule | null; onClose: () => void }) {
  const q = useQuery({ queryKey: ['rule-runs', rule?.id], enabled: !!rule, queryFn: () => get<RuleRun[]>(`/api/automation/rules/${rule!.id}/runs`) })
  return (
    <Dialog open={!!rule} onOpenChange={(o) => !o && onClose()}>
      {rule && (
        <DialogContent title={`${rule.name}: history`} description="The last 100 times the rule matched." className="max-w-2xl">
          {q.isLoading ? <Loading /> : (
            <Table>
              <THead><TR><TH>When</TH><TH>Event</TH><TH>Result</TH></TR></THead>
              <TBody>
                {q.data?.map((x) => (
                  <TR key={x.id}>
                    <TD className="whitespace-nowrap text-xs">{formatDateTime(x.at)}</TD>
                    <TD className="text-sm">{x.summary}</TD>
                    <TD><Badge variant={x.outcome === 'Done' ? 'success' : x.outcome === 'Failed' ? 'destructive' : 'secondary'}>{x.outcome === 'Quiet' ? 'Quiet time' : x.outcome}</Badge>{x.detail && <div className="mt-0.5 text-xs text-muted-foreground">{x.detail}</div>}</TD>
                  </TR>
                ))}
                {q.data?.length === 0 && <EmptyRow colSpan={3}>The rule has not matched anything yet.</EmptyRow>}
              </TBody>
            </Table>
          )}
        </DialogContent>
      )}
    </Dialog>
  )
}
