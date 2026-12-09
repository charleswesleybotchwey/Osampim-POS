import { useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { CheckCircle2, Copy, ExternalLink, Link2, RotateCcw, Smartphone, XCircle } from 'lucide-react'
import { toast } from 'sonner'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { Spinner } from '@/components/ui/page'
import { formatMoney, round2 } from '@/lib/money'
import { get, post } from '@/lib/api'
import { uuid, cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { QrImage } from '@/features/hr/shared'
import type { Charge, ChargeChannel, ChargePurpose, GatewayStatus } from './types'

/** Whether a gateway is set up and whether this user may still record mobile money by hand. */
export function useGateway() {
  const online = useSession((s) => s.online)
  return useQuery({ queryKey: ['pay-gateway'], enabled: online, staleTime: 60_000, queryFn: () => get<GatewayStatus>('/api/payments/gateway') })
}

/** The network a Ghana number belongs to by its prefix (ported numbers exist, so it stays editable). */
export function guessNetwork(phone: string): string | null {
  const d = phone.replace(/\D/g, '').replace(/^233/, '0')
  const local = d.length === 9 ? '0' + d : d
  if (local.length !== 10) return null
  const p = local.slice(0, 3)
  if (['024', '025', '053', '054', '055', '059'].includes(p)) return 'MTN'
  if (['020', '050'].includes(p)) return 'Telecel'
  if (['026', '027', '056', '057'].includes(p)) return 'AT'
  return null
}
export const NETWORK_LABEL: Record<string, string> = { MTN: 'MTN MoMo', Telecel: 'Telecel Cash', AT: 'AT Money' }
export const validPhone = (phone: string) => /^0[25]\d{8}$/.test(phone.replace(/\D/g, '').replace(/^233/, '0').replace(/^(\d{9})$/, '0$1'))

/**
 * Takes an electronic payment through the gateway: a prompt on the payer's phone (they approve with their PIN) or a payment link/QR
 * for card or mobile money on the provider's page. It waits for the provider to confirm — never for the payer's screenshot — and only
 * then hands the verified charge to the caller, which records it against the bill, deposit or folio.
 */
export function GatewayPrompt({ purpose, purposeId, purposeRef, amount, channel, defaultPhone, onPaid, busy }: {
  purpose: Exclude<ChargePurpose, 'OnlineBooking'>; purposeId: string; purposeRef: string; amount: number; channel: ChargeChannel; defaultPhone?: string | null
  onPaid: (c: Charge) => void; busy?: boolean
}) {
  const qc = useQueryClient()
  const gw = useGateway()
  const [phone, setPhone] = useState(defaultPhone ?? '')
  const [network, setNetwork] = useState('')
  const [otp, setOtp] = useState('')
  const [chargeId, setChargeId] = useState<string | null>(null)
  const handed = useRef<string | null>(null)
  const guessed = guessNetwork(phone)
  const net = network || guessed || ''

  const earlier = useQuery({ queryKey: ['pay-for', purpose, purposeId], enabled: !!purposeId && !chargeId, staleTime: 5_000,
    queryFn: () => get<Charge[]>(`/api/payments/charges/for/${purpose}/${purposeId}`) })
  const charge = useQuery({
    queryKey: ['pay-charge', chargeId], enabled: !!chargeId, queryFn: () => get<Charge>(`/api/payments/charges/${chargeId}`),
    refetchInterval: (q) => (q.state.data?.status === 'Pending' || !q.state.data ? 3_000 : false),
  })
  const start = useMutation({
    mutationFn: () => post<Charge>('/api/payments/charges', { id: uuid(), purpose, purposeId, purposeRef, amount: round2(amount), channel, phone: channel === 'MobileMoney' ? phone : null, network: channel === 'MobileMoney' ? net : null }),
    onSuccess: (c) => { qc.setQueryData(['pay-charge', c.id], c); setChargeId(c.id); setOtp('') },
    onError: (e) => toast.error(e.message),
  })
  const sendOtp = useMutation({
    mutationFn: () => post<Charge>(`/api/payments/charges/${chargeId}/otp`, { otp }),
    onSuccess: (c) => { qc.setQueryData(['pay-charge', c.id], c); setOtp('') }, onError: (e) => toast.error(e.message),
  })
  const c = charge.data
  useEffect(() => {
    if (c?.status === 'Succeeded' && !c.claimedBy && handed.current !== c.id) { handed.current = c.id; onPaid(c) }
  }, [c, onPaid])

  if (gw.data && !gw.data.enabled) return <div className="rounded-md border p-2 text-sm text-muted-foreground">No payment gateway is set up. Record the payment by hand.</div>
  const reset = () => { setChargeId(null); handed.current = null; qc.invalidateQueries({ queryKey: ['pay-for', purpose, purposeId] }) }
  const usable = (earlier.data ?? []).filter((x) => x.status === 'Succeeded' && !x.claimedBy)
  const waiting = (earlier.data ?? []).filter((x) => x.status === 'Pending' && x.channel === channel)

  if (c) {
    const done = c.status === 'Succeeded'
    const bad = c.status === 'Failed' || c.status === 'Expired'
    return (
      <div className={cn('space-y-2 rounded-lg border p-3 text-sm', done && 'border-success bg-success/10', bad && 'border-destructive/50')} aria-live="polite">
        <div className="flex items-start gap-2">
          {done ? <CheckCircle2 className="mt-0.5 h-5 w-5 shrink-0 text-success" /> : bad ? <XCircle className="mt-0.5 h-5 w-5 shrink-0 text-destructive" /> : <Spinner className="mt-0.5 h-5 w-5 shrink-0" />}
          <div className="min-w-0 flex-1">
            <div className="font-medium">
              {done ? `${formatMoney(c.amount)} received — verified with ${c.provider}`
                : bad ? (c.status === 'Expired' ? 'The payer did not approve in time' : 'The payment did not go through')
                : c.channel === 'MobileMoney' ? `Waiting for ${c.phoneMasked} to approve ${formatMoney(c.amount)}` : `Waiting for payment of ${formatMoney(c.amount)}`}
            </div>
            {c.message && !done && <div className="text-muted-foreground">{c.message}</div>}
            {done && <div className="text-muted-foreground">{c.network ? `${NETWORK_LABEL[c.network] ?? c.network} · ` : ''}Ref {c.providerReference}{busy ? ' · recording…' : ''}</div>}
            {!done && !bad && c.channel === 'MobileMoney' && !c.needsOtp && <div className="text-muted-foreground">Ask the payer to check their phone and enter their PIN.</div>}
          </div>
        </div>
        {c.needsOtp && (
          <div className="flex gap-2">
            <Input className="font-mono" inputMode="numeric" autoComplete="one-time-code" placeholder="Code the payer received" value={otp} onChange={(e) => setOtp(e.target.value.replace(/\D/g, '').slice(0, 8))}
              onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); if (otp.trim()) sendOtp.mutate() } }} />
            <Button type="button" variant="outline" loading={sendOtp.isPending} disabled={!otp.trim()} onClick={() => sendOtp.mutate()}>Send code</Button>
          </div>
        )}
        {c.channel === 'Link' && c.checkoutUrl && !done && !bad && (
          <div className="flex items-center gap-3">
            <QrImage text={c.checkoutUrl} className="h-32 w-32 shrink-0 rounded bg-white p-1" />
            <div className="space-y-2">
              <div className="text-muted-foreground">The payer scans this with their phone to pay by card or mobile money.</div>
              <div className="flex gap-2">
                <Button type="button" size="sm" variant="outline" onClick={() => { void navigator.clipboard?.writeText(c.checkoutUrl!); toast.success('Link copied') }}><Copy /> Copy link</Button>
                <Button type="button" size="sm" variant="outline" onClick={() => window.open(c.checkoutUrl!, '_blank', 'noopener')}><ExternalLink /> Open</Button>
              </div>
            </div>
          </div>
        )}
        <div className="flex gap-2">
          {!done && !bad && <Button type="button" size="sm" variant="outline" loading={charge.isFetching} onClick={() => charge.refetch()}>Check now</Button>}
          {bad && <Button type="button" size="sm" variant="outline" onClick={reset}><RotateCcw /> Try again</Button>}
          {!done && !bad && <Button type="button" size="sm" variant="ghost" onClick={reset}>Stop waiting</Button>}
        </div>
      </div>
    )
  }

  return (
    <div className="space-y-2">
      {usable.length > 0 && (
        <div className="space-y-1 rounded-md border border-success p-2 text-sm">
          <div className="font-medium">Already paid, not yet recorded</div>
          {usable.map((x) => (
            <Button key={x.id} type="button" size="sm" variant="outline" className="w-full justify-between" onClick={() => { handed.current = x.id; onPaid(x) }}>
              <span>{x.phoneMasked || x.provider} · {x.providerReference}</span><span className="tabular-nums">Use {formatMoney(x.amount)}</span>
            </Button>
          ))}
        </div>
      )}
      {waiting.map((x) => (
        <Button key={x.id} type="button" size="sm" variant="outline" className="w-full justify-between" onClick={() => setChargeId(x.id)}>
          <span>Still waiting: {x.phoneMasked || 'payment link'}</span><span className="tabular-nums">{formatMoney(x.amount)}</span>
        </Button>
      ))}
      {channel === 'MobileMoney' ? (
        // Not a <form>: this sits inside the desk's own forms, and a nested form would submit the outer one.
        <div className="grid grid-cols-[1fr_9rem] gap-2">
          <Input inputMode="tel" autoComplete="tel" placeholder="Payer's number, e.g. 024 123 4567" value={phone} onChange={(e) => setPhone(e.target.value)} aria-label="Payer's mobile money number"
            onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); if (validPhone(phone) && net && amount > 0) start.mutate() } }} />
          <Select value={net} onChange={(e) => setNetwork(e.target.value)} aria-label="Network">
            <option value="">Network…</option>
            {(gw.data?.networks ?? ['MTN', 'Telecel', 'AT']).map((n) => <option key={n} value={n}>{NETWORK_LABEL[n] ?? n}</option>)}
          </Select>
          <Button type="button" className="col-span-2" loading={start.isPending} disabled={!validPhone(phone) || !net || amount <= 0} onClick={() => start.mutate()}>
            <Smartphone /> Send prompt · {formatMoney(amount)}
          </Button>
        </div>
      ) : (
        <Button type="button" className="w-full" loading={start.isPending} disabled={amount <= 0} onClick={() => start.mutate()}><Link2 /> Show payment QR · {formatMoney(amount)}</Button>
      )}
    </div>
  )
}

/** Choice between the verified prompt and recording by hand (allowed unless the property requires the gateway, or for supervisors). */
export function MoMoModeSwitch({ manual, onChange }: { manual: boolean; onChange: (manual: boolean) => void }) {
  const gw = useGateway()
  if (!gw.data?.enabled || !gw.data.mobileMoney) return null
  return (
    <div className="flex gap-1 rounded-md bg-muted p-1 text-sm" role="group" aria-label="How to take mobile money">
      <button type="button" className={cn('flex-1 rounded px-2 py-1', !manual && 'bg-background font-medium shadow-sm')} onClick={() => onChange(false)}>Prompt to phone</button>
      {gw.data.manualMoMoAllowed && <button type="button" className={cn('flex-1 rounded px-2 py-1', manual && 'bg-background font-medium shadow-sm')} onClick={() => onChange(true)}>Record by hand</button>}
    </div>
  )
}
