import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Moon, Printer, AlertTriangle } from 'lucide-react'
import { get, post } from '@/lib/api'
import { formatMoney } from '@/lib/money'
import { formatDateTime } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { DEPOSIT_LABEL, fmtDay, todayIso } from './types'
import { printAudit, type AuditPreview, type AuditReport, type AuditSummary, type CashierReport } from './office'

export function NightAuditPage() {
  const qc = useQueryClient()
  const can = useSession((s) => s.has('frontdesk.night_audit'))
  const preview = useQuery({ queryKey: ['fd-audit-preview'], enabled: can, queryFn: () => get<AuditPreview>('/api/frontdesk/night-audit/preview') })
  const history = useQuery({ queryKey: ['fd-audits'], queryFn: () => get<AuditSummary[]>('/api/frontdesk/night-audits', { take: 60 }) })
  const [shown, setShown] = useState<AuditReport | null>(null)
  const run = useMutation({
    mutationFn: () => post<AuditReport>('/api/frontdesk/night-audit/run'),
    onSuccess: (r) => {
      ['fd-audit-preview', 'fd-audits', 'fd-business-date', 'fd-stays', 'fd-folio', 'fd-reservations', 'fd-calendar'].forEach((k) => qc.invalidateQueries({ queryKey: [k] }))
      setShown(r); toast.success(`Audit for ${fmtDay(r.businessDate)} complete`)
    },
  })
  const openReport = async (date: string) => { try { setShown(await get<AuditReport>(`/api/frontdesk/night-audits/${date}`)) } catch (e) { toast.error((e as Error).message) } }
  const p = preview.data
  return (
    <>
      <PageHeader title="Night audit" description="Closes the business date: posts each in-house room's night, marks no-shows and freezes the day's figures." />
      <div className="grid gap-4 xl:grid-cols-2">
        {can && (
          <Card className="min-w-0">
            <CardHeader><CardTitle>{p ? `Business date ${fmtDay(p.businessDate, { weekday: 'long', day: 'numeric', month: 'long' })}` : 'Business date'}</CardTitle></CardHeader>
            <CardContent className="space-y-3">
              {preview.isLoading && <Loading />}
              {preview.error && <ErrorBox error={preview.error} />}
              {p && (
                <>
                  <div className="grid grid-cols-2 gap-2 text-sm sm:grid-cols-4">
                    {[['In house', p.inHouse], ['Arrivals not in', p.pendingArrivals], ['Overstays', p.overstays], ['Due out tomorrow', p.dueDepartures]].map(([l, v]) => (
                      <div key={l as string} className="rounded-lg bg-muted p-2"><div className="text-xs text-muted-foreground">{l}</div><div className="text-lg font-semibold">{v}</div></div>
                    ))}
                  </div>
                  {p.blocker && <div className="flex gap-2 rounded-lg border border-destructive/40 bg-destructive/10 p-3 text-sm"><AlertTriangle className="h-4 w-4 shrink-0 text-destructive" />{p.blocker}</div>}
                  {p.warnings.map((w) => <div key={w} className="flex gap-2 text-sm text-muted-foreground"><AlertTriangle className="h-4 w-4 shrink-0 text-warning" />{w}</div>)}
                  {run.error && <ErrorBox error={run.error} />}
                  <Button disabled={!p.canRun} loading={run.isPending} onClick={() => { if (confirm(`Run the night audit for ${fmtDay(p.businessDate)}? This cannot be undone.`)) run.mutate() }}><Moon /> Run night audit</Button>
                </>
              )}
            </CardContent>
          </Card>
        )}
        <Card className="min-w-0">
          <CardHeader><CardTitle>Past audits</CardTitle></CardHeader>
          <CardContent className="overflow-x-auto">
            {history.isLoading ? <Loading /> : (
              <Table>
                <THead><TR><TH>Date</TH><TH>Sold</TH><TH className="text-right">Room revenue</TH><TH className="text-right">Received</TH><TH /></TR></THead>
                <TBody>
                  {(history.data ?? []).length === 0 && <EmptyRow colSpan={5}>No audits yet.</EmptyRow>}
                  {history.data?.map((a) => (
                    <TR key={a.id}>
                      <TD className="whitespace-nowrap">{fmtDay(a.businessDate, { weekday: 'short', day: 'numeric', month: 'short' })}<div className="text-xs text-muted-foreground">{a.runBy}</div></TD>
                      <TD>{a.roomsSold}/{a.roomsAvailable}</TD>
                      <TD className="text-right tabular-nums">{formatMoney(a.roomRevenue)}</TD><TD className="text-right tabular-nums">{formatMoney(a.payments)}</TD>
                      <TD><Button size="sm" variant="ghost" onClick={() => openReport(a.businessDate)}>Open</Button></TD>
                    </TR>
                  ))}
                </TBody>
              </Table>
            )}
          </CardContent>
        </Card>
      </div>
      {shown && <AuditView r={shown} onClose={() => setShown(null)} />}
    </>
  )
}

function AuditView({ r, onClose }: { r: AuditReport; onClose: () => void }) {
  return (
    <Card className="mt-4 min-w-0">
      <CardHeader className="flex-row items-center justify-between space-y-0"><CardTitle>Audit pack · {fmtDay(r.businessDate, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' })}</CardTitle>
        <div className="flex gap-2"><Button variant="outline" onClick={() => printAudit(r)}><Printer /> Print</Button><Button variant="ghost" onClick={onClose}>Close</Button></div></CardHeader>
      <CardContent className="space-y-4">
        <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
          {[['Occupancy', `${r.occupancy}%`, `${r.roomsSold} of ${r.roomsAvailable} rooms`], ['ADR', formatMoney(r.adr), 'average room rate'], ['RevPAR', formatMoney(r.revPar), 'per available room'], ['Room revenue', formatMoney(r.roomRevenue), `taxes ${formatMoney(r.taxTotal)}`],
            ['Other revenue', formatMoney(r.otherRevenue), 'extras, outlets, fees'], ['Money received', formatMoney(r.payments), 'all methods'], ['Arrivals / departures', `${r.arrivals} / ${r.departures}`, `${r.noShows} no-show`], ['Run', formatDateTime(r.runAt), r.runBy ?? '']].map(([l, v, d]) => (
            <div key={l} className="rounded-lg bg-muted p-3"><div className="text-xs text-muted-foreground">{l}</div><div className="text-lg font-semibold tabular-nums">{v}</div><div className="text-xs text-muted-foreground">{d}</div></div>
          ))}
        </div>
        <div className="grid gap-4 md:grid-cols-2">
          <Table><THead><TR><TH>Revenue</TH><TH /><TH className="text-right">Amount</TH></TR></THead><TBody>{r.revenueByKind.map((l) => <TR key={l.label}><TD>{l.label}</TD><TD className="text-muted-foreground">{l.detail}</TD><TD className="text-right tabular-nums">{formatMoney(l.amount)}</TD></TR>)}</TBody></Table>
          <Table><THead><TR><TH>Received</TH><TH /><TH className="text-right">Amount</TH></TR></THead><TBody>{r.paymentsByMethod.map((l) => <TR key={l.label}><TD>{l.label}</TD><TD className="text-muted-foreground">{l.detail}</TD><TD className="text-right tabular-nums">{formatMoney(l.amount)}</TD></TR>)}</TBody></Table>
        </div>
        {r.notes.length > 0 && <ul className="list-disc pl-5 text-sm">{r.notes.map((n) => <li key={n}>{n}</li>)}</ul>}
        {r.noShowBookings.length > 0 && <div className="text-sm"><b>No-shows:</b> {r.noShowBookings.join('; ')}</div>}
      </CardContent>
    </Card>
  )
}

/** Money each user took at the front office, by method: folio payments and refunds, booking deposits, invoice payments. */
export function CashierPage() {
  const [from, setFrom] = useState(todayIso())
  const [to, setTo] = useState(todayIso())
  const q = useQuery({ queryKey: ['fd-cashier', from, to], queryFn: () => get<CashierReport>('/api/frontdesk/reports/cashier', { from, to }) })
  const byMethod = Object.entries((q.data?.lines ?? []).reduce<Record<string, number>>((a, l) => ({ ...a, [l.method]: (a[l.method] ?? 0) + l.amount }), {}))
  return (
    <>
      <PageHeader title="Front-office cash" description="What each user received, to count against the drawer and the MoMo and card statements." />
      <div className="mb-3 flex flex-wrap items-end gap-2">
        <Field label="From"><Input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><Input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
      </div>
      {q.isLoading ? <Loading /> : q.error ? <ErrorBox error={q.error} /> : (
        <div className="space-y-4">
          <div className="grid grid-cols-2 gap-2 md:grid-cols-5">
            {byMethod.map(([k, v]) => <div key={k} className="rounded-xl border bg-card p-3"><div className="text-xs text-muted-foreground">{DEPOSIT_LABEL[k as keyof typeof DEPOSIT_LABEL]}</div><div className="text-lg font-semibold tabular-nums">{formatMoney(v)}</div></div>)}
            <div className="rounded-xl border bg-card p-3"><div className="text-xs text-muted-foreground">Total</div><div className="text-lg font-semibold tabular-nums">{formatMoney(q.data!.total)}</div></div>
          </div>
          <div className="overflow-x-auto">
            <Table>
              <THead><TR><TH>User</TH><TH>Method</TH><TH>Type</TH><TH className="text-right">Count</TH><TH className="text-right">Amount</TH></TR></THead>
              <TBody>
                {q.data!.lines.length === 0 && <EmptyRow colSpan={5}>Nothing received in this period.</EmptyRow>}
                {q.data!.lines.map((l, i) => <TR key={i}><TD>{l.user}</TD><TD>{DEPOSIT_LABEL[l.method]}</TD><TD>{l.kind}</TD><TD className="text-right">{l.count}</TD><TD className={`text-right tabular-nums ${l.amount < 0 ? 'text-destructive' : ''}`}>{formatMoney(l.amount)}</TD></TR>)}
              </TBody>
            </Table>
          </div>
        </div>
      )}
    </>
  )
}
