import { useEffect, useRef, useState } from 'react'
import { toast } from 'sonner'
import { Scale } from 'lucide-react'
import { formatMoney, round2 } from '@/lib/money'
import { poleRow, publishDisplay, readScale, showOnPole, type DisplayLine, type TerminalHardware } from '@/lib/hardware'
import { isDesktopApp } from '@/lib/printer'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import type { Product } from '@/features/catalogue/types'

/** Sprint 5.3 — weighs an item sold by the kilogram: from the till's scale, or typed in. */
export function WeighDialog({ product, pricePerKg, hardware, onClose, onConfirm }: {
  product: Product | null; pricePerKg: number; hardware?: TerminalHardware | null; onClose: () => void; onConfirm: (kg: number) => void
}) {
  const [kg, setKg] = useState('')
  const [reading, setReading] = useState(false)
  const [unsteady, setUnsteady] = useState(false)
  const canWeigh = isDesktopApp() ? !!hardware?.scalePort : 'serial' in navigator
  const weigh = async () => {
    setReading(true)
    try {
      const r = await readScale(hardware)
      setKg(r.kg.toFixed(3)); setUnsteady(!r.stable)
    } catch (e) { toast.error(e instanceof Error ? e.message : String(e)) } finally { setReading(false) }
  }
  const first = useRef<string | null>(null)
  useEffect(() => {
    if (!product) return
    setKg(''); setUnsteady(false)
    // Weigh straight away on the desktop app; Web Serial needs a tap first (the browser asks which port).
    if (isDesktopApp() && hardware?.scalePort && first.current !== product.id) { first.current = product.id; void weigh() }
  }, [product?.id]) // eslint-disable-line react-hooks/exhaustive-deps
  if (!product) return null
  const value = Number(kg)
  const ok = Number.isFinite(value) && value > 0 && value <= 1000
  return (
    <Dialog open onOpenChange={(o) => { if (!o) { first.current = null; onClose() } }}>
      <DialogContent title={product.name} description={`${formatMoney(pricePerKg)} per kg`}>
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); if (ok) { first.current = null; onConfirm(round2(value * 1000) / 1000) } }}>
          <div className="grid grid-cols-[1fr_auto] items-end gap-2">
            <Field label="Weight (kg)"><Input autoFocus inputMode="decimal" className="h-14 text-2xl tabular-nums" value={kg} onChange={(e) => { setKg(e.target.value); setUnsteady(false) }} placeholder="0.000" /></Field>
            {canWeigh && <Button type="button" variant="outline" className="h-14" onClick={weigh} loading={reading}><Scale /> Weigh</Button>}
          </div>
          {unsteady && <p className="text-sm text-warning">The scale was still settling. Weigh again once it is steady.</p>}
          <div className="rounded-xl bg-secondary p-4 text-center"><div className="text-xs text-muted-foreground">Price</div><div className="text-3xl font-semibold tabular-nums">{ok ? formatMoney(round2(value * pricePerKg)) : '—'}</div></div>
          <DialogFooter><Button type="submit" disabled={!ok}>Add to order</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

/** Keeps the customer screen and the pole display in step with the order on the till. */
export function useCustomerDisplay(brand: string, hardware: TerminalHardware | null | undefined, lines: DisplayLine[], totals: { subtotal: number; discountAmount: number; taxTotal: number; total: number }) {
  const key = JSON.stringify([lines, totals.total])
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null)
  useEffect(() => {
    if (lines.length === 0) publishDisplay({ kind: 'idle', brand })
    else publishDisplay({ kind: 'order', brand, lines, subtotal: totals.subtotal, discount: totals.discountAmount, tax: totals.taxTotal, total: totals.total })
    if (!hardware?.polePort) return
    if (timer.current) clearTimeout(timer.current)
    timer.current = setTimeout(() => {
      const last = lines[lines.length - 1]
      if (!last) void showOnPole(hardware, brand, 'Welcome')
      else void showOnPole(hardware, poleRow(last.name, formatMoney(last.total)), poleRow('TOTAL', formatMoney(totals.total)))
    }, 250)
  }, [key]) // eslint-disable-line react-hooks/exhaustive-deps
}

/** After payment: the total and the change, on both displays. */
export function showPaid(brand: string, hardware: TerminalHardware | null | undefined, total: number, paid: number, change: number) {
  publishDisplay({ kind: 'paid', brand, total, paid, change })
  void showOnPole(hardware, poleRow('TOTAL', formatMoney(total)), change > 0 ? poleRow('CHANGE', formatMoney(change)) : poleRow('PAID', formatMoney(paid)))
}
