import { api } from '@/lib/api'
import type { RequestOptions } from '@/lib/api'

/** Calls the public API without any staff sign-in. */
export const pget = <T,>(path: string, query?: RequestOptions['query']) => api<T>(`/api/public${path}`, { query, auth: false })
export const ppost = <T,>(path: string, body?: unknown) => api<T>(`/api/public${path}`, { method: 'POST', body, auth: false })

/** Only uploaded pictures and https addresses are shown. */
export const safeImage = (url: string | null | undefined) => (url && (url.startsWith('/api/public/images/') || url.startsWith('https://')) ? url : null)

/** Remembers a few things on this phone (requests sent from a table). Storage can be unavailable: then it is simply not kept. */
export function remember<T>(key: string, value?: T): T | null {
  try {
    if (value !== undefined) { localStorage.setItem(key, JSON.stringify(value)); return value }
    const v = localStorage.getItem(key)
    return v ? (JSON.parse(v) as T) : null
  } catch { return null }
}
