import { useEffect, useMemo, useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { toast } from 'sonner'
import { Search } from 'lucide-react'
import { post } from '@/lib/api'
import { getHub } from '@/lib/signalr'
import { Button } from '@/components/ui/button'
import { Input, Select, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogFooter } from '@/components/ui/dialog'
import { cn } from '@/lib/utils'
import type { Product } from '@/features/catalogue/types'

const KINDS = [{ v: 'Breakage', l: 'Breakage' }, { v: 'Wastage', l: 'Wastage / spillage' }, { v: 'Damage', l: 'Damaged' }, { v: 'Expiry', l: 'Expired' }]
const uuid = () => crypto.randomUUID()

/** Write off a sellable item (dropped cocktail, broken bottle, burnt plate): its recipe comes out of this outlet's stock with a reason. */
export function WastageDialog({ open, outletId, products, onClose }: { open: boolean; outletId: string | null; products: Product[]; onClose: () => void }) {
  const [search, setSearch] = useState(''); const [product, setProduct] = useState<Product | null>(null)
  const [qty, setQty] = useState(1); const [kind, setKind] = useState('Breakage'); const [reason, setReason] = useState('')
  const [id, setId] = useState(uuid)
  useEffect(() => { if (open) { setSearch(''); setProduct(null); setQty(1); setKind('Breakage'); setReason(''); setId(uuid()) } }, [open])
  const matches = useMemo(() => {
    const s = search.trim().toLowerCase()
    return s ? products.filter((p) => p.name.toLowerCase().includes(s) || p.sku.toLowerCase().includes(s)).slice(0, 8) : []
  }, [search, products])
  const save = useMutation({
    mutationFn: () => post('/api/inventory/wastage', { id, outletId, productId: product!.id, productName: product!.name, qty, kind, reason: reason.trim() }),
    onSuccess: () => { toast.success(`${qty} × ${product!.name} written off`); onClose() },
    onError: (e) => toast.error(e.message),
  })
  if (!open) return null
  return (
    <Dialog open onOpenChange={(o) => !o && onClose()}>
      <DialogContent title="Record wastage">
        <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); if (product && reason.trim() && qty > 0) save.mutate() }}>
          {product ? (
            <div className="flex items-center justify-between rounded-md border bg-secondary px-3 py-2 text-sm"><b>{product.name}</b><button type="button" className="text-xs underline" onClick={() => setProduct(null)}>change</button></div>
          ) : (
            <Field label="Item">
              <div className="relative">
                <Search className="absolute left-3 top-3 h-4 w-4 text-muted-foreground" />
                <Input className="pl-9" autoFocus placeholder="Search the menu" value={search} onChange={(e) => setSearch(e.target.value)} />
              </div>
              {matches.length > 0 && (
                <div className="mt-1 divide-y rounded-md border">
                  {matches.map((p) => <button type="button" key={p.id} className="block w-full px-3 py-2 text-left text-sm hover:bg-secondary" onClick={() => setProduct(p)}>{p.name}</button>)}
                </div>
              )}
            </Field>
          )}
          <div className="grid grid-cols-2 gap-3">
            <Field label="Quantity"><Input type="number" min={0.01} step="any" value={qty} onChange={(e) => setQty(Number(e.target.value))} /></Field>
            <Field label="Type"><Select value={kind} onChange={(e) => setKind(e.target.value)}>{KINDS.map((k) => <option key={k.v} value={k.v}>{k.l}</option>)}</Select></Field>
          </div>
          <Field label="What happened?"><Textarea rows={2} value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Dropped tray at table 4" /></Field>
          <p className="text-xs text-muted-foreground">Only items with a recipe or a linked stock item can be written off here. The loss is logged against you on the staff report.</p>
          <DialogFooter><Button type="submit" loading={save.isPending} disabled={!product || !reason.trim() || qty <= 0}>Write off</Button></DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

/** Small "sent / n new" marker for a cart line. */
export function SentMark({ qty, sent, station }: { qty: number; sent: number; station?: string | null }) {
  if (!station) return null
  const pending = qty - sent
  return (
    <span className={cn('ml-1.5 rounded px-1 text-[10px] font-medium uppercase', pending <= 0 ? 'bg-success/15 text-success' : sent > 0 ? 'bg-warning/20' : 'bg-secondary text-muted-foreground')}>
      {pending <= 0 ? 'sent' : sent > 0 ? `+${pending} new` : 'not sent'}
    </span>
  )
}

/** Waiter's heads-up when the kitchen or bar marks one of their tickets ready. */
export function useKitchenReady(enabled: boolean) {
  useEffect(() => {
    if (!enabled) return
    const hub = getHub()
    const onReady = (t: { number: string; orderNumber: string; tableName?: string | null; station: string }) =>
      toast.success(`${t.station[0].toUpperCase()}${t.station.slice(1)}: ${t.tableName ? `table ${t.tableName}` : `bill ${t.orderNumber}`} is ready`, { duration: 10_000 })
    hub.on('kitchen.ready', onReady)
    return () => hub.off('kitchen.ready', onReady)
  }, [enabled])
}
