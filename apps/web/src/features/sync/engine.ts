import { create } from 'zustand'
import { persist } from 'zustand/middleware'
import type { QueryClient } from '@tanstack/react-query'
import { api, apiBase, ApiError } from '@/lib/api'
import { db, kvGet, type OutboxItem, type OutboxKind } from '@/lib/db'
import { uuid } from '@/lib/utils'
import { isDesktopApp } from '@/lib/printer'
import { useSession } from '@/stores/session'
import type { TerminalBootstrap } from '@/features/auth/useAuth'

/**
 * Offline sync for terminals.
 *
 * Sales go straight to the server when it answers. When it does not (LAN down, server restarting) and the terminal is
 * allowed to sell offline, the request is stored in the IndexedDB outbox and the till carries on with locally computed
 * figures. The outbox is replayed oldest-first: each item carries its own Idempotency-Key (so a lost answer is never
 * applied twice) and X-Offline-At (so the server dates the sale, payment and stock movement when it really happened).
 * A step the server refuses is parked as a conflict for a person to resolve; later steps of the same order wait for it.
 */

interface SyncState {
  pending: number
  conflicts: number
  /** Items queued by another cashier on this device; they replay when that person signs in. */
  otherUsers: number
  syncing: boolean
  lastSyncAt: number | null
  lastError: string | null
  /** server time − device time, from the heartbeat; applied to offline timestamps */
  clockOffsetMs: number
  allowOffline: boolean
}

export const useSync = create<SyncState>()(
  persist(
    () => ({ pending: 0, conflicts: 0, otherUsers: 0, syncing: false, lastSyncAt: null, lastError: null, clockOffsetMs: 0, allowOffline: true }) as SyncState,
    { name: 'osampim.sync', partialize: (s) => ({ lastSyncAt: s.lastSyncAt, clockOffsetMs: s.clockOffsetMs, allowOffline: s.allowOffline }) },
  ),
)

export const deviceNow = () => Date.now() + useSync.getState().clockOffsetMs

/** Listeners for server answers that arrive during a replay (the POS uses this to pick up the order's version and number). */
type SyncedListener = (item: OutboxItem, result: unknown) => void
const listeners = new Set<SyncedListener>()
export function onSynced(fn: SyncedListener) { listeners.add(fn); return () => { listeners.delete(fn) } }

/** Latest server version of orders touched by this replay, so a queued edit of a server order is not refused as stale. */
const versions = new Map<string, number>()

export async function refreshCounts() {
  const userId = useSession.getState().user?.id
  try {
    const all = await db.outbox.toArray()
    useSync.setState({
      pending: all.filter((i) => i.status === 'pending' && i.userId === userId).length,
      otherUsers: all.filter((i) => i.status === 'pending' && i.userId !== userId).length,
      conflicts: all.filter((i) => i.status === 'conflict').length,
    })
  } catch { /* storage unavailable */ }
}

export async function hasQueued(orderId: string): Promise<boolean> {
  try { return (await db.outbox.where('orderId').equals(orderId).count()) > 0 } catch { return false }
}

export async function pendingFor(userId: string | undefined): Promise<number> {
  if (!userId) return 0
  try { return await db.outbox.where('userId').equals(userId).count() } catch { return 0 }
}

function canQueue(): boolean {
  const user = useSession.getState().user
  return !!user?.terminalId && useSync.getState().allowOffline
}

interface Step { kind: OutboxKind; method: OutboxItem['method']; url: string; body?: unknown; orderId?: string; label: string; amount?: number }

async function enqueue(step: Step, key: string) {
  const user = useSession.getState().user!
  // Successive saves of the same order collapse into one, as long as nothing else for that order is queued after it.
  if (step.kind === 'order.save' && step.orderId) {
    const items = await db.outbox.where('orderId').equals(step.orderId).sortBy('id')
    const last = items.at(-1)
    if (last && last.kind === 'order.save' && last.status === 'pending') {
      await db.outbox.update(last.id!, { body: step.body, label: step.label, amount: step.amount })
      return
    }
  }
  await db.outbox.add({ ...step, uuid: key, userId: user.id, userName: user.fullName, createdAt: deviceNow(), attempts: 0, status: 'pending' })
}

/**
 * Sends one sale step. Returns the server's answer, or — when the step had to be queued — the local stand-in from
 * <paramref name="offline"/>. Steps of an order that already has queued steps are queued too, to keep their order.
 */
export async function submit<T>(step: Step, offline: () => T): Promise<{ result: T; queued: boolean }> {
  const key = uuid()
  if (step.orderId && (await hasQueued(step.orderId))) {
    if (!canQueue()) throw new ApiError(409, 'This order has steps waiting to sync. Open Sync to resolve them first.')
    await enqueue(step, key)
    await refreshCounts()
    void flush()
    return { result: offline(), queued: true }
  }
  try {
    const result = await api<T>(step.url, { method: step.method, body: step.body, headers: { 'Idempotency-Key': key } })
    return { result, queued: false }
  } catch (e) {
    if (!(e instanceof ApiError) || e.status !== 0 || !canQueue()) throw e
    await enqueue(step, key) // same key: if the request did reach the server, the replay just returns the stored answer
    await refreshCounts()
    return { result: offline(), queued: true }
  }
}

let flushing: Promise<void> | null = null

/** Replays this cashier's queued steps, oldest first. Stops at the first network or server error and tries again later. */
export function flush(): Promise<void> {
  if (!flushing) flushing = doFlush().finally(() => { flushing = null })
  return flushing
}

async function doFlush() {
  const user = useSession.getState().user
  if (!user || !useSession.getState().accessToken) return
  let items: OutboxItem[]
  try { items = await db.outbox.where('userId').equals(user.id).sortBy('id') } catch { return }
  if (items.length === 0) { await refreshCounts(); return }

  useSync.setState({ syncing: true })
  const blocked = new Set(items.filter((i) => i.status === 'conflict' && i.orderId).map((i) => i.orderId!))
  let sent = 0
  let stopError: string | null = null
  for (const item of items) {
    if (item.status !== 'pending') continue
    if (item.orderId && blocked.has(item.orderId)) continue
    let body = item.body
    if (item.kind === 'order.save' && item.orderId && versions.has(item.orderId) && body && typeof body === 'object')
      body = { ...(body as Record<string, unknown>), version: versions.get(item.orderId) }
    try {
      const result = await api<unknown>(item.url, {
        method: item.method, body,
        headers: { 'Idempotency-Key': item.uuid, 'X-Offline-At': new Date(item.createdAt).toISOString() },
      })
      await db.outbox.delete(item.id!)
      sent++
      const v = (result as { version?: number } | undefined)?.version
      if (item.orderId && typeof v === 'number') versions.set(item.orderId, v)
      listeners.forEach((fn) => { try { fn(item, result) } catch { /* listener errors don't stop the replay */ } })
    } catch (e) {
      const err = e instanceof ApiError ? e : new ApiError(-1, (e as Error).message)
      if (err.status === 0 || err.status === 401 || err.status === 429 || err.status >= 500 || err.status === -1) {
        await db.outbox.update(item.id!, { attempts: item.attempts + 1, lastAttemptAt: Date.now(), lastError: err.message })
        stopError = err.message
        break
      }
      // The server understood the request and refused it (e.g. the order was voided on another till): a person decides.
      await db.outbox.update(item.id!, { status: 'conflict', attempts: item.attempts + 1, lastAttemptAt: Date.now(), lastError: err.message })
      if (item.orderId) blocked.add(item.orderId)
    }
  }
  const remaining = await db.outbox.where('userId').equals(user.id).filter((i) => i.status === 'pending').count()
  useSync.setState({ syncing: false, lastError: stopError, ...(sent > 0 || remaining === 0 ? { lastSyncAt: Date.now() } : {}) })
  await refreshCounts()
  if (sent > 0) qc?.invalidateQueries({ queryKey: ['orders'] }).catch(() => {})
  if (sent > 0) qc?.invalidateQueries({ queryKey: ['cash-session'] }).catch(() => {})
}

/** A conflict goes back in the queue (after the cause was fixed on the server, e.g. a drawer session was opened). */
export async function retryItem(id: number) {
  await db.outbox.update(id, { status: 'pending', lastError: undefined })
  await refreshCounts()
  void flush()
}

/**
 * Drops a refused step and every later step of the same order. The decision is written to the server's audit log
 * when it can be reached, so a discarded offline sale is never silent.
 */
export async function discardItem(id: number, reason: string) {
  const item = await db.outbox.get(id)
  if (!item) return
  const related = item.orderId ? (await db.outbox.where('orderId').equals(item.orderId).toArray()).filter((i) => i.id! >= id) : [item]
  await api('/api/terminals/discarded-sync', {
    method: 'POST',
    body: { reason, items: related.map((i) => ({ kind: i.kind, url: i.url, label: i.label, amount: i.amount ?? null, capturedAt: new Date(i.createdAt).toISOString(), cashier: i.userName, error: i.lastError ?? null, body: i.body ?? null })) },
  })
  await db.outbox.bulkDelete(related.map((i) => i.id!))
  await refreshCounts()
}

// ---------- background loop: replay, health ping, heartbeat ----------

let qc: QueryClient | null = null
let timer: ReturnType<typeof setInterval> | null = null
let lastHeartbeat = 0

function platform(): string {
  if (isDesktopApp()) return 'windows'
  const ua = navigator.userAgent
  if (/android/i.test(ua)) return 'android'
  if (/iphone|ipad|ipod/i.test(ua)) return 'ios'
  return 'web'
}

/** While offline, a cheap /health probe notices the server coming back (browsers only report Wi-Fi, not the LAN server). */
async function probe() {
  try {
    const res = await fetch(`${apiBase()}/health`, { cache: 'no-store' })
    if (res.ok && !useSession.getState().online) {
      useSession.getState().setOnline(true)
    }
  } catch { /* still offline */ }
}

type SequenceHandler = { last: () => number; apply: (next: number) => void }
let sequence: SequenceHandler | null = null
/** The POS registers its receipt counter so the server can restore it after the app data is cleared. */
export function registerSequence(handler: SequenceHandler) { sequence = handler }

async function heartbeat() {
  const s = useSession.getState()
  if (!s.user?.terminalId || !s.accessToken) return
  lastHeartbeat = Date.now()
  const state = useSync.getState()
  const sentAt = Date.now()
  try {
    const res = await api<{ serverTime: string; isActive: boolean; allowOffline: boolean; nextLocalSequence: number }>('/api/terminals/heartbeat', {
      method: 'POST',
      body: { appVersion: __APP_VERSION__, platform: platform(), pendingOperations: state.pending + state.otherUsers, failedOperations: state.conflicts, lastSyncAt: state.lastSyncAt ? new Date(state.lastSyncAt).toISOString() : null, lastLocalSequence: sequence?.last() ?? null },
    })
    const now = Date.now()
    const offset = new Date(res.serverTime).getTime() - (sentAt + now) / 2
    useSync.setState({ clockOffsetMs: Math.abs(offset) < 2000 ? 0 : Math.round(offset), allowOffline: res.allowOffline })
    sequence?.apply(res.nextLocalSequence)
  } catch { /* offline: try again next minute */ }
}

async function tick() {
  if (!useSession.getState().online) await probe()
  if (!useSession.getState().online) return
  if (useSync.getState().pending > 0) await flush()
  if (Date.now() - lastHeartbeat > 60_000) await heartbeat()
}

/** Starts the background loop once per app load. */
export function startSync(client: QueryClient) {
  if (timer) return
  qc = client
  void (async () => {
    const boot = await kvGet<TerminalBootstrap>('terminal.bootstrap')
    if (boot) useSync.setState({ allowOffline: boot.terminal.allowOffline })
    await refreshCounts()
    void tick()
  })()
  timer = setInterval(() => { void tick() }, 15_000)
  let wasOnline = useSession.getState().online
  useSession.subscribe((s) => {
    if (s.online && !wasOnline) {
      // Back online: send the queue first, then refresh the menu, prices and settings the till is using.
      void flush().then(() => {
        qc?.invalidateQueries({ queryKey: ['catalogue-snapshot'] }).catch(() => {})
        qc?.invalidateQueries({ queryKey: ['pos-config'] }).catch(() => {})
        qc?.invalidateQueries({ queryKey: ['cash-session'] }).catch(() => {})
      })
    }
    wasOnline = s.online
  })
  let lastUser = useSession.getState().user?.id
  useSession.subscribe((s) => {
    if (s.user?.id !== lastUser) { lastUser = s.user?.id; void refreshCounts().then(() => tick()) }
  })
  window.addEventListener('online', () => { void probe().then(() => flush()) })
}
