import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Gift, Plus, Printer, Ticket } from 'lucide-react'
import { get, post, put } from '@/lib/api'
import { cn, uuid } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PageHeader, Loading, ErrorBox } from '@/components/ui/page'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Input, Select } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { Table, THead, TBody, TR, TH, TD, EmptyRow } from '@/components/ui/table'
import { GuestLine, GuestPicker, addDays, fmtDate, fmtWhen, money, todayIso } from './shared'
import type { Account, Coupon, DiscountKind, GuestCard, Voucher, VoucherKind, VoucherStatus } from './types'

const STATUS_V: Record<VoucherStatus, 'success' | 'outline' | 'secondary' | 'destructive'> = { Active: 'success', Redeemed: 'secondary', Expired: 'outline', Cancelled: 'destructive' }

export function VouchersPage() {
  const has = useSession((s) => s.has)
  const [status, setStatus] = useState<VoucherStatus | ''>('Active'); const [search, setSearch] = useState('')
  const [issue, setIssue] = useState(false); const [view, setView] = useState<Voucher | null>(null)
  const [coupon, setCoupon] = useState<Coupon | 'new' | null>(null)
  const vouchers = useQuery({ queryKey: ['crm-vouchers', status, search], queryFn: () => get<Voucher[]>(`/api/crm/vouchers?${new URLSearchParams({ ...(status ? { status } : {}), ...(search ? { search } : {}) })}`) })
  const coupons = useQuery({ queryKey: ['crm-coupons'], queryFn: () => get<Coupon[]>('/api/crm/coupons') })
  const outstanding = (vouchers.data ?? []).filter((v) => v.status === 'Active').reduce((s, v) => s + v.balance, 0)
  return (
    <>
      <PageHeader title="Vouchers & coupons" description="Gift vouchers are sold for money; promotional ones are given away. Both are paid with at the till by code. Coupons are discount codes for bills."
        actions={has('crm.loyalty.manage') && <><Button variant="outline" onClick={() => setCoupon('new')}><Ticket /> Coupon</Button><Button onClick={() => setIssue(true)}><Gift /> Voucher</Button></>} />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <Select className="h-9 w-40" value={status} onChange={(e) => setStatus(e.target.value as VoucherStatus | '')}><option value="">All vouchers</option>{(['Active', 'Redeemed', 'Expired', 'Cancelled'] as const).map((s) => <option key={s}>{s}</option>)}</Select>
        <Input className="h-9 w-60" placeholder="Code or holder" value={search} onChange={(e) => setSearch(e.target.value)} />
        {status === 'Active' && <span className="ml-auto text-sm text-muted-foreground">Outstanding <b className="tabular-nums text-foreground">{money(outstanding)}</b></span>}
      </div>
      {vouchers.isLoading ? <Loading /> : vouchers.error ? <ErrorBox error={vouchers.error} /> : (
        <Table>
          <THead><TR><TH>Code</TH><TH>Kind</TH><TH>Holder</TH><TH className="text-right">Value</TH><TH className="text-right">Left</TH><TH>Expires</TH><TH>Status</TH></TR></THead>
          <TBody>
            {vouchers.data!.length === 0 && <EmptyRow colSpan={7}>No vouchers.</EmptyRow>}
            {vouchers.data!.map((v) => (
              <TR key={v.id} className="cursor-pointer" onClick={() => setView(v)}>
                <TD className="font-mono">{v.code}</TD><TD>{v.kind}</TD><TD className="text-sm">{v.issuedToName ?? '—'}</TD>
                <TD className="text-right tabular-nums">{money(v.value)}</TD><TD className="text-right tabular-nums font-medium">{money(v.balance)}</TD><TD className="text-sm">{fmtDate(v.expiresOn)}</TD>
                <TD><Badge variant={STATUS_V[v.status]}>{v.status}</Badge></TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      <h3 className="mb-2 mt-6 font-semibold">Coupons</h3>
      {coupons.isLoading ? <Loading /> : (
        <Table>
          <THead><TR><TH>Code</TH><TH>Offer</TH><TH>Conditions</TH><TH>Valid</TH><TH className="text-right">Used</TH><TH className="text-right">Discount given</TH></TR></THead>
          <TBody>
            {(coupons.data ?? []).length === 0 && <EmptyRow colSpan={6}>No coupons.</EmptyRow>}
            {(coupons.data ?? []).map((c) => (
              <TR key={c.id} className={cn(has('crm.loyalty.manage') && 'cursor-pointer', !c.isActive && 'opacity-50')} onClick={() => has('crm.loyalty.manage') && setCoupon(c)}>
                <TD className="font-mono font-medium">{c.code}</TD>
                <TD className="text-sm">{c.description}<div className="text-xs text-muted-foreground">{c.discountType === 'Percent' ? `${c.discountValue}% off${c.maxDiscount ? ` (up to ${money(c.maxDiscount)})` : ''}` : `${money(c.discountValue)} off`}</div></TD>
                <TD className="text-xs text-muted-foreground">{[c.minSpend > 0 && `bill from ${money(c.minSpend)}`, c.perGuestLimit && `${c.perGuestLimit}× per guest`, c.usageLimit && `${c.usageLimit} uses`, c.membersOnly && 'members only'].filter(Boolean).join(' · ') || 'none'}</TD>
                <TD className="text-sm">{c.validFrom || c.validTo ? `${c.validFrom ? fmtDate(c.validFrom) : '…'} – ${c.validTo ? fmtDate(c.validTo) : '…'}` : 'always'}</TD>
                <TD className="text-right">{c.uses}{c.usageLimit ? ` / ${c.usageLimit}` : ''}</TD><TD className="text-right tabular-nums">{money(c.discountGiven)}</TD>
              </TR>
            ))}
          </TBody>
        </Table>
      )}
      {issue && <IssueDialog onClose={() => setIssue(false)} />}
      {view && <VoucherDialog v={view} onClose={() => setView(null)} />}
      {coupon && <CouponDialog c={coupon === 'new' ? null : coupon} onClose={() => setCoupon(null)} />}
    </>
  )
}

const useAccounts = (enabled: boolean) => useQuery({ queryKey: ['crm-accounts'], enabled, queryFn: () => get<Account[]>('/api/crm/accounts'), staleTime: 5 * 60_000 })

function IssueDialog({ onClose }: { onClose: () => void }) {
  const qc = useQueryClient()
  const accounts = useAccounts(true)
  const [id] = useState(uuid())
  const [f, setF] = useState({ kind: 'Gift' as VoucherKind, value: '200', price: '200', accountId: '', name: '', expiresOn: addDays(todayIso(), 365), note: '' })
  const [guest, setGuest] = useState<GuestCard | null>(null); const [pick, setPick] = useState(false)
  const save = useMutation({
    mutationFn: () => post<Voucher>('/api/crm/vouchers', { id, kind: f.kind, value: Number(f.value), price: f.kind === 'Gift' ? Number(f.price) : 0, paidFromAccountId: f.kind === 'Gift' ? f.accountId || null : null,
      guestId: guest?.id ?? null, issuedToName: guest ? null : f.name || null, expiresOn: f.expiresOn || null, note: f.note || null }),
    onSuccess: (v) => { toast.success(`Voucher ${v.code} issued`); qc.invalidateQueries({ queryKey: ['crm-vouchers'] }); printVoucher(v); onClose() }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Issue a voucher">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid grid-cols-2 gap-2">{(['Gift', 'Promotional'] as const).map((k) => <Button key={k} type="button" variant={f.kind === k ? 'accent' : 'outline'} onClick={() => setF({ ...f, kind: k })}>{k === 'Gift' ? 'Gift (sold)' : 'Promotional (free)'}</Button>)}</div>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Value (GH₵)"><Input required type="number" min={1} step="0.01" value={f.value} onChange={(e) => setF({ ...f, value: e.target.value, price: f.kind === 'Gift' && f.price === f.value ? e.target.value : f.price })} /></Field>
            {f.kind === 'Gift' && <Field label="Paid (GH₵)" hint="Less than the value = a discounted voucher"><Input required type="number" min={0.01} step="0.01" value={f.price} onChange={(e) => setF({ ...f, price: e.target.value })} /></Field>}
          </div>
          {f.kind === 'Gift' && <Field label="Money received into"><Select required value={f.accountId} onChange={(e) => setF({ ...f, accountId: e.target.value })}><option value="">Choose…</option>{accounts.data?.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</Select></Field>}
          <Field label="For">{guest ? <GuestLine g={guest} onClear={() => setGuest(null)} /> : (
            <div className="flex gap-2"><Input placeholder="Name on the voucher" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /><Button type="button" variant="outline" onClick={() => setPick(true)}>Guest…</Button></div>)}</Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Expires"><Input type="date" value={f.expiresOn} onChange={(e) => setF({ ...f, expiresOn: e.target.value })} /></Field>
            <Field label="Note"><Input value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} /></Field>
          </div>
          <DialogFooter><Button type="submit" loading={save.isPending}><Gift /> Issue and print</Button></DialogFooter>
        </form>
        <GuestPicker open={pick} onClose={() => setPick(false)} onPick={setGuest} allowCreate={false} />
      </DialogContent>
    </Dialog>
  )
}

function VoucherDialog({ v, onClose }: { v: Voucher; onClose: () => void }) {
  const qc = useQueryClient()
  const has = useSession((s) => s.has)
  const accounts = useAccounts(v.price > 0 && v.status === 'Active')
  const [reason, setReason] = useState(''); const [acc, setAcc] = useState('')
  const cancel = useMutation({ mutationFn: () => post<Voucher>(`/api/crm/vouchers/${v.id}/cancel`, { reason, refundFromAccountId: acc || null }),
    onSuccess: () => { toast.success('Voucher cancelled'); qc.invalidateQueries({ queryKey: ['crm-vouchers'] }); onClose() }, onError: (e) => toast.error(e.message) })
  const unused = v.status === 'Active' && v.balance === v.value
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={v.code}>
        <div className="space-y-3 text-sm">
          <div className="flex flex-wrap gap-2"><Badge variant={STATUS_V[v.status]}>{v.status}</Badge><Badge variant="outline">{v.kind}</Badge>{v.issuedToName && <span>for <b>{v.issuedToName}</b></span>}</div>
          <div>{money(v.balance)} left of {money(v.value)}{v.price > 0 && v.price !== v.value ? ` (sold for ${money(v.price)})` : ''} · expires {fmtDate(v.expiresOn)}</div>
          <div className="text-muted-foreground">Issued {fmtWhen(v.issuedAt)} by {v.issuedByName}{v.note ? ` · ${v.note}` : ''}{v.cancelReason ? ` · cancelled: ${v.cancelReason}` : ''}</div>
          {v.uses.length > 0 && <div className="divide-y rounded-md border">{v.uses.map((u) => <div key={u.id} className={cn('flex justify-between px-3 py-1.5', u.reversed && 'line-through opacity-60')}><span>{u.reference} · {fmtWhen(u.at)}</span><span className="tabular-nums">{money(u.amount)}</span></div>)}</div>}
          <Button variant="outline" size="sm" onClick={() => printVoucher(v)}><Printer /> Print</Button>
          {has('crm.loyalty.manage') && unused && (
            <form className="space-y-2 border-t pt-3" onSubmit={(e) => { e.preventDefault(); cancel.mutate() }}>
              <Field label="Cancel — reason"><Input required value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
              {v.price > 0 && <Field label="Refund the buyer from"><Select required value={acc} onChange={(e) => setAcc(e.target.value)}><option value="">Choose…</option>{accounts.data?.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</Select></Field>}
              <DialogFooter><Button type="submit" variant="destructive" loading={cancel.isPending}>Cancel voucher</Button></DialogFooter>
            </form>
          )}
        </div>
      </DialogContent>
    </Dialog>
  )
}

function CouponDialog({ c, onClose }: { c: Coupon | null; onClose: () => void }) {
  const qc = useQueryClient()
  const [f, setF] = useState({ code: c?.code ?? '', description: c?.description ?? '', discountType: (c?.discountType ?? 'Percent') as DiscountKind, discountValue: String(c?.discountValue ?? 10), minSpend: String(c?.minSpend ?? 0),
    maxDiscount: c?.maxDiscount != null ? String(c.maxDiscount) : '', validFrom: c?.validFrom ?? '', validTo: c?.validTo ?? '', usageLimit: c?.usageLimit != null ? String(c.usageLimit) : '',
    perGuestLimit: c?.perGuestLimit != null ? String(c.perGuestLimit) : '', membersOnly: c?.membersOnly ?? false, isActive: c?.isActive ?? true })
  const n = (s: string) => (s.trim() === '' ? null : Number(s))
  const save = useMutation({
    mutationFn: () => { const body = { ...f, discountValue: Number(f.discountValue), minSpend: Number(f.minSpend) || 0, maxDiscount: n(f.maxDiscount), validFrom: f.validFrom || null, validTo: f.validTo || null, usageLimit: n(f.usageLimit), perGuestLimit: n(f.perGuestLimit) }
      return c ? put(`/api/crm/coupons/${c.id}`, body) : post('/api/crm/coupons', body) },
    onSuccess: () => { toast.success('Coupon saved'); qc.invalidateQueries({ queryKey: ['crm-coupons'] }); onClose() }, onError: (e) => toast.error(e.message),
  })
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title={c ? `Coupon ${c.code}` : 'New coupon'} className="max-w-xl">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <div className="grid gap-3 sm:grid-cols-[10rem_1fr]">
            <Field label="Code"><Input required className="font-mono uppercase" value={f.code} onChange={(e) => setF({ ...f, code: e.target.value.toUpperCase().replace(/\s/g, '') })} /></Field>
            <Field label="Offer (shown on the bill)"><Input required value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} /></Field>
          </div>
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Discount"><Select value={f.discountType} onChange={(e) => setF({ ...f, discountType: e.target.value as DiscountKind })}><option value="Percent">Percent</option><option value="Amount">Amount (GH₵)</option></Select></Field>
            <Field label={f.discountType === 'Percent' ? '%' : 'GH₵'}><Input required type="number" min={0.01} step="0.01" value={f.discountValue} onChange={(e) => setF({ ...f, discountValue: e.target.value })} /></Field>
            {f.discountType === 'Percent' && <Field label="At most (GH₵)"><Input type="number" min={0} step="0.01" placeholder="No cap" value={f.maxDiscount} onChange={(e) => setF({ ...f, maxDiscount: e.target.value })} /></Field>}
          </div>
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Bill from (GH₵)"><Input type="number" min={0} step="0.01" value={f.minSpend} onChange={(e) => setF({ ...f, minSpend: e.target.value })} /></Field>
            <Field label="Uses in total"><Input type="number" min={1} placeholder="Unlimited" value={f.usageLimit} onChange={(e) => setF({ ...f, usageLimit: e.target.value })} /></Field>
            <Field label="Uses per guest"><Input type="number" min={1} placeholder="Unlimited" value={f.perGuestLimit} onChange={(e) => setF({ ...f, perGuestLimit: e.target.value })} /></Field>
          </div>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Valid from"><Input type="date" value={f.validFrom} onChange={(e) => setF({ ...f, validFrom: e.target.value })} /></Field>
            <Field label="Valid to"><Input type="date" value={f.validTo} onChange={(e) => setF({ ...f, validTo: e.target.value })} /></Field>
          </div>
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.membersOnly} onChange={(e) => setF({ ...f, membersOnly: e.target.checked })} /> Loyalty members only</label>
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} /> Active</label>
          <DialogFooter><Button type="submit" loading={save.isPending}><Plus /> Save</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

export function printVoucher(v: Voucher, hotel = 'Osampim') {
  const esc = (s: string) => s.replace(/[&<>"]/g, (ch) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[ch]!))
  const w = window.open('', '_blank', 'width=640,height=420')
  if (!w) return
  w.document.write(`<!doctype html><html><head><meta charset="utf-8"><title>${esc(v.code)}</title><style>
    @page { size: A6 landscape; margin: 8mm } body { font-family: system-ui, sans-serif; color: #111 } .b { border: 2px dashed #999; border-radius: 4mm; padding: 6mm; text-align: center }
    h1 { margin: 0 0 2mm; font-size: 14pt } .v { font-size: 26pt; font-weight: 700; margin: 3mm 0 } .c { font: 600 16pt ui-monospace, monospace; letter-spacing: .1em } .s { color: #555; font-size: 9pt; margin-top: 3mm }
  </style></head><body><div class="b"><h1>${esc(hotel)} — ${v.kind === 'Gift' ? 'Gift voucher' : 'Voucher'}</h1>${v.issuedToName ? `<div>for ${esc(v.issuedToName)}</div>` : ''}
  <div class="v">GH₵${v.value.toFixed(2)}</div><div class="c">${esc(v.code)}</div>
  <div class="s">${v.expiresOn ? `Valid until ${esc(fmtDate(v.expiresOn))}. ` : ''}Use at any of our outlets; part use leaves the balance on the voucher. Not exchangeable for cash.</div></div>
  <script>window.onload=()=>{window.print()}</script></body></html>`)
  w.document.close()
}
