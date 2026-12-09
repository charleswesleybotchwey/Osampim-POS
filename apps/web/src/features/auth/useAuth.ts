import { useMutation } from '@tanstack/react-query'
import { useNavigate } from 'react-router-dom'
import { api } from '@/lib/api'
import { startHub } from '@/lib/signalr'
import { kvSet } from '@/lib/db'
import { useSession, type AuthResponse } from '@/stores/session'
import { useCart } from '@/features/pos/store'
import { useSync } from '@/features/sync/engine'

export interface TerminalBootstrap {
  company: { name: string; currency: string }
  branch: { id: string; code: string; name: string; currency: string }
  outlet: { id: string; code: string; name: string; type: string }
  terminal: { id: string; code: string; name: string; allowOffline: boolean; receiptPrinter?: string | null; nextLocalSequence?: number; hardware?: import('@/lib/hardware').TerminalHardware | null }
  outlets: unknown[]
  taxes: unknown[]
  settings: Record<string, string>
}

async function afterLogin(auth: AuthResponse) {
  useSession.getState().setAuth(auth)
  await kvSet('session.user', auth.user)
  void startHub()
}

export function usePasswordLogin() {
  const navigate = useNavigate()
  const deviceKey = useSession((s) => s.deviceKey)
  return useMutation({
    mutationFn: (v: { username: string; password: string }) =>
      api<AuthResponse>('/api/auth/login', { method: 'POST', auth: false, body: { ...v, deviceKey, deviceInfo: navigator.userAgent.slice(0, 200) } }),
    onSuccess: async (auth) => {
      await afterLogin(auth)
      navigate(auth.user.mustChangePassword ? '/change-password' : '/', { replace: true })
    },
  })
}

export function usePinLogin() {
  const navigate = useNavigate()
  const deviceKey = useSession((s) => s.deviceKey)
  return useMutation({
    mutationFn: (v: { username: string; pin: string }) =>
      api<AuthResponse>('/api/auth/pin', { method: 'POST', auth: false, body: { ...v, deviceKey, deviceInfo: navigator.userAgent.slice(0, 200) } }),
    onSuccess: async (auth) => {
      await afterLogin(auth)
      navigate('/', { replace: true })
    },
  })
}

/** Validates a device key against the server and caches the terminal bootstrap for offline use. */
export function useDeviceSetup() {
  return useMutation({
    mutationFn: async (deviceKey: string) => {
      const boot = await api<TerminalBootstrap>('/api/terminals/bootstrap', { auth: false, query: { deviceKey } })
      useSession.getState().setDeviceKey(deviceKey)
      await kvSet('terminal.bootstrap', boot)
      // A reinstalled or reset device continues the terminal's receipt numbers instead of reusing them.
      if (boot.terminal.nextLocalSequence) useCart.getState().ensureSequence(boot.terminal.nextLocalSequence)
      useSync.setState({ allowOffline: boot.terminal.allowOffline })
      return boot
    },
  })
}
