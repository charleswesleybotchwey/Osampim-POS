import Dexie, { type EntityTable } from 'dexie'

/**
 * Local offline store (IndexedDB). Holds the terminal's bootstrap snapshot, catalogue cache and the
 * outbox of mutations waiting to be pushed to the server. Phase 2 adds orders/payments tables.
 */
export interface KeyValue { key: string; value: unknown; updatedAt: number }

export interface OutboxItem {
  id?: number
  uuid: string               // idempotency key, generated client-side
  method: 'POST' | 'PUT' | 'DELETE'
  url: string
  body?: unknown
  createdAt: number
  attempts: number
  lastError?: string
  status: 'pending' | 'sent' | 'failed' | 'conflict'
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
  }
}

export const db = new OsampimDb()

export async function kvGet<T>(key: string): Promise<T | undefined> {
  try { return (await db.kv.get(key))?.value as T | undefined } catch { return undefined }
}
export async function kvSet(key: string, value: unknown) {
  try { await db.kv.put({ key, value, updatedAt: Date.now() }) } catch { /* storage unavailable */ }
}
