import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Wallet, ArrowDownToLine, ArrowUpFromLine, Lock, Printer, DoorOpen } from 'lucide-react'
import { ApiError, get, post } from '@/lib/api'
import { kvGet, kvSet } from '@/lib/db'
import { Link } from 'react-router-dom'
import { useSync } from '@/features/sync/engine'
import { uuid, formatDateTime } from '@/lib/utils'
import { formatMoney, round2 } from '@/lib/money'
import { useSession } from '@/stores/session'
import { Button } from '@/components/ui/button'
import { Input, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { ErrorBox } from '@/components/ui/page'
import { isDesktopApp, openDrawer, parseTarget, printBytes } from '@/lib/printer'
import { EscPos } from '@/lib/escpos'
import { printHtml } from './receipt'
import type { CashMovementKind, CashSessionDto, CashSessionReport } from './types'
import type { PosConfig } from './usePos'

/** The open drawer session for this till (null when none). The last answer is kept so offline sales know the drawer is open. */
export function useCashSession() {
  const userId = useSession((s) => s.user?.id)
  return useQuery({
    queryKey: ['cash-session', userId],
    staleTime: 30_000,
    queryFn: async (): Promise<CashSessionDto | null> => {
      const key = `cash-session.${userId ?? 'anon'}`
      try {
        const s = (await get<CashSessionDto | undefined>('/api/cash-sessions/current')) ?? null
        await kvSet(key, s)
        return s
      } catch (e) {
        if (e instanceof ApiError && e.status === 0) {
          const cached = await kvGet<CashSessionDto | null>(key)
          if (cached !== undefined) return cached
        }
        throw e
      }
    },
  })
}

export function OpenSessionDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const qc = useQueryClient()
  const [float, setFloat] = useState('')
  const [notes, setNotes] = useState('')
  const m = useMutation({
    mutationFn: () => post<CashSessionDto>('/api/cash-sessions', { id: uuid(), openingFloat: Number(float) || 0, notes: notes || null }),
    onSuccess: (s) => { toast.success(`Drawer session ${s.number} opened`); qc.invalidateQueries({ queryKey: ['cash-session'] }); onClose() },
  })
  return (
    <Dialog open={open} onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Open cash drawer session" description="Count the float in the drawer before you start selling.">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); m.mutate() }}>
          <Field label="Opening float (GH₵)"><Input type="number" step="0.01" min={0} inputMode="decimal" value={float} onChange={(e) => setFloat(e.target.value)} autoFocus required className="h-12 text-right text-xl tabular-nums" /></Field>
          <div className="grid grid-cols-4 gap-2">{[100, 200, 500, 1000].map((v) => <Button key={v} type="button" variant="secondary" onClick={() => setFloat(String(v))}>{v}</Button>)}</div>
          <Field label="Notes (optional)"><Input value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
          {m.error && <ErrorBox error={m.error} />}
          <DialogFooter><Button type="submit" size="lg" loading={m.isPending}>Open session</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function MovementDialog({ session, kind, onClose }: { session: CashSessionDto; kind: CashMovementKind | null; onClose: () => void }) {
  const qc = useQueryClient()
  const [amount, setAmount] = useState('')
  const [reason, setReason] = useState('')
  const m = useMutation({
    mutationFn: () => post<CashSessionDto>(`/api/cash-sessions/${session.id}/movements`, { id: uuid(), kind, amount: Number(amount), reason }),
    onSuccess: () => { toast.success(kind === 'PayIn' ? 'Cash added to drawer' : 'Cash taken out'); qc.invalidateQueries({ queryKey: ['cash-session'] }); onClose() },
  })
  if (!kind) return null
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={kind === 'PayIn' ? 'Pay in (add cash)' : 'Pay out (remove cash)'}>
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); m.mutate() }}>
          <Field label="Amount (GH₵)"><Input type="number" step="0.01" min={0.01} inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} autoFocus required className="h-12 text-right text-xl tabular-nums" /></Field>
          <Field label="Reason"><Input value={reason} onChange={(e) => setReason(e.target.value)} required placeholder={kind === 'PayIn' ? 'e.g. Change from the office' : 'e.g. Bought ice, supplier paid in cash'} /></Field>
          {m.error && <ErrorBox error={m.error} />}
          <DialogFooter><Button type="submit" loading={m.isPending}>{kind === 'PayIn' ? 'Add cash' : 'Take cash out'}</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export function reportHtml(r: CashSessionReport, cfg: PosConfig | undefined) {
  const s = r.session
  const esc = (x: string | null | undefined) => (x ?? '').replace(/[&<>]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;' })[c]!)
  const row = (l: string, v: string, b = false) => `<div class="row${b ? ' b' : ''}"><span>${esc(l)}</span><span>${esc(v)}</span></div>`
  return `<!doctype html><html><head><meta charset="utf-8"><title>${s.number}</title><style>
  @page{margin:4mm} body{font-family:"Courier New",monospace;font-size:12px;width:72mm;margin:0 auto;color:#000}.c{text-align:center}.b{font-weight:bold}.h{font-size:15px}
  .row{display:flex;justify-content:space-between;gap:6px}hr{border:0;border-top:1px dashed #000;margin:6px 0}</style></head><body>
  <div class="c b h">${esc(cfg?.companyName)}</div><div class="c">${esc(cfg?.outletName)}</div><div class="c b">CASHIER SHIFT REPORT</div><hr>
  ${row('Session', s.number)}${row('Cashier', s.cashierName)}${row('Opened', formatDateTime(s.openedAt))}${s.closedAt ? row('Closed', formatDateTime(s.closedAt)) : ''}<hr>
  ${row('Bills closed', String(r.ordersClosed))}${row('Gross sales', formatMoney(r.grossSales))}${row('Discounts', formatMoney(r.discounts))}${row('Service charges', formatMoney(r.serviceCharges))}${row('Tax (incl.)', formatMoney(r.taxTotal))}<hr>
  ${r.byMethod.map((m) => row(`${m.method} (${m.count})`, formatMoney(m.amount))).join('')}<hr>
  ${row('Refunds (' + r.refunds + ')', '-' + formatMoney(r.refundTotal))}${row('Reversals (' + r.reversals + ')', '-' + formatMoney(r.reversalTotal))}${row('Voids (' + r.voids + ')', formatMoney(r.voidTotal))}<hr>
  ${row('Opening float', formatMoney(s.openingFloat))}${row('+ Cash sales', formatMoney(s.cashSales))}${row('- Cash refunds', formatMoney(s.cashRefunds))}${row('+ Pay-ins', formatMoney(s.payIns))}${row('- Pay-outs', formatMoney(s.payOuts))}
  ${row('Expected cash', formatMoney(r.expectedCash), true)}${r.countedCash != null ? row('Counted cash', formatMoney(r.countedCash), true) + row('Variance', (r.variance >= 0 ? '+' : '') + formatMoney(r.variance), true) : ''}
  ${s.varianceReason ? `<div>Reason: ${esc(s.varianceReason)}</div>` : ''}
  ${s.movements.length ? '<hr>' + s.movements.map((m) => row(`${m.kind === 'PayIn' ? 'IN ' : 'OUT'} ${m.reason}`, formatMoney(m.amount))).join('') : ''}
  <hr><div class="c">Signature: ____________________</div></body></html>`
}

function reportBytes(r: CashSessionReport, cfg: PosConfig | undefined) {
  const s = r.session
  const p = new EscPos(cfg?.paperWidthMm ?? 80)
  p.align('center').bold(true).line(cfg?.companyName ?? '').bold(false).line(cfg?.outletName ?? '').bold(true).line('CASHIER SHIFT REPORT').bold(false).align('left').rule()
  p.row('Session', s.number).row('Cashier', s.cashierName).row('Opened', formatDateTime(s.openedAt))
  if (s.closedAt) p.row('Closed', formatDateTime(s.closedAt))
  p.rule().row('Bills closed', String(r.ordersClosed)).row('Gross sales', formatMoney(r.grossSales)).row('Discounts', formatMoney(r.discounts)).row('Tax (incl.)', formatMoney(r.taxTotal)).rule()
  for (const m of r.byMethod) p.row(`${m.method} (${m.count})`, formatMoney(m.amount))
  p.rule().row(`Refunds (${r.refunds})`, '-' + formatMoney(r.refundTotal)).row(`Voids (${r.voids})`, formatMoney(r.voidTotal)).rule()
  p.row('Opening float', formatMoney(s.openingFloat)).row('+ Cash sales', formatMoney(s.cashSales)).row('- Cash refunds', formatMoney(s.cashRefunds)).row('+ Pay-ins', formatMoney(s.payIns)).row('- Pay-outs', formatMoney(s.payOuts))
  p.bold(true).row('Expected cash', formatMoney(r.expectedCash))
  if (r.countedCash != null) p.row('Counted cash', formatMoney(r.countedCash)).row('Variance', (r.variance >= 0 ? '+' : '') + formatMoney(r.variance))
  p.bold(false).feed(2).align('center').line('Signature: ________________').feed(3).cut()
  return p.build()
}

export async function printReport(r: CashSessionReport, cfg: PosConfig | undefined) {
  const target = parseTarget(cfg?.receiptPrinter)
  if (isDesktopApp() && target.kind !== 'browser') {
    try { await printBytes(target, reportBytes(r, cfg)); return } catch (e) { toast.error((e as Error).message) }
  }
  printHtml(reportHtml(r, cfg))
}

function CloseSessionDialog({ session, cfg, onClose, onClosed }: { session: CashSessionDto; cfg: PosConfig | undefined; onClose: () => void; onClosed: () => void }) {
  const qc = useQueryClient()
  const [counted, setCounted] = useState('')
  const [reason, setReason] = useState('')
  const [notes, setNotes] = useState('')
  const [report, setReport] = useState<CashSessionReport | null>(null)
  const preview = useQuery({ queryKey: ['cash-session-report', session.id], queryFn: () => get<CashSessionReport>(`/api/cash-sessions/${session.id}/report`) })
  // Sales still in the offline queue would be missing from the expected cash, so the count waits for them.
  const waiting = useSync((s) => s.pending)
  const conflicts = useSync((s) => s.conflicts)
  const m = useMutation({
    mutationFn: () => post<CashSessionReport>(`/api/cash-sessions/${session.id}/close`, { countedCash: Number(counted), varianceReason: reason || null, notes: notes || null }),
    onSuccess: (r) => { setReport(r); qc.invalidateQueries({ queryKey: ['cash-session'] }); qc.invalidateQueries({ queryKey: ['cash-sessions'] }) },
  })
  const expected = preview.data?.expectedCash
  const variance = expected != null && counted !== '' ? round2(Number(counted) - expected) : null
  return (
    <Dialog open onOpenChange={(o) => { if (!o) { if (report) onClosed(); else onClose() } }}>
      <DialogContent title={report ? `Session ${session.number} closed` : `Close session ${session.number}`} description={report ? undefined : 'Blind count: count every note and coin in the drawer, then enter the total.'}>
        {!report ? (
          <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); m.mutate() }}>
            <div className="grid grid-cols-2 gap-2 rounded-lg bg-muted p-3 text-sm">
              <div><div className="text-xs text-muted-foreground">Bills closed</div><div className="font-medium">{preview.data?.ordersClosed ?? '…'}</div></div>
              <div><div className="text-xs text-muted-foreground">Non-cash takings</div><div className="font-medium">{preview.data ? formatMoney(preview.data.byMethod.filter((x) => x.method !== 'Cash').reduce((s, x) => s + x.amount, 0)) : '…'}</div></div>
            </div>
            <Field label="Counted cash in drawer (GH₵)"><Input type="number" step="0.01" min={0} inputMode="decimal" value={counted} onChange={(e) => setCounted(e.target.value)} autoFocus required className="h-12 text-right text-xl tabular-nums" /></Field>
            {variance !== null && (
              <div className={`rounded-lg border p-3 text-sm ${Math.abs(variance) > 0.004 ? 'border-warning bg-warning/10' : 'border-success/40 bg-success/10'}`}>
                Expected {formatMoney(expected!)} · Variance <b>{variance >= 0 ? '+' : ''}{formatMoney(variance)}</b>{Math.abs(variance) > 0.004 && ' — give a reason below'}
              </div>
            )}
            <Field label="Variance reason"><Input value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Required when the variance is over the limit" /></Field>
            <Field label="Notes"><Textarea rows={2} value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
            {m.error && <ErrorBox error={m.error} />}
            {(waiting > 0 || conflicts > 0) && (
              <div className="rounded-lg border border-warning bg-warning/10 p-3 text-sm">
                {waiting > 0 ? `${waiting} offline sale step${waiting === 1 ? ' is' : 's are'} still waiting to reach the server. ` : ''}
                {conflicts > 0 ? `${conflicts} step${conflicts === 1 ? ' was' : 's were'} refused by the server. ` : ''}
                Sync before closing so the expected cash includes them. <Link to="/sync" className="font-medium underline">Open Sync</Link>
              </div>
            )}
            <DialogFooter><Button type="submit" variant="destructive" loading={m.isPending} disabled={waiting > 0}><Lock /> Close session</Button></DialogFooter>
          </form>
        ) : (
          <div className="space-y-3">
            <div className="grid grid-cols-3 gap-2 text-center text-sm">
              <div className="rounded-lg bg-muted p-3"><div className="text-xs text-muted-foreground">Expected</div><div className="font-semibold">{formatMoney(report.expectedCash)}</div></div>
              <div className="rounded-lg bg-muted p-3"><div className="text-xs text-muted-foreground">Counted</div><div className="font-semibold">{formatMoney(report.countedCash ?? 0)}</div></div>
              <div className={`rounded-lg p-3 ${Math.abs(report.variance) > 0.004 ? 'bg-warning/20' : 'bg-success/15'}`}><div className="text-xs text-muted-foreground">Variance</div><div className="font-semibold">{report.variance >= 0 ? '+' : ''}{formatMoney(report.variance)}</div></div>
            </div>
            <iframe title="report" srcDoc={reportHtml(report, cfg)} className="h-72 w-full rounded-lg border bg-white" />
            <DialogFooter>
              <Button variant="outline" onClick={() => printReport(report, cfg)}><Printer /> Print</Button>
              <Button onClick={onClosed}>Done</Button>
            </DialogFooter>
          </div>
        )}
      </DialogContent>
    </Dialog>
  )
}

/** Header control: shows the drawer state and offers pay in/out, open drawer, X report and close. */
export function DrawerMenu({ cfg, onSessionEnded }: { cfg: PosConfig | undefined; onSessionEnded: () => void }) {
  const has = useSession((s) => s.has)
  const session = useCashSession()
  const [openDlg, setOpenDlg] = useState(false)
  const [movement, setMovement] = useState<CashMovementKind | null>(null)
  const [closing, setClosing] = useState(false)
  const s = session.data
  const target = parseTarget(cfg?.receiptPrinter)
  const xReport = async () => {
    if (!s) return
    try { await printReport(await get<CashSessionReport>(`/api/cash-sessions/${s.id}/report`), cfg) } catch (e) { toast.error((e as Error).message) }
  }
  return (
    <>
      <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <Button variant={s ? 'ghost' : 'outline'} size="sm" className="gap-2"><Wallet className="!size-4" /><span className="hidden sm:inline">{s ? s.number : 'No drawer session'}</span>{!s && <Badge variant="warning" className="sm:hidden">!</Badge>}</Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end" className="w-60">
          {s ? (
            <>
              <DropdownMenuLabel>{s.number} · {s.cashierName} · float {formatMoney(s.openingFloat)}</DropdownMenuLabel>
              <DropdownMenuSeparator />
              <DropdownMenuItem onSelect={() => setMovement('PayIn')}><ArrowDownToLine /> Pay in</DropdownMenuItem>
              {has('sales.open_drawer') && <DropdownMenuItem onSelect={() => setMovement('PayOut')}><ArrowUpFromLine /> Pay out</DropdownMenuItem>}
              {has('sales.open_drawer') && isDesktopApp() && target.kind !== 'browser' && <DropdownMenuItem onSelect={() => openDrawer(target).catch((e) => toast.error(e.message))}><DoorOpen /> Open drawer</DropdownMenuItem>}
              <DropdownMenuItem onSelect={xReport}><Printer /> Print X report</DropdownMenuItem>
              <DropdownMenuSeparator />
              {has('sales.cash_session.close') && <DropdownMenuItem destructive onSelect={() => setClosing(true)}><Lock /> Close session</DropdownMenuItem>}
            </>
          ) : (
            <>
              <DropdownMenuLabel>Cash payments are disabled until a session is open.</DropdownMenuLabel>
              {has('sales.cash_session.open') && <DropdownMenuItem onSelect={() => setOpenDlg(true)}><Wallet /> Open session</DropdownMenuItem>}
            </>
          )}
        </DropdownMenuContent>
      </DropdownMenu>
      <OpenSessionDialog open={openDlg} onClose={() => setOpenDlg(false)} />
      {s && <MovementDialog session={s} kind={movement} onClose={() => setMovement(null)} />}
      {s && closing && <CloseSessionDialog session={s} cfg={cfg} onClose={() => setClosing(false)} onClosed={() => { setClosing(false); onSessionEnded() }} />}
    </>
  )
}
