import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { CheckCircle2, CreditCard, Smartphone, XCircle } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import type { PublicCharge, PublicPayOptions } from '@/features/online/types'
import { pget, ppost, remember } from './api'
import { money } from './shared'

const NETWORKS: Record<string, string> = { MTN: 'MTN MoMo', Telecel: 'Telecel Cash', AT: 'AT Money' }
function guess(phone: string) {
  const d = phone.replace(/\D/g, '').replace(/^233/, '0')
  const p = (d.length === 9 ? '0' + d : d).slice(0, 3)
  return ['024', '025', '053', '054', '055', '059'].includes(p) ? 'MTN' : ['020', '050'].includes(p) ? 'Telecel' : ['026', '027', '056', '057'].includes(p) ? 'AT' : ''
}
const okPhone = (phone: string) => /^0[25]\d{8}$/.test(phone.replace(/\D/g, '').replace(/^233/, '0').replace(/^(\d{9})$/, '0$1'))

/**
 * The guest pays the deposit from their booking page: a prompt to their mobile money phone, or the gateway's card page.
 * The booking is confirmed only when the gateway confirms the money — the page just waits and shows what the gateway says.
 */
export function PayDeposit({ token, pay, currency, base = `/bookings/${token}`, refresh = ['booking', token] }: {
  token: string; pay: PublicPayOptions; currency: string
  /** The public path the payment hangs off (a booking by default; a stay page passes /stay/{token}). */
  base?: string
  /** The query to reload once the money arrives. */
  refresh?: unknown[]
}) {
  const qc = useQueryClient()
  const key = `osp-pay-${base}`
  const [tab, setTab] = useState<'momo' | 'card'>(pay.mobileMoney ? 'momo' : 'card')
  const [phone, setPhone] = useState('')
  const [network, setNetwork] = useState('')
  const [otp, setOtp] = useState('')
  const [chargeId, setChargeId] = useState<string | null>(() => remember<string>(key))
  const net = network || guess(phone)

  const charge = useQuery({
    queryKey: ['pay', base, chargeId], enabled: !!chargeId, queryFn: () => pget<PublicCharge>(`${base}/pay/${chargeId}`),
    refetchInterval: (q) => (!q.state.data || q.state.data.status === 'Pending' ? 3_000 : false), retry: false,
  })
  const start = useMutation({
    mutationFn: (channel: 'MobileMoney' | 'Link') => ppost<PublicCharge>(`${base}/pay`, { channel, phone: channel === 'MobileMoney' ? phone : null, network: channel === 'MobileMoney' ? net : null }),
    onSuccess: (c) => {
      remember(key, c.id); setChargeId(c.id); qc.setQueryData(['pay', base, c.id], c)
      if (c.checkoutUrl && c.status === 'Pending') window.location.assign(c.checkoutUrl)   // the gateway's own payment page; it sends the guest back here
    },
  })
  const sendOtp = useMutation({
    mutationFn: () => ppost<PublicCharge>(`${base}/pay/${chargeId}/otp`, { otp }),
    onSuccess: (c) => { qc.setQueryData(['pay', base, c.id], c); setOtp('') },
  })
  const c = charge.data
  useEffect(() => {
    if (c?.status === 'Succeeded') { remember(key, ''); void qc.invalidateQueries({ queryKey: refresh }) }
  }, [c?.status, key, qc])
  useEffect(() => { if (charge.error) { remember(key, ''); setChargeId(null) } }, [charge.error, key])

  const again = () => { remember(key, ''); setChargeId(null); start.reset() }
  if (c && c.status !== 'Pending') {
    const ok = c.status === 'Succeeded'
    return (
      <div className="mt-4 flex items-start gap-3 rounded-xl border border-border p-4" aria-live="polite">
        {ok ? <CheckCircle2 className="h-6 w-6 shrink-0 brand-text" /> : <XCircle className="h-6 w-6 shrink-0 text-destructive" />}
        <div>
          <p className="font-medium">{ok ? `${money(c.amount, currency)} received. Thank you!` : c.status === 'Expired' ? 'The payment was not approved in time.' : 'The payment did not go through.'}</p>
          {!ok && c.message && <p className="text-sm text-muted-foreground">{c.message}</p>}
          {!ok && <Button className="mt-3" variant="outline" onClick={again}>Try again</Button>}
        </div>
      </div>
    )
  }
  if (c) {
    return (
      <div className="mt-4 space-y-3 rounded-xl border border-border p-4" aria-live="polite">
        <p className="font-medium">{c.phoneMasked ? `Check your phone (${c.phoneMasked}) and approve ${money(c.amount, currency)} with your PIN.` : `Waiting for your payment of ${money(c.amount, currency)}.`}</p>
        {c.message && <p className="text-sm text-muted-foreground">{c.message}</p>}
        {c.needsOtp && (
          <form className="flex gap-2" onSubmit={(e) => { e.preventDefault(); if (otp) sendOtp.mutate() }}>
            <Input inputMode="numeric" autoComplete="one-time-code" placeholder="Code sent to your phone" value={otp} onChange={(e) => setOtp(e.target.value.replace(/\D/g, '').slice(0, 8))} aria-label="One-time code" />
            <Button type="submit" loading={sendOtp.isPending} disabled={!otp}>Send</Button>
          </form>
        )}
        {sendOtp.error && <p className="text-sm text-destructive">{sendOtp.error.message}</p>}
        {c.checkoutUrl && <Button variant="outline" onClick={() => window.location.assign(c.checkoutUrl!)}>Open the payment page again</Button>}
        <button className="text-sm text-muted-foreground underline underline-offset-2" onClick={again}>Use another way to pay</button>
      </div>
    )
  }
  return (
    <div className="mt-4 space-y-3">
      {pay.mobileMoney && pay.card && (
        <div className="flex gap-1 rounded-full border border-border p-1 text-sm" role="tablist" aria-label="How to pay">
          <button role="tab" aria-selected={tab === 'momo'} className={`flex-1 rounded-full px-3 py-1.5 ${tab === 'momo' ? 'brand-bg font-medium' : ''}`} onClick={() => setTab('momo')}>Mobile money</button>
          <button role="tab" aria-selected={tab === 'card'} className={`flex-1 rounded-full px-3 py-1.5 ${tab === 'card' ? 'brand-bg font-medium' : ''}`} onClick={() => setTab('card')}>Card</button>
        </div>
      )}
      {tab === 'momo' ? (
        <form className="grid gap-2 sm:grid-cols-[1fr_10rem]" onSubmit={(e) => { e.preventDefault(); if (okPhone(phone) && net) start.mutate('MobileMoney') }}>
          <Input inputMode="tel" autoComplete="tel" placeholder="Your mobile money number" value={phone} onChange={(e) => setPhone(e.target.value)} aria-label="Mobile money number" />
          <Select value={net} onChange={(e) => setNetwork(e.target.value)} aria-label="Network">
            <option value="">Network…</option>
            {pay.networks.map((n) => <option key={n} value={n}>{NETWORKS[n] ?? n}</option>)}
          </Select>
          <Button type="submit" className="sm:col-span-2" loading={start.isPending} disabled={!okPhone(phone) || !net}><Smartphone /> Pay {money(pay.amountDue, currency)}</Button>
        </form>
      ) : (
        <Button className="w-full" loading={start.isPending} onClick={() => start.mutate('Link')}><CreditCard /> Pay {money(pay.amountDue, currency)} by card</Button>
      )}
      {start.error && <p className="text-sm text-destructive">{start.error.message}</p>}
    </div>
  )
}
