import { useSession, type AuthResponse } from '@/stores/session'

export class ApiError extends Error {
  status: number
  code?: string
  constructor(status: number, message: string, code?: string) {
    super(message)
    this.status = status
    this.code = code
  }
}

/** Base URL: same origin in production (API serves the web build); Vite proxy in dev; Tauri sets window.__OSAMPIM_API__. */
export function apiBase(): string {
  const w = window as unknown as { __OSAMPIM_API__?: string }
  return (w.__OSAMPIM_API__ ?? localStorage.getItem('osampim.apiBase') ?? '').replace(/\/$/, '')
}

let refreshing: Promise<boolean> | null = null

async function refreshTokens(): Promise<boolean> {
  const { refreshToken, setAuth, clear } = useSession.getState()
  if (!refreshToken) return false
  if (!refreshing) {
    refreshing = (async () => {
      try {
        const res = await fetch(`${apiBase()}/api/auth/refresh`, {
          method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ refreshToken }),
        })
        if (!res.ok) {
          // Another tab may have just swapped the same token: use the one it saved instead of signing out.
          await useSession.persist.rehydrate()
          if (useSession.getState().refreshToken !== refreshToken) return true
          clear(); return false
        }
        setAuth((await res.json()) as AuthResponse)
        return true
      } catch { return false } finally { refreshing = null }
    })()
  }
  return refreshing
}

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE' | 'PATCH'
  body?: unknown
  query?: Record<string, string | number | boolean | undefined | null>
  /** Sent as X-Reason and stored in the audit log (voids, adjustments…). */
  reason?: string
  auth?: boolean
  signal?: AbortSignal
  /** Extra headers, e.g. Idempotency-Key and X-Offline-At on outbox replays. */
  headers?: Record<string, string>
}

export async function api<T = unknown>(path: string, opts: RequestOptions = {}, retry = true): Promise<T> {
  const { accessToken } = useSession.getState()
  const url = new URL(apiBase() + path, window.location.origin)
  if (opts.query) for (const [k, v] of Object.entries(opts.query)) if (v !== undefined && v !== null && v !== '') url.searchParams.set(k, String(v))

  const headers: Record<string, string> = { Accept: 'application/json' }
  if (opts.body !== undefined) headers['Content-Type'] = 'application/json'
  if (opts.auth !== false && accessToken) headers.Authorization = `Bearer ${accessToken}`
  if (opts.reason) headers['X-Reason'] = opts.reason
  if (opts.headers) Object.assign(headers, opts.headers)

  let res: Response
  try {
    res = await fetch(url.toString(), { method: opts.method ?? 'GET', headers, body: opts.body === undefined ? undefined : JSON.stringify(opts.body), signal: opts.signal })
  } catch (e) {
    useSession.getState().setOnline(false)
    throw new ApiError(0, 'Cannot reach the server. Check the network connection.', 'offline')
  }
  useSession.getState().setOnline(true)

  if (res.status === 401 && retry && opts.auth !== false && (await refreshTokens())) return api<T>(path, opts, false)

  if (!res.ok) {
    let message = res.statusText || 'Request failed'
    let code: string | undefined
    try {
      const problem = await res.json()
      message = problem.detail ?? problem.message ?? problem.title ?? message
      code = problem.code
    } catch { /* no body */ }
    if (res.status === 401) useSession.getState().clear()
    throw new ApiError(res.status, message, code)
  }
  if (res.status === 204) return undefined as T
  const text = await res.text()
  return (text ? JSON.parse(text) : undefined) as T
}

export const get = <T,>(path: string, query?: RequestOptions['query']) => api<T>(path, { query })
export const post = <T,>(path: string, body?: unknown, reason?: string) => api<T>(path, { method: 'POST', body, reason })
export const put = <T,>(path: string, body?: unknown, reason?: string) => api<T>(path, { method: 'PUT', body, reason })
export const del = <T,>(path: string, reason?: string) => api<T>(path, { method: 'DELETE', reason })
