import { useEffect, useMemo, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { toast } from 'sonner'
import { ArrowLeft, Search, ShoppingCart, PauseCircle, ListOrdered, Percent, Trash2, Ban, RefreshCw, FileText, Wallet, LayoutGrid, Bike, MoreVertical, Printer, Split, Combine, MoveRight, UserRound, ChefHat, Flame, GlassWater, BadgeCheck, Ticket, X, MonitorSmartphone } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Input, Select } from '@/components/ui/input'
import { ErrorBox, Loading } from '@/components/ui/page'
import { OnlineBadge } from '@/components/layout/AppShell'
import { formatMoney } from '@/lib/money'
import { get, put, post } from '@/lib/api'
import { hasQueued, onSynced, registerSequence, submit } from '@/features/sync/engine'
import { applyLocalPayments, localOrder, localReceipt } from './offline'
import { cn } from '@/lib/utils'
import { useSession } from '@/stores/session'
import { PRICE_LEVELS, resolvePrice, type PriceLevel, type Product } from '@/features/catalogue/types'
import { useCart, type CartLine } from './store'
import { computeOrder } from './calc'
import { useCatalogueSnapshot, usePosConfig } from './usePos'
import { ORDER_TYPES, type OrderDto, type OrderSummary, type OrderType, type PaymentRequest, type ReceiptDto, type UpsertOrder } from './types'
import { CouponDialog, DiscountDialog, LineDialog, ModifierDialog, OrdersDialog, ReceiptDialog, RefundDialog, TenderDialog, printReceipt } from './dialogs'
import { GuestLine, GuestPicker } from '@/features/crm/shared'
import type { GuestCard } from '@/features/crm/types'
import { DeliveriesDialog, MergeDialog, MoveTableDialog, SplitDialog, TablesView, WaiterDialog, useFloorPlan } from './tables'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { DrawerMenu, OpenSessionDialog, useCashSession } from './session'
import { SentMark, WastageDialog, useKitchenReady } from './bar'
import { QrRequestsButton } from './qr'
import { WeighDialog, useCustomerDisplay } from './hardware'
import { openCustomerDisplay } from '@/lib/hardware'

export function PosPage() {
  const qc = useQueryClient()
  const user = useSession((s) => s.user)
  const has = useSession((s) => s.has)
  const snapshot = useCatalogueSnapshot()
  const config = usePosConfig()
  const cart = useCart()
  const onlineNow = useSession((s) => s.online)
  const guest = useQuery({ queryKey: ['pos-guest', cart.customerId], enabled: !!cart.customerId && onlineNow, staleTime: 60_000,
    queryFn: () => get<GuestCard>(`/api/crm/guests/card?guestId=${cart.customerId}`) })

  const [category, setCategory] = useState<string>('')
  const [search, setSearch] = useState('')
  const [pane, setPane] = useState<'menu' | 'cart'>('menu')
  const [modifierFor, setModifierFor] = useState<Product | null>(null)
  const [weighFor, setWeighFor] = useState<Product | null>(null)
  const [editLine, setEditLine] = useState<CartLine | null>(null)
  const [discountOpen, setDiscountOpen] = useState(false)
  const [guestOpen, setGuestOpen] = useState(false)
  const [couponOpen, setCouponOpen] = useState(false)
  const [ordersOpen, setOrdersOpen] = useState(false)
  const [tender, setTender] = useState<OrderDto | null>(null)
  const [receiptId, setReceiptId] = useState<string | null>(null)
  const [localReceiptDto, setLocalReceipt] = useState<ReceiptDto | null>(null)
  const online = useSession((s) => s.online)
  const [refundOrder, setRefundOrder] = useState<OrderDto | null>(null)
  const [openSession, setOpenSession] = useState(false)
  const cashSession = useCashSession()
  const searchRef = useRef<HTMLInputElement>(null)
  const [tablesOpen, setTablesOpen] = useState(false)
  const [deliveriesOpen, setDeliveriesOpen] = useState(false)
  const [billOp, setBillOp] = useState<null | 'split' | 'merge' | 'move' | 'waiter'>(null)
  const [opOrder, setOpOrder] = useState<OrderDto | null>(null)
  const [wastageOpen, setWastageOpen] = useState(false)
  useKitchenReady(online)

  useEffect(() => { if (!cart.localNumber && config.data?.terminalCode) cart.newOrder(config.data.terminalCode) }, [config.data?.terminalCode]) // eslint-disable-line react-hooks/exhaustive-deps

  const products = snapshot.data?.products ?? []
  const groups = snapshot.data?.modifierGroups ?? []
  const categories = snapshot.data?.categories ?? []
  const outletId = user?.outletId ?? null
  const floor = useFloorPlan(outletId)
  const hasTables = (floor.data?.tables.length ?? 0) > 0
  // Portions left per stock-tracked product (recipes vs stock at this outlet, after other open bills).
  const availability = useQuery({
    queryKey: ['availability', outletId], enabled: !!outletId && online, refetchInterval: 60_000, staleTime: 30_000,
    queryFn: async () => new Map((await get<{ productId: string; portions: number }[]>('/api/pos/availability', { outletId: outletId! })).map((a) => [a.productId, a.portions])),
  })
  const openBills = useQuery({
    queryKey: ['orders', 'open', outletId], enabled: !!billOp && (billOp === 'split' || billOp === 'merge'),
    queryFn: () => get<{ items: OrderSummary[] }>('/api/orders', { outletId: outletId ?? undefined, status: 'Open', pageSize: 200 }),
  })

  const visible = useMemo(() => {
    const s = search.trim().toLowerCase()
    return products.filter((p) => (!category || p.categoryId === category) && (!s || p.name.toLowerCase().includes(s) || p.sku.toLowerCase().includes(s) || p.barcodes.some((b) => b.toLowerCase() === s)))
  }, [products, category, search])

  // Lines voided on this till stay in the cart (so the save carries the void and its reason) but are not shown or charged.
  const shown = useMemo(() => cart.lines.filter((l) => !l.isVoided), [cart.lines])
  const totals = useMemo(() => computeOrder(
    shown.map((l) => ({ qty: l.qty, unitPrice: l.unitPrice, modifiersTotal: l.modifiers.reduce((s, m) => s + m.priceDelta, 0), discountType: l.discountType, discountValue: l.discountValue, taxExempt: l.taxExempt })),
    cart.discountType, cart.discountValue, config.data?.taxes ?? [], config.data?.pricesIncludeTax ?? true,
    (cart.type === 'DineIn' || cart.type === 'RoomService') ? (config.data?.serviceChargePct ?? 0) / 100 : 0,
  ), [shown, cart.discountType, cart.discountValue, cart.type, config.data])

  const priceOf = (p: Product) => resolvePrice(p.prices, outletId, cart.priceLevel)
  useCustomerDisplay(config.data?.companyName ?? '', config.data?.hardware,
    shown.map((l, i) => ({ name: l.name, qty: l.qty, total: totals.lines[i]?.lineTotal ?? 0 })), totals)

  const addProduct = (p: Product) => {
    if (p.isSoldOut) return toast.warning(`${p.name} is sold out`)
    const left = availability.data?.get(p.id)
    const inCart = shown.filter((l) => l.productId === p.id).reduce((a, l) => a + l.qty, 0)
    if (left !== undefined && inCart >= left) toast.warning(left <= 0 ? `${p.name}: no stock left at this outlet` : `${p.name}: only ${left} left in stock`)
    const price = priceOf(p)
    if (!price) return toast.error(`${p.name} has no price for this outlet`)
    if (p.soldByWeight) return setWeighFor(p)
    if (p.modifierGroupIds.some((id) => groups.some((g) => g.id === id && g.isActive))) setModifierFor(p)
    else { cart.addProduct(p, price, []); setSearch('') }
  }

  const onSearchKey = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key !== 'Enter') return
    const s = search.trim().toLowerCase()
    const exact = products.find((p) => p.barcodes.some((b) => b.toLowerCase() === s) || p.sku.toLowerCase() === s)
    if (exact) { addProduct(exact); e.preventDefault() }
    else if (visible.length === 1) { addProduct(visible[0]); e.preventDefault() }
  }

  // Reads the store directly so a save fired in the same handler as a cart change (e.g. a void) sends the change.
  const buildUpsert = (): UpsertOrder => { const c = useCart.getState(); return {
    outletId, localNumber: c.localNumber, type: c.type, priceLevel: c.priceLevel, customerName: c.customerName || null, tableName: c.tableName || null, covers: c.covers,
    tableId: c.type === 'DineIn' ? c.tableId : null, waiterId: c.waiterId, customerPhone: c.customerPhone || null, deliveryAddress: c.deliveryAddress || null, roomNumber: c.roomNumber || null, tabLimit: c.type === 'Tab' ? c.tabLimit : null,
    notes: c.notes || null, discountType: c.discountType, discountValue: c.discountValue, discountReason: c.discountReason || null, openedAt: c.openedAt, version: c.version, isQuotation: c.isQuotation,
    customerId: c.customerId || null, couponCode: c.couponCode || null,
    lines: c.lines.map((l, i) => ({ id: l.id, productId: l.productId, qty: l.qty, modifierIds: l.modifierIds, notes: l.notes || null, discountType: l.discountType, discountValue: l.discountValue, sortOrder: i, isVoided: l.isVoided || undefined, voidReason: l.voidReason ?? null })),
  } }

  // ---- Sale steps go through the sync engine: straight to the server, or into the offline outbox when it can't be reached ----
  const snap = () => { const c = useCart.getState(); return { ...c, lines: c.lines.filter((l) => !l.isVoided) } }
  const offlineOrder = () => localOrder(snap(), totals, config.data, { branchId: user?.branchId, outletId })
  const saveLabel = () => `Sale ${cart.serverNumber ?? cart.localNumber ?? ''}`.trim()
  const saveStep = () => submit<OrderDto>({ kind: 'order.save', method: 'PUT', url: `/api/orders/${cart.orderId}`, body: buildUpsert(), orderId: cart.orderId, label: saveLabel(), amount: totals.total }, offlineOrder)
  const afterSave = (r: { result: OrderDto; queued: boolean }) => { if (r.queued) cart.markQueued(); else cart.markSaved(r.result); return r.result }

  const save = useMutation({ mutationFn: async () => afterSave(await saveStep()), onError: (e) => toast.error(e.message) })
  // Kitchen & bar: save the bill, then send whatever the stations do not have yet (one ticket per station).
  const send = useMutation({
    mutationFn: async (rush: boolean) => {
      const r = await saveStep()
      if (r.queued) { cart.markQueued(); throw new Error('Offline: the bill is saved on this till and goes to the kitchen when it is paid or the connection is back.') }
      cart.markSaved(r.result)
      return post<OrderDto>(`/api/orders/${cart.orderId}/send`, { rush })
    },
    onSuccess: (o) => { cart.markSaved(o); qc.invalidateQueries({ queryKey: ['table-board'] }); toast.success('Sent to the kitchen & bar') },
    onError: (e) => toast.error(e.message),
  })
  const comp = useMutation({
    mutationFn: async ({ lineId, reason }: { lineId: string; reason: string | null }) => {
      if (cart.dirty || !cart.serverNumber) { const r = await saveStep(); if (r.queued) { cart.markQueued(); throw new Error('Comps need the server. Try again when the connection is back.') } cart.markSaved(r.result) }
      return post<OrderDto>(`/api/orders/${cart.orderId}/lines/${lineId}/comp`, { reason })
    },
    onSuccess: (o) => { cart.loadFromOrder(o); setEditLine(null); toast.success('Bill updated') },
    onError: (e) => toast.error(e.message),
  })
  const hold = useMutation({
    mutationFn: async () => {
      afterSave(await saveStep())
      const r = await submit<OrderDto>({ kind: 'order.hold', method: 'POST', url: `/api/orders/${cart.orderId}/hold`, orderId: cart.orderId, label: `Hold ${saveLabel().replace('Sale ', '')}` }, offlineOrder)
      return r.queued
    },
    onSuccess: (queued) => {
      toast.success(queued ? 'Order held on this till — it reaches the server when the connection is back' : 'Order held')
      qc.invalidateQueries({ queryKey: ['orders'] }); cart.newOrder(config.data?.terminalCode)
    },
    onError: (e) => toast.error(e.message),
  })
  const voidOrder = useMutation({
    mutationFn: async (reason: string) => {
      if (cart.serverNumber || cart.queued || (await hasQueued(cart.orderId)))
        await submit({ kind: 'order.void', method: 'POST', url: `/api/orders/${cart.orderId}/void`, body: { reason }, orderId: cart.orderId, label: `Void ${saveLabel().replace('Sale ', '')}` }, () => undefined)
    },
    onSuccess: () => { toast.success('Order cleared'); qc.invalidateQueries({ queryKey: ['orders'] }); cart.newOrder(config.data?.terminalCode) },
    onError: (e) => toast.error(e.message),
  })
  const saveQuote = useMutation({
    mutationFn: () => put<OrderDto>(`/api/orders/${cart.orderId}`, { ...buildUpsert(), isQuotation: true }),
    onSuccess: (o) => { cart.markSaved(o); qc.invalidateQueries({ queryKey: ['orders'] }); setReceiptId(o.id) },
    onError: (e) => toast.error(e.message),
  })
  const convertQuote = useMutation({
    mutationFn: (id: string) => post<OrderDto>(`/api/orders/${id}/convert`),
    onSuccess: (o) => { toast.success(`Quotation converted to ${o.number}`); qc.invalidateQueries({ queryKey: ['orders'] }); cart.loadFromOrder(o); setPane('cart') },
    onError: (e) => toast.error(e.message),
  })
  const pay = useMutation({
    mutationFn: async (payments: PaymentRequest[]) => {
      const before = tender!
      const r = await submit<OrderDto>(
        { kind: 'order.pay', method: 'POST', url: `/api/orders/${cart.orderId}/pay`, body: { payments }, orderId: cart.orderId, label: `Payment ${saveLabel().replace('Sale ', '')}`, amount: payments.reduce((s, p) => s + p.amount, 0) },
        () => applyLocalPayments(before, payments),
      )
      return r
    },
    onSuccess: ({ result: o, queued }) => {
      qc.invalidateQueries({ queryKey: ['orders'] })
      if (queued) {
        cart.markQueued()
        if (o.status === 'Closed') { setTender(null); setLocalReceipt(localReceipt(o, config.data)) }
        else { setTender(o); toast.info(`Part-paid offline · balance ${formatMoney(o.balance)}`) }
        return
      }
      cart.markSaved(o); setTender(null)
      if (o.status === 'Closed') setReceiptId(o.id); else toast.info(`Part-paid · balance ${formatMoney(o.balance)}`)
    },
  })
  const startPay = async () => {
    if (shown.length === 0) return
    if (cart.isQuotation) { if (!online) return toast.error('Quotations need the server. Try again when the connection is back.'); saveQuote.mutate(); return }
    try { const o = await save.mutateAsync(); setTender(o) } catch { /* toast shown */ }
  }
  const clear = () => {
    if (shown.length === 0 && !cart.serverNumber && !cart.queued) return cart.newOrder(config.data?.terminalCode)
    if (cart.serverNumber || cart.queued) { const reason = prompt('Reason for voiding this order?'); if (reason?.trim()) voidOrder.mutate(reason.trim()) }
    else if (confirm('Clear this order?')) cart.newOrder(config.data?.terminalCode)
  }

  // Replays finishing in the background hand the till the server's number and version for the order on screen.
  useEffect(() => onSynced((item, result) => {
    const o = result as OrderDto | undefined
    if (o && typeof o === 'object' && 'version' in o && item.orderId) useCart.getState().markSynced(o)
  }), [])
  // Receipt numbering continues from what the server last saw from this terminal.
  useEffect(() => { registerSequence({ last: () => useCart.getState().localSeq - 1, apply: (n) => useCart.getState().ensureSequence(n) }) }, [])

  const loadBill = async (orderId: string) => {
    if (cart.dirty && cart.lines.length > 0 && !confirm('Leave the current order? Unsaved changes on it are lost unless you hold it first.')) return
    try {
      let o = await get<OrderDto>(`/api/orders/${orderId}`)
      if (o.status === 'Held') o = await post<OrderDto>(`/api/orders/${o.id}/resume`)
      if (o.status !== 'Open') { setReceiptId(o.id); return }
      cart.loadFromOrder(o); setTablesOpen(false); setDeliveriesOpen(false); setPane('cart')
    } catch (e) { toast.error((e as Error).message) }
  }
  const seat = (t: { id: string; name: string }, covers: number) => {
    if (cart.dirty && cart.lines.length > 0 && !confirm('Start a new bill? The current unsaved order is cleared.')) return
    cart.newOrder(config.data?.terminalCode)
    cart.setMeta({ type: 'DineIn', tableId: t.id, tableName: t.name, covers })
    setTablesOpen(false); setPane('menu'); searchRef.current?.focus()
  }
  /** Bill operations work on the saved bill: save first, then act. */
  const withSaved = async (op: 'split' | 'merge' | 'move' | 'waiter') => {
    try { const o = cart.dirty || !cart.serverNumber ? await save.mutateAsync() : await get<OrderDto>(`/api/orders/${cart.orderId}`); setOpOrder(o); setBillOp(op) } catch { /* toast shown */ }
  }
  const afterOp = (o: OrderDto) => {
    setBillOp(null); setOpOrder(null); qc.invalidateQueries({ queryKey: ['table-board'] }); qc.invalidateQueries({ queryKey: ['orders'] })
    if (o.status === 'Open') cart.loadFromOrder(o); else cart.newOrder(config.data?.terminalCode)
  }
  const printBill = useMutation({
    mutationFn: async () => {
      if (cart.dirty || !cart.serverNumber) await save.mutateAsync()
      const r = await get<ReceiptDto>(`/api/orders/${cart.orderId}/receipt`)
      await printReceipt(r, config.data)
      return post<OrderDto>(`/api/orders/${cart.orderId}/bill-printed`)
    },
    onSuccess: (o) => { cart.markSaved(o); qc.invalidateQueries({ queryKey: ['table-board'] }); toast.success('Bill printed') },
    onError: (e) => toast.error(e.message),
  })

  if (snapshot.isLoading || config.isLoading) return <Loading label="Loading menu…" />
  if (snapshot.error) return <div className="p-6"><ErrorBox error={snapshot.error} /></div>
  if (config.error) return <div className="p-6"><ErrorBox error={config.error} /></div>

  const canDiscount = has('sales.discount')
  const canLevel = has('sales.price_level')
  const lineCount = shown.reduce((s, l) => s + l.qty, 0)
  const pendingKitchen = shown.reduce((s, l) => s + (l.station && l.qty > (l.sentQty ?? 0) ? l.qty - (l.sentQty ?? 0) : 0), 0)

  return (
    <div className="pos-mode fixed inset-0 z-40 flex flex-col bg-background safe-top">
      {/* Top bar */}
      <header className="flex h-14 shrink-0 items-center gap-2 border-b px-2 md:px-4">
        <Button variant="ghost" size="icon" asChild><Link to="/" aria-label="Back"><ArrowLeft /></Link></Button>
        <div className="min-w-0 leading-tight">
          <div className="truncate font-semibold">{config.data?.outletName || 'Point of sale'}</div>
          <div className="truncate text-xs text-muted-foreground">{cart.serverNumber ?? cart.localNumber ?? 'New order'} · {user?.fullName}</div>
        </div>
        <div className="ml-auto flex items-center gap-1">
          <Select className="hidden h-9 w-36 md:block" value={cart.type} onChange={(e) => cart.setMeta({ type: e.target.value as OrderType })}>{ORDER_TYPES.map((t) => <option key={t.value} value={t.value}>{t.label}</option>)}</Select>
          {canLevel && <Select className="hidden h-9 w-28 md:block" value={cart.priceLevel} onChange={(e) => cart.setMeta({ priceLevel: e.target.value as PriceLevel })}>{PRICE_LEVELS.map((l) => <option key={l} value={l}>{l}</option>)}</Select>}
          <DrawerMenu cfg={config.data} onSessionEnded={() => qc.invalidateQueries({ queryKey: ['cash-session'] })} />
          {hasTables && online && <Button variant="ghost" size="icon" title="Tables" onClick={() => setTablesOpen(true)}><LayoutGrid /></Button>}
          {online && <Button variant="ghost" size="icon" title="Deliveries" onClick={() => setDeliveriesOpen(true)}><Bike /></Button>}
          {online && outletId && <QrRequestsButton outletId={outletId} onOpenBill={(id) => void loadBill(id)} />}
          {online && has('sales.bar.wastage') && <Button variant="ghost" size="icon" title="Record wastage" onClick={() => setWastageOpen(true)}><GlassWater /></Button>}
          {config.data?.hardware?.customerScreen && <Button variant="ghost" size="icon" title="Customer screen" onClick={() => openCustomerDisplay().catch((e: Error) => toast.error(e.message))}><MonitorSmartphone /></Button>}
          <Button variant="ghost" size="icon" title="Orders" onClick={() => setOrdersOpen(true)}><ListOrdered /></Button>
          <Button variant="ghost" size="icon" title="Refresh menu" onClick={() => { qc.invalidateQueries({ queryKey: ['catalogue-snapshot'] }); qc.invalidateQueries({ queryKey: ['pos-config'] }) }}><RefreshCw /></Button>
          <OnlineBadge className="hidden sm:inline-flex" />
        </div>
      </header>

      {config.data?.requireCashSession && cashSession.isSuccess && !cashSession.data && has('sales.cash_session.open') && (
        <div className="flex items-center justify-between gap-3 border-b bg-warning/15 px-3 py-2 text-sm">
          <span className="flex items-center gap-2"><Wallet className="h-4 w-4" /> No cash drawer session is open — cash payments are disabled.</span>
          <Button size="sm" onClick={() => setOpenSession(true)}>Open session</Button>
        </div>
      )}

      <div className="flex min-h-0 flex-1">
        {/* Catalogue */}
        <section className={cn('flex min-w-0 flex-1 flex-col', pane !== 'menu' && 'hidden md:flex')}>
          <div className="flex gap-2 border-b p-2">
            <div className="relative flex-1">
              <Search className="absolute left-3 top-3 h-4 w-4 text-muted-foreground" />
              <Input ref={searchRef} className="pl-9" placeholder="Search or scan barcode" value={search} onChange={(e) => setSearch(e.target.value)} onKeyDown={onSearchKey} autoFocus />
            </div>
          </div>
          <div className="flex gap-2 overflow-x-auto border-b px-2 py-2">
            <button onClick={() => setCategory('')} className={cn('shrink-0 rounded-full px-4 py-2 text-sm font-medium', !category ? 'bg-primary text-primary-foreground' : 'bg-secondary')}>All</button>
            {categories.map((c) => (
              <button key={c.id} onClick={() => setCategory(c.id)} className={cn('flex shrink-0 items-center gap-2 rounded-full px-4 py-2 text-sm font-medium', category === c.id ? 'bg-primary text-primary-foreground' : 'bg-secondary')}>
                <span className="h-2.5 w-2.5 rounded-full" style={{ background: c.color ?? '#999' }} />{c.name}
              </button>
            ))}
          </div>
          <div className="grid flex-1 auto-rows-min grid-cols-2 gap-2 overflow-y-auto p-2 sm:grid-cols-3 lg:grid-cols-4 xl:grid-cols-5">
            {visible.map((p) => {
              const price = priceOf(p); const cat = categories.find((c) => c.id === p.categoryId); const left = availability.data?.get(p.id)
              return (
                <button key={p.id} onClick={() => addProduct(p)} disabled={!price} className={cn('flex min-h-24 flex-col justify-between rounded-xl border bg-card p-3 text-left shadow-sm transition active:scale-[0.98] hover:border-accent disabled:opacity-40', p.isSoldOut && 'opacity-50')}>
                  <div className="flex items-start justify-between gap-2"><span className="line-clamp-2 text-sm font-medium leading-tight">{p.shortName || p.name}</span><span className="mt-1 h-2 w-2 shrink-0 rounded-full" style={{ background: cat?.color ?? '#999' }} /></div>
                  <div className="mt-2 flex items-end justify-between"><span className="text-base font-semibold tabular-nums">{price ? formatMoney(price.amount) : '—'}</span>{p.isSoldOut || left === 0 ? <span className="text-[10px] uppercase text-destructive">{p.isSoldOut ? 'Sold out' : 'No stock'}</span> : left !== undefined && left <= 10 ? <span className="text-[10px] font-medium uppercase text-warning">{left} left</span> : p.modifierGroupIds.length > 0 ? <span className="text-[10px] uppercase text-muted-foreground">Options</span> : null}</div>
                </button>
              )
            })}
            {visible.length === 0 && <div className="col-span-full py-10 text-center text-sm text-muted-foreground">{products.length === 0 ? <>No products yet. Add some under <Link className="underline" to="/catalogue/products">Catalogue</Link>.</> : 'No matches.'}</div>}
          </div>
        </section>

        {/* Cart */}
        <aside className={cn('flex w-full flex-col border-l bg-card md:w-[380px] lg:w-[420px]', pane !== 'cart' && 'hidden md:flex')}>
          <div className="space-y-2 border-b p-2">
            <div className="flex items-center gap-2">
              {cart.type === 'DineIn' && cart.tableId ? (
                <button className="flex h-9 flex-1 items-center justify-between rounded-md border bg-secondary px-3 text-sm" onClick={() => (cart.serverNumber ? withSaved('move') : setTablesOpen(true))}>
                  <span><b>Table {cart.tableName}</b>{cart.covers ? ` · ${cart.covers} pax` : ''}</span><span className="text-xs text-muted-foreground">change</span>
                </button>
              ) : (
                <Input className="h-9" placeholder={cart.type === 'DineIn' ? (hasTables ? 'Tap the tables button to seat' : 'Table') : cart.type === 'Tab' ? 'Guest name (required for a tab)' : 'Customer (optional)'} value={cart.type === 'DineIn' ? cart.tableName : cart.customerName}
                  onChange={(e) => cart.setMeta(cart.type === 'DineIn' ? { tableName: e.target.value } : { customerName: e.target.value })} />
              )}
              {has('crm.view') && online && (
                <Button variant={cart.customerId ? 'secondary' : 'outline'} size="icon" className="h-9 w-9 shrink-0" title="Guest / loyalty member" onClick={() => setGuestOpen(true)}><BadgeCheck /></Button>
              )}
              <Select className="h-9 w-32 md:hidden" value={cart.type} onChange={(e) => cart.setMeta({ type: e.target.value as OrderType })}>{ORDER_TYPES.map((t) => <option key={t.value} value={t.value}>{t.label}</option>)}</Select>
              {cart.serverNumber && online && !cart.isQuotation && (
                <DropdownMenu>
                  <DropdownMenuTrigger asChild><Button variant="outline" size="icon" className="h-9 w-9 shrink-0" title="Bill"><MoreVertical /></Button></DropdownMenuTrigger>
                  <DropdownMenuContent align="end" className="w-52">
                    <DropdownMenuItem onSelect={() => printBill.mutate()}><Printer /> Print bill</DropdownMenuItem>
                    <DropdownMenuItem onSelect={() => withSaved('split')}><Split /> Split bill</DropdownMenuItem>
                    <DropdownMenuItem onSelect={() => withSaved('merge')}><Combine /> Merge bills</DropdownMenuItem>
                    {hasTables && <DropdownMenuItem onSelect={() => withSaved('move')}><MoveRight /> Move table</DropdownMenuItem>}
                    <DropdownMenuItem onSelect={() => withSaved('waiter')}><UserRound /> Change waiter</DropdownMenuItem>
                  </DropdownMenuContent>
                </DropdownMenu>
              )}
            </div>
            {cart.customerId && (guest.data
              ? <GuestLine g={guest.data} onClear={() => cart.setMeta({ customerId: null, ...(cart.couponCode ? { couponCode: '', discountType: 'None', discountValue: 0, discountReason: '' } : {}) })} />
              : <div className="flex items-center justify-between rounded-md border px-2 py-1 text-sm"><span>{cart.customerName || 'Guest'} (offline)</span><button onClick={() => cart.setMeta({ customerId: null })}><X className="h-4 w-4" /></button></div>)}
            {cart.type === 'Delivery' && (
              <div className="grid grid-cols-[8rem_1fr] gap-2">
                <Input className="h-9" inputMode="tel" placeholder="Phone" value={cart.customerPhone} onChange={(e) => cart.setMeta({ customerPhone: e.target.value })} />
                <Input className="h-9" placeholder="Delivery address / landmark" value={cart.deliveryAddress} onChange={(e) => cart.setMeta({ deliveryAddress: e.target.value })} />
              </div>
            )}
            {cart.type === 'Tab' && (
              <div className="flex items-center gap-2 text-sm">
                <span className="shrink-0 text-muted-foreground">Tab limit</span>
                <Input className="h-9" type="number" min={0} step="1" placeholder="No limit" value={cart.tabLimit ?? ''} onChange={(e) => cart.setMeta({ tabLimit: e.target.value ? Number(e.target.value) : null })} />
                {cart.tabLimit ? <span className={cn('shrink-0 tabular-nums', totals.total > cart.tabLimit ? 'text-destructive' : 'text-muted-foreground')}>{Math.round((totals.total / cart.tabLimit) * 100)}%</span> : null}
              </div>
            )}
            {cart.type === 'RoomService' && <Input className="h-9" placeholder="Room number" value={cart.roomNumber} onChange={(e) => cart.setMeta({ roomNumber: e.target.value })} />}
          </div>
          <div className="flex-1 overflow-y-auto">
            {shown.length === 0 && <div className="flex h-full flex-col items-center justify-center gap-2 p-6 text-center text-sm text-muted-foreground"><ShoppingCart className="h-8 w-8 opacity-40" />Tap products to add them to the order.</div>}
            {shown.map((l, i) => {
              const t = totals.lines[i]; const sent = l.sentQty ?? 0
              return (
                <button key={l.id} onClick={() => setEditLine(l)} className="flex w-full items-start gap-2 border-b px-3 py-2 text-left hover:bg-secondary/60">
                  <div className="flex items-center gap-1" onClick={(e) => e.stopPropagation()}>
                    <Button variant="outline" size="sm" className="h-8 w-8 p-0" onClick={() => (sent > 0 && l.qty - 1 < sent ? setEditLine(l) : l.qty <= 1 ? cart.removeLine(l.id) : cart.setQty(l.id, l.qty - 1))}>−</Button>
                    <span className="w-7 text-center text-sm tabular-nums">{l.qty}</span>
                    <Button variant="outline" size="sm" className="h-8 w-8 p-0" onClick={() => cart.setQty(l.id, l.qty + 1)}>+</Button>
                  </div>
                  <div className="min-w-0 flex-1">
                    <div className="truncate text-sm font-medium">{l.name}<SentMark qty={l.qty} sent={sent} station={l.station} /></div>
                    {l.modifiers.length > 0 && <div className="truncate text-xs text-muted-foreground">{l.modifiers.map((m) => m.name).join(', ')}</div>}
                    {l.notes && <div className="truncate text-xs italic text-muted-foreground">{l.notes}</div>}
                    {l.compReason ? <div className="truncate text-xs text-success">on the house · {l.compReason}</div>
                      : t?.discountAmount > 0 && <div className="text-xs text-success">{l.promoName ?? 'discount'} −{formatMoney(t.discountAmount)}</div>}
                  </div>
                  <div className="text-right text-sm tabular-nums">{formatMoney(t?.lineTotal ?? 0)}</div>
                </button>
              )
            })}
          </div>
          <div className="space-y-1 border-t p-3 text-sm">
            <div className="flex justify-between text-muted-foreground"><span>Subtotal</span><span className="tabular-nums">{formatMoney(totals.subtotal)}</span></div>
            {totals.discountAmount > 0 && <div className="flex items-center justify-between text-success"><span>{cart.couponCode ? <>Coupon {cart.couponCode} <button className="ml-1 align-middle text-muted-foreground" title="Remove the coupon" onClick={() => cart.setMeta({ couponCode: '', discountType: 'None', discountValue: 0, discountReason: '' })}><X className="inline h-3.5 w-3.5" /></button></> : <>Discount {cart.discountType === 'Percent' ? `${cart.discountValue}%` : ''}</>}</span><span className="tabular-nums">−{formatMoney(totals.discountAmount)}</span></div>}
            {!cart.couponCode && online && !cart.isQuotation && shown.length > 0 && cart.discountType === 'None' && (
              <button className="flex items-center gap-1 text-xs text-muted-foreground hover:text-foreground" onClick={() => setCouponOpen(true)}><Ticket className="h-3.5 w-3.5" /> Add a coupon</button>
            )}
            {totals.serviceChargeAmount > 0 && <div className="flex justify-between text-muted-foreground"><span>Service charge</span><span className="tabular-nums">{formatMoney(totals.serviceChargeAmount)}</span></div>}
            {totals.taxLines.map((t) => <div key={t.code} className="flex justify-between text-xs text-muted-foreground"><span>{t.name} {(t.rate * 100).toFixed(1)}%{config.data?.pricesIncludeTax ? ' incl.' : ''}</span><span className="tabular-nums">{formatMoney(t.amount)}</span></div>)}
            <div className="flex justify-between pt-1 text-xl font-semibold"><span>Total</span><span className="tabular-nums">{formatMoney(totals.total)}</span></div>
          </div>
          {pendingKitchen > 0 && !cart.isQuotation && (
            <div className="flex gap-2 border-t p-2">
              <Button className="flex-1" variant="secondary" onClick={() => send.mutate(false)} loading={send.isPending} disabled={!online}><ChefHat /> Send {pendingKitchen} to kitchen / bar</Button>
              <Button variant="outline" title="Send as rush" onClick={() => send.mutate(true)} disabled={!online || send.isPending}><Flame /></Button>
            </div>
          )}
          <div className={cn('grid gap-2 border-t p-2', has('sales.quotations') ? 'grid-cols-5' : 'grid-cols-4')}>
            <Button variant="outline" onClick={() => setDiscountOpen(true)} disabled={!canDiscount || shown.length === 0 || !!cart.couponCode} title="Discount"><Percent /></Button>
            <Button variant="outline" onClick={() => hold.mutate()} disabled={shown.length === 0 || cart.isQuotation} loading={hold.isPending} title="Hold"><PauseCircle /></Button>
            {has('sales.quotations') && <Button variant={cart.isQuotation ? 'secondary' : 'outline'} onClick={() => cart.setMeta({ isQuotation: !cart.isQuotation })} disabled={!!cart.serverNumber && !cart.isQuotation} title="Quotation"><FileText /></Button>}
            <Button variant="outline" onClick={clear} disabled={shown.length === 0 && !cart.serverNumber && !cart.queued} title={cart.serverNumber || cart.queued ? 'Void' : 'Clear'}>{cart.serverNumber || cart.queued ? <Ban /> : <Trash2 />}</Button>
            <Button variant="accent" onClick={startPay} disabled={shown.length === 0} loading={save.isPending || saveQuote.isPending}>{cart.isQuotation ? 'Save quote' : 'Pay'}</Button>
          </div>
        </aside>
      </div>

      {/* Phone pane switch */}
      <nav className="grid grid-cols-2 border-t md:hidden safe-bottom">
        <button className={cn('py-3 text-sm font-medium', pane === 'menu' ? 'text-accent' : 'text-muted-foreground')} onClick={() => setPane('menu')}>Menu</button>
        <button className={cn('py-3 text-sm font-medium', pane === 'cart' ? 'text-accent' : 'text-muted-foreground')} onClick={() => setPane('cart')}>Order ({lineCount}) · {formatMoney(totals.total)}</button>
      </nav>

      <WeighDialog product={weighFor} pricePerKg={weighFor ? priceOf(weighFor)?.amount ?? 0 : 0} hardware={config.data?.hardware} onClose={() => setWeighFor(null)}
        onConfirm={(kg) => { const price = priceOf(weighFor!); if (price) cart.addProduct(weighFor!, price, [], kg); setWeighFor(null); setSearch('') }} />
      <ModifierDialog product={modifierFor} groups={groups} onClose={() => setModifierFor(null)} onConfirm={(mods) => { const price = priceOf(modifierFor!); if (price) cart.addProduct(modifierFor!, price, mods); setModifierFor(null); setSearch('') }} />
      <LineDialog line={editLine} canDiscount={canDiscount} canVoid={has('sales.void')} canComp={has('sales.complimentary') && online && !cart.isQuotation}
        onClose={() => setEditLine(null)} onSave={(patch) => { cart.setLine(editLine!.id, patch); setEditLine(null) }} onRemove={() => { cart.removeLine(editLine!.id); setEditLine(null) }}
        onVoid={(reason) => { cart.voidLine(editLine!.id, reason); setEditLine(null); save.mutate() }} onComp={(reason) => comp.mutate({ lineId: editLine!.id, reason })} />
      <WastageDialog open={wastageOpen} outletId={outletId} products={products} onClose={() => setWastageOpen(false)} />
      <DiscountDialog open={discountOpen} title="Order discount" maxAmount={totals.subtotal} initial={{ type: cart.discountType, value: cart.discountValue, reason: cart.discountReason }} onClose={() => setDiscountOpen(false)} onApply={(type, value, reason) => { cart.setMeta({ discountType: type, discountValue: value, discountReason: reason }); setDiscountOpen(false) }} />
      <OrdersDialog open={ordersOpen} onClose={() => setOrdersOpen(false)} onPick={async (o) => {
        setOrdersOpen(false)
        if (o.status === 'Closed' || o.status === 'Void') { setReceiptId(o.id); return }
        if (o.status === 'Quotation') { if (confirm(`Convert quotation ${o.number} to a sale?`)) convertQuote.mutate(o.id); return }
        if (cart.lines.length > 0 && !confirm('Replace the current order with the selected one? (The current one is kept locally only if you hold it first.)')) return
        if (o.status === 'Held') { try { await post(`/api/orders/${o.id}/resume`) } catch (e) { toast.error((e as Error).message); return } }
        cart.loadFromOrder(o); setPane('cart')
      }} />
      <GuestPicker open={guestOpen} onClose={() => setGuestOpen(false)} title="Guest on this bill"
        onPick={(g: GuestCard) => { cart.setMeta({ customerId: g.id, customerName: cart.customerName || g.fullName }); qc.setQueryData(['pos-guest', g.id], g) }} />
      <CouponDialog open={couponOpen} subtotal={totals.subtotal} guestId={cart.customerId} onClose={() => setCouponOpen(false)}
        onApply={(code, discount, reason) => { cart.setMeta({ couponCode: code, discountType: 'Amount', discountValue: discount, discountReason: reason }); setCouponOpen(false) }} />
      <TenderDialog order={tender} paying={pay.isPending} error={pay.error} onClose={() => setTender(null)} onPay={(payments) => pay.mutate(payments)} />
      <ReceiptDialog orderId={receiptId} cfg={config.data} autoPrint={receiptId === cart.orderId} onRefund={(o) => { setReceiptId(null); setRefundOrder(o) }} onDone={() => { const wasCurrent = receiptId === cart.orderId; setReceiptId(null); if (wasCurrent) cart.newOrder(config.data?.terminalCode); searchRef.current?.focus() }} />
      <ReceiptDialog orderId={null} receipt={localReceiptDto} cfg={config.data} autoPrint onDone={() => { setLocalReceipt(null); cart.newOrder(config.data?.terminalCode); searchRef.current?.focus() }} />
      <RefundDialog order={refundOrder} onClose={() => setRefundOrder(null)} onDone={(o) => { setRefundOrder(null); qc.invalidateQueries({ queryKey: ['orders'] }); qc.invalidateQueries({ queryKey: ['cash-session'] }); setReceiptId(o.id) }} />
      <OpenSessionDialog open={openSession} onClose={() => setOpenSession(false)} />
      {tablesOpen && outletId && <TablesView outletId={outletId} onClose={() => setTablesOpen(false)} onOpenBill={loadBill} onNewBill={seat} />}
      <DeliveriesDialog open={deliveriesOpen} onClose={() => setDeliveriesOpen(false)} onOpen={loadBill} />
      {billOp === 'split' && <SplitDialog order={opOrder} others={openBills.data?.items ?? []} onClose={() => setBillOp(null)} onDone={(r) => afterOp(r.source)} />}
      {billOp === 'merge' && <MergeDialog order={opOrder} others={openBills.data?.items ?? []} onClose={() => setBillOp(null)} onDone={afterOp} />}
      {outletId && <MoveTableDialog open={billOp === 'move'} outletId={outletId} current={cart.tableId} onClose={() => setBillOp(null)}
        onPick={async (t) => { try { afterOp(await post<OrderDto>(`/api/orders/${cart.orderId}/table`, { tableId: t.id })); toast.success(`Moved to table ${t.name}`) } catch (e) { toast.error((e as Error).message) } }} />}
      <WaiterDialog open={billOp === 'waiter'} outletId={outletId} current={opOrder?.waiterId} onClose={() => setBillOp(null)}
        onPick={async (w) => { try { afterOp(await post<OrderDto>(`/api/orders/${cart.orderId}/waiter`, { waiterId: w.id })); toast.success(`Bill handed to ${w.name}`) } catch (e) { toast.error((e as Error).message) } }} />
    </div>
  )
}
