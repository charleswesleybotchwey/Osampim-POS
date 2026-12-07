import Dexie, { type EntityTable } from 'dexie'

/**
 * Local offline store (IndexedDB). Holds the terminal's bootstrap snapshot, catalogue cache and the
 * outbox of sales captured while the server was unreachable.
 */
export interface KeyValue { key: string; value: unknown; updatedAt: number }

export type OutboxKind = 'order.save' | 'order.hold' | 'order.void' | 'order.pay'

/**
 * One server request waiting to be replayed, oldest first. The uuid doubles as the Idempotency-Key, so a replay whose
 * answer was lost is never applied twice; createdAt (corrected to server time) is sent as X-Offline-At.
 */
export interface OutboxItem {
  id?: number
  uuid: string
  kind: OutboxKind
  method: 'POST' | 'PUT' | 'DELETE'
  url: string
  body?: unknown
  /** Groups the steps of one sale: a refused step holds back the later steps of the same order. */
  orderId?: string
  label: string
  amount?: number
  userId: string
  userName: string
  createdAt: number
  attempts: number
  lastAttemptAt?: number
  lastError?: string
  /** pending: waiting to send · conflict: the server refused it (needs a person) */
  status: 'pending' | 'conflict'
}

export class OsampimDb extends Dexie {
  kv!: EntityTable<KeyValue, 'key'>
  outbox!: EntityTable<OutboxItem, 'id'>

  constructor() {
    super('osampim')
    this.version(1).stores({
      kv: 'key, updatedAt',
      outbox: '++id, uuid, status, createdAt',
    })
    // v2: outbox items carry the order, the cashier and a description. Nothing was queued in v1.
    this.version(2).stores({
      kv: 'key, updatedAt',
      outbox: '++id, &uuid, status, createdAt, orderId, userId',
    }).upgrade((tx) => tx.table('outbox').clear())
  }
}

export const db = new OsampimDb()

export async function kvGet<T>(key: string): Promise<T | undefined> {
  try { return (await db.kv.get(key))?.value as T | undefined } catch { return undefined }
}
export async function kvSet(key: string, value: unknown) {
  try { await db.kv.put({ key, value, updatedAt: Date.now() }) } catch { /* storage unavailable */ }
}
