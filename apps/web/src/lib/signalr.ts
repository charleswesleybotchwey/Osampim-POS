import * as signalR from '@microsoft/signalr'
import { apiBase } from './api'
import { useSession } from '@/stores/session'

let connection: signalR.HubConnection | null = null

/** One shared hub connection for the app; reconnects automatically and re-sends the current token. */
export function getHub(): signalR.HubConnection {
  if (connection) return connection
  connection = new signalR.HubConnectionBuilder()
    .withUrl(`${apiBase()}/hubs/notifications`, { accessTokenFactory: () => useSession.getState().accessToken ?? '' })
    .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
    .configureLogging(signalR.LogLevel.Warning)
    .build()
  return connection
}

export async function startHub() {
  const hub = getHub()
  if (hub.state === signalR.HubConnectionState.Disconnected) {
    try { await hub.start() } catch { /* retried by the caller on next login / reconnect */ }
  }
  return hub
}

export async function stopHub() {
  if (connection) { try { await connection.stop() } catch { /* ignore */ } }
}
