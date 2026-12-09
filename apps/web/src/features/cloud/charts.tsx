import { useState } from 'react'

/**
 * Small single-series charts for the owners' pages: one hue (the theme's primary), thin rounded bars on a recessive baseline,
 * a hover readout per bar or point, and the figures also in a table on the same page. One measure per chart, never two axes.
 */
export interface Point { label: string; value: number; note?: string }

const W = 640

export function BarChart({ points, format, height = 160, label }: { points: Point[]; format: (v: number) => string; height?: number; label: string }) {
  const [hover, setHover] = useState<number | null>(null)
  if (points.length === 0) return <p className="py-8 text-center text-sm text-muted-foreground">No figures for these days yet.</p>
  const max = Math.max(...points.map((p) => p.value), 0)
  const min = Math.min(...points.map((p) => p.value), 0)
  const span = max - min || 1
  const pad = 18
  const h = height - pad
  const zero = pad / 2 + (max / span) * (h - pad / 2)
  const slot = W / points.length
  const bw = Math.max(2, Math.min(28, slot - 2))
  const shown = hover ?? points.length - 1
  return (
    <figure className="w-full">
      <div className="mb-1 flex items-baseline justify-between gap-2 text-sm" aria-live="polite">
        <span className="text-muted-foreground">{points[shown].label}{points[shown].note ? ` · ${points[shown].note}` : ''}</span>
        <span className="font-semibold tabular-nums">{format(points[shown].value)}</span>
      </div>
      <svg viewBox={`0 0 ${W} ${height}`} className="h-auto w-full" role="img" aria-label={label} onMouseLeave={() => setHover(null)}>
        <line x1={0} x2={W} y1={zero} y2={zero} className="stroke-border" strokeWidth={1} />
        {points.map((p, i) => {
          const y = p.value >= 0 ? zero - (p.value / span) * (h - pad / 2) : zero
          const bh = Math.max(p.value === 0 ? 0 : 1, Math.abs(p.value / span) * (h - pad / 2))
          const x = i * slot + (slot - bw) / 2
          return (
            <g key={i} onMouseEnter={() => setHover(i)} onFocus={() => setHover(i)} tabIndex={0} aria-label={`${p.label}: ${format(p.value)}`}>
              <rect x={i * slot} y={0} width={slot} height={height} fill="transparent" />
              <rect x={x} y={y} width={bw} height={bh} rx={Math.min(4, bw / 2)}
                className={p.value < 0 ? 'fill-destructive' : 'fill-primary'} opacity={hover === null || hover === i ? 1 : 0.45} />
            </g>
          )
        })}
      </svg>
      <div className="mt-1 flex justify-between text-xs text-muted-foreground"><span>{points[0].label}</span><span>{points[points.length - 1].label}</span></div>
    </figure>
  )
}

export function LineChart({ points, format, height = 140, max: fixedMax, label }: { points: Point[]; format: (v: number) => string; height?: number; max?: number; label: string }) {
  const [hover, setHover] = useState<number | null>(null)
  if (points.length === 0) return <p className="py-8 text-center text-sm text-muted-foreground">No figures for these days yet.</p>
  const max = fixedMax ?? Math.max(...points.map((p) => p.value), 1)
  const pad = 10
  const x = (i: number) => (points.length === 1 ? W / 2 : pad + (i * (W - 2 * pad)) / (points.length - 1))
  const y = (v: number) => pad + (1 - v / max) * (height - 2 * pad)
  const shown = hover ?? points.length - 1
  const slot = W / points.length
  return (
    <figure className="w-full">
      <div className="mb-1 flex items-baseline justify-between gap-2 text-sm" aria-live="polite">
        <span className="text-muted-foreground">{points[shown].label}</span>
        <span className="font-semibold tabular-nums">{format(points[shown].value)}</span>
      </div>
      <svg viewBox={`0 0 ${W} ${height}`} className="h-auto w-full" role="img" aria-label={label} onMouseLeave={() => setHover(null)}>
        <line x1={0} x2={W} y1={y(0)} y2={y(0)} className="stroke-border" strokeWidth={1} />
        <polyline points={points.map((p, i) => `${x(i)},${y(p.value)}`).join(' ')} fill="none" className="stroke-primary" strokeWidth={2} strokeLinejoin="round" strokeLinecap="round" />
        {hover !== null && <line x1={x(hover)} x2={x(hover)} y1={pad} y2={height - pad} className="stroke-muted-foreground" strokeWidth={1} strokeDasharray="3 3" />}
        <circle cx={x(shown)} cy={y(points[shown].value)} r={4} className="fill-primary stroke-background" strokeWidth={2} />
        {points.map((p, i) => (
          <rect key={i} x={i * slot} y={0} width={slot} height={height} fill="transparent" tabIndex={0} aria-label={`${p.label}: ${format(p.value)}`}
            onMouseEnter={() => setHover(i)} onFocus={() => setHover(i)} />
        ))}
      </svg>
      <div className="mt-1 flex justify-between text-xs text-muted-foreground"><span>{points[0].label}</span><span>{points[points.length - 1].label}</span></div>
    </figure>
  )
}

/** A strip of tiny bars for a property card: the last two weeks' takings, no axes. */
export function Spark({ values, label }: { values: number[]; label: string }) {
  if (values.length === 0) return null
  const max = Math.max(...values, 1)
  const w = 112, h = 28, slot = w / values.length, bw = Math.max(2, slot - 2)
  return (
    <svg viewBox={`0 0 ${w} ${h}`} className="h-7 w-28" role="img" aria-label={label}>
      {values.map((v, i) => {
        const bh = Math.max(v > 0 ? 1.5 : 0, (Math.max(v, 0) / max) * h)
        return <rect key={i} x={i * slot + (slot - bw) / 2} y={h - bh} width={bw} height={bh} rx={1} className="fill-primary" opacity={i === values.length - 1 ? 1 : 0.4} />
      })}
    </svg>
  )
}
