import { useEffect, useRef, useState } from 'react'
import { formatMoney } from '@/lib/money'
import { logoSrc, useBranding } from '@/lib/branding'
import { lastDisplay, subscribeDisplay, type DisplayState } from '@/lib/hardware'

/**
 * Sprint 5.3 — the customer screen: a second window (on a second monitor) that follows the till on this computer.
 * It needs no sign-in and shows nothing but the current order, the total and the change.
 */
export function CustomerDisplayPage() {
  const b = useBranding()
  const [state, setState] = useState<DisplayState | null>(() => lastDisplay())
  const [now, setNow] = useState(() => new Date())
  const list = useRef<HTMLDivElement>(null)
  useEffect(() => subscribeDisplay(setState), [])
  useEffect(() => { const t = setInterval(() => setNow(new Date()), 30_000); return () => clearInterval(t) }, [])
  useEffect(() => { list.current?.scrollTo({ top: list.current.scrollHeight, behavior: 'smooth' }) }, [state])
  const brand = state?.brand || b.productName

  if (!state || state.kind === 'idle' || (state.kind === 'order' && state.lines.length === 0)) {
    return (
      <div className="flex h-dvh flex-col items-center justify-center gap-6 bg-background p-10 text-center">
        <img src={logoSrc(b)} alt="" className="h-32 w-32 rounded-2xl object-contain" />
        <div className="text-5xl font-semibold tracking-tight">{brand}</div>
        <div className="text-3xl text-muted-foreground">Akwaaba · Welcome</div>
        <div className="mt-6 text-xl tabular-nums text-muted-foreground">{now.toLocaleString('en-GH', { weekday: 'long', hour: '2-digit', minute: '2-digit' })}</div>
      </div>
    )
  }

  if (state.kind === 'paid') {
    return (
      <div className="flex h-dvh flex-col items-center justify-center gap-4 bg-background p-10 text-center">
        <div className="text-4xl font-semibold">Medaase · Thank you</div>
        <div className="mt-4 text-2xl text-muted-foreground">Total {formatMoney(state.total)} · Paid {formatMoney(state.paid)}</div>
        {state.change > 0 && (
          <div className="mt-6 rounded-3xl bg-accent px-16 py-10 text-accent-foreground">
            <div className="text-2xl">Your change</div>
            <div className="text-8xl font-bold tabular-nums">{formatMoney(state.change)}</div>
          </div>
        )}
      </div>
    )
  }

  return (
    <div className="grid h-dvh grid-cols-[1fr_minmax(22rem,36%)] bg-background">
      <div className="flex min-h-0 flex-col p-8">
        <div className="mb-6 flex items-center gap-4">
          <img src={logoSrc(b)} alt="" className="h-12 w-12 rounded-lg object-contain" />
          <div className="text-2xl font-semibold">{brand}</div>
        </div>
        <div ref={list} className="min-h-0 flex-1 overflow-y-auto">
          {state.lines.map((l, i) => (
            <div key={i} className="flex items-baseline gap-4 border-b py-4 text-2xl last:border-b-0">
              <span className="w-32 shrink-0 whitespace-nowrap tabular-nums text-muted-foreground">{Number.isInteger(l.qty) ? `${l.qty} ×` : `${l.qty.toFixed(3)} kg`}</span>
              <span className="min-w-0 flex-1 truncate">{l.name}</span>
              <span className="tabular-nums">{formatMoney(l.total)}</span>
            </div>
          ))}
        </div>
      </div>
      <div className="flex flex-col justify-end gap-3 bg-accent p-10 text-accent-foreground">
        <div className="flex justify-between text-xl opacity-80"><span>Subtotal</span><span className="tabular-nums">{formatMoney(state.subtotal)}</span></div>
        {state.discount > 0 && <div className="flex justify-between text-xl"><span>Discount</span><span className="tabular-nums">−{formatMoney(state.discount)}</span></div>}
        {state.tax > 0 && <div className="flex justify-between text-xl opacity-80"><span>Tax</span><span className="tabular-nums">{formatMoney(state.tax)}</span></div>}
        <div className="mt-4 text-2xl">Total</div>
        <div className="text-7xl font-bold tabular-nums leading-none">{formatMoney(state.total)}</div>
      </div>
    </div>
  )
}
