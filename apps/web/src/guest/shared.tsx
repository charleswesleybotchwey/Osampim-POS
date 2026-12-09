import { useEffect, type ReactNode } from 'react'
import { formatMoney } from '@/lib/money'

export const money = (v: number, currency = 'GHS') => formatMoney(v, currency)
export const longDate = (iso: string) => new Date(iso + 'T12:00:00').toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' })
export const shortDate = (iso: string) => new Date(iso + 'T12:00:00').toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })
export const when = (iso: string) => new Date(iso).toLocaleString('en-GB', { weekday: 'short', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })
export const isoDay = (d: Date) => { const x = new Date(d); x.setMinutes(x.getMinutes() - x.getTimezoneOffset()); return x.toISOString().slice(0, 10) }
export const plusDays = (iso: string, n: number) => { const d = new Date(iso + 'T12:00:00'); d.setDate(d.getDate() + n); return isoDay(d) }

/** The page frame: the hotel's own colour, applied to buttons, links and focus rings. */
export function GuestShell({ accent, children }: { accent?: string | null; children: ReactNode }) {
  const brand = accent && /^#[0-9a-fA-F]{6}$/.test(accent) ? accent : null
  useEffect(() => {
    const root = document.documentElement
    if (brand) root.style.setProperty('--brand', brand); else root.style.removeProperty('--brand')
    document.querySelector('meta[name="theme-color"]')?.setAttribute('content', brand ?? '#1f6f5c')
  }, [brand])
  return <div className="guest">{children}</div>
}

export function NotFound({ title, text }: { title: string; text: string }) {
  return (
    <GuestShell>
      <main className="mx-auto flex min-h-dvh max-w-md flex-col justify-center px-6">
        <h1 className="display text-3xl">{title}</h1>
        <p className="mt-3 text-muted-foreground">{text}</p>
      </main>
    </GuestShell>
  )
}

export function Stepper({ value, min = 0, max, onChange, label }: { value: number; min?: number; max: number; onChange: (v: number) => void; label: string }) {
  return (
    <div className="inline-flex items-center rounded-full border border-input" role="group" aria-label={label}>
      <button type="button" className="h-9 w-9 rounded-l-full text-lg disabled:opacity-30" disabled={value <= min} onClick={() => onChange(value - 1)} aria-label={`Fewer ${label}`}>−</button>
      <span className="w-7 text-center tabular-nums" aria-live="polite">{value}</span>
      <button type="button" className="h-9 w-9 rounded-r-full text-lg disabled:opacity-30" disabled={value >= max} onClick={() => onChange(value + 1)} aria-label={`More ${label}`}>+</button>
    </div>
  )
}
