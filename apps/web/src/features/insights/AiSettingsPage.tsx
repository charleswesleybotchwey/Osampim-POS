import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { PlugZap, Save } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { formatDateTime } from '@/lib/utils'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { SwitchField } from '@/components/ui/switch'
import type { AiSettings } from './types'

interface Form { provider: AiSettings['provider']; apiKey: string; clearKey: boolean; model: string; baseUrl: string; shareNames: boolean; briefEnabled: boolean; briefEmails: string; briefHour: number; maxChangePercent: number }

const toForm = (s: AiSettings): Form => ({ provider: s.provider, apiKey: '', clearKey: false, model: s.model ?? '', baseUrl: s.baseUrl ?? '', shareNames: s.shareNames, briefEnabled: s.briefEnabled,
  briefEmails: s.briefEmails.join(', '), briefHour: s.briefHour, maxChangePercent: s.maxChangePercent })

/** Settings → AI: the optional AI service, the morning brief and the pricing limit. */
export function AiSettingsPage() {
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['intel-settings'], queryFn: () => get<AiSettings>('/api/intelligence/settings') })
  const [f, setF] = useState<Form | null>(null)
  useEffect(() => { if (q.data && !f) setF(toForm(q.data)) }, [q.data, f])
  const save = useMutation({
    mutationFn: () => put<AiSettings>('/api/intelligence/settings', { ...f, apiKey: f!.apiKey || null, model: f!.model || null, baseUrl: f!.baseUrl || null,
      briefEmails: f!.briefEmails.split(/[,;\s]+/).filter(Boolean) }),
    onSuccess: (s) => { qc.setQueryData(['intel-settings'], s); qc.invalidateQueries({ queryKey: ['intel-status'] }); setF(toForm(s)); toast.success('Saved') },
    onError: (e) => toast.error(e.message),
  })
  const test = useMutation({ mutationFn: () => post<{ ok: boolean; message: string }>('/api/intelligence/settings/test'), onSuccess: (r) => (r.ok ? toast.success(r.message) : toast.error(r.message)), onError: (e) => toast.error(e.message) })
  if (q.isLoading || !f) return <Loading />
  if (q.error) return <ErrorBox error={q.error} />
  const s = q.data!
  const set = (p: Partial<Form>) => setF({ ...f, ...p })
  return (
    <>
      <PageHeader title="AI" description="Everything in Insights works without an AI service. With one, the assistant and the morning brief are phrased more freely and photos of invoices can be read." />
      <form className="max-w-2xl space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <div className="flex items-center gap-2 text-sm">{s.aiReady ? <Badge variant="success">AI service ready</Badge> : <Badge variant="secondary">Built-in only</Badge>}
          {s.updatedAt && <span className="text-muted-foreground">Changed by {s.updatedByName}, {formatDateTime(s.updatedAt)}</span>}</div>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="AI service">
            <Select value={f.provider} onChange={(e) => set({ provider: e.target.value as Form['provider'] })}>
              <option value="None">None (built-in only)</option>
              <option value="Anthropic">Anthropic (Claude)</option>
              <option value="OpenAI">OpenAI or compatible</option>
            </Select>
          </Field>
          {f.provider !== 'None' && <Field label="Model" hint="Empty: the recommended one"><Input maxLength={64} placeholder={f.provider === 'Anthropic' ? 'claude-sonnet-5-5' : 'gpt-4.1-mini'} value={f.model} onChange={(e) => set({ model: e.target.value })} /></Field>}
        </div>
        {f.provider !== 'None' && <>
          <Field label="API key" hint={s.apiKeyHint ? `Saved key ${s.apiKeyHint}; leave empty to keep it` : 'Stored encrypted on this server; never shown again'}>
            <Input type="password" autoComplete="off" value={f.apiKey} onChange={(e) => set({ apiKey: e.target.value })} />
          </Field>
          {f.provider === 'OpenAI' && <Field label="Service address" hint="Only for an OpenAI-compatible service elsewhere"><Input type="url" placeholder="https://api.openai.com" value={f.baseUrl} onChange={(e) => set({ baseUrl: e.target.value })} /></Field>}
          <SwitchField label="Send staff names" hint="Off: the AI service never sees names (guests' names are never sent)" checked={f.shareNames} onCheckedChange={(v) => set({ shareNames: v })} />
          <p className="rounded-lg bg-secondary px-3 py-2 text-sm">Sent to the AI service: the figures behind a question or brief (totals, not people), and invoices you choose to scan. The service's own terms apply to what it receives.</p>
        </>}
        <h2 className="pt-2 font-semibold">Morning brief</h2>
        <SwitchField label="Write a brief each morning" checked={f.briefEnabled} onCheckedChange={(v) => set({ briefEnabled: v })} />
        <div className="grid gap-3 sm:grid-cols-[1fr_8rem]">
          <Field label="E-mail it to" hint="Addresses separated by commas"><Input value={f.briefEmails} onChange={(e) => set({ briefEmails: e.target.value })} /></Field>
          <Field label="After" hint="Hour, 0–23"><Input type="number" min={0} max={23} value={f.briefHour} onChange={(e) => set({ briefHour: Number(e.target.value) })} /></Field>
        </div>
        <h2 className="pt-2 font-semibold">Room price suggestions</h2>
        <Field label="Largest change suggested" hint="% up or down from the current rate"><Input type="number" min={0} max={50} className="w-32" value={f.maxChangePercent} onChange={(e) => set({ maxChangePercent: Number(e.target.value) })} /></Field>
        <div className="flex flex-wrap gap-2 pt-2">
          <Button type="submit" loading={save.isPending}><Save /> Save</Button>
          {s.aiReady && <Button type="button" variant="outline" loading={test.isPending} onClick={() => test.mutate()}><PlugZap /> Test the AI service</Button>}
          {s.apiKeyHint && f.provider !== 'None' && <Button type="button" variant="ghost" className="text-destructive" onClick={() => set({ clearKey: true, apiKey: '', provider: 'None' })}>Remove the key</Button>}
        </div>
      </form>
    </>
  )
}
