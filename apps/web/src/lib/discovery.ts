import { isDesktopApp } from './printer'
import { apiBase } from './api'

/**
 * Sprint 5.4 — the desktop app finds Osampim servers on the network by itself (a UDP broadcast the server answers), remembers which
 * server it joined, and if that server's address changes (a new IP from the router) finds it again on start-up.
 */
export interface FoundServer { name: string; id: string; url: string; version: string }

const SERVER_ID = 'osampim.serverId'

export async function discoverServers(timeoutMs = 1500): Promise<FoundServer[]> {
  if (!isDesktopApp()) return []
  const { invoke } = await import('@tauri-apps/api/core')
  return invoke<FoundServer[]>('discover_servers', { timeoutMs })
}

export function chooseServer(s: FoundServer) {
  localStorage.setItem('osampim.apiBase', s.url)
  localStorage.setItem(SERVER_ID, s.id)
}

async function reachable(base: string): Promise<boolean> {
  try {
    const c = new AbortController(); const t = setTimeout(() => c.abort(), 3000)
    const r = await fetch(base + '/health', { signal: c.signal, cache: 'no-store' })
    clearTimeout(t)
    return r.ok
  } catch { return false }
}

/** On start-up in the desktop app: if the saved server does not answer, look for the same server at a new address and switch to it. */
export async function findMovedServer(): Promise<void> {
  const id = localStorage.getItem(SERVER_ID)
  const base = apiBase()
  if (!isDesktopApp() || !id || !base || await reachable(base)) return
  const same = (await discoverServers(2000).catch(() => [])).find((s) => s.id === id)
  if (same && same.url !== base) { chooseServer(same); window.location.reload() }
}
