import { create } from 'zustand'
import { persist } from 'zustand/middleware'

export interface UserProfile {
  id: string
  username: string
  fullName: string
  email?: string | null
  phone?: string | null
  mustChangePassword: boolean
  language: string
  roles: string[]
  permissions: string[]
  companyId: string
  branchId?: string | null
  branchName?: string | null
  outletId?: string | null
  outletName?: string | null
  terminalId?: string | null
  terminalCode?: string | null
}

export interface AuthResponse {
  accessToken: string
  accessTokenExpiresAt: string
  refreshToken: string
  user: UserProfile
}

interface SessionState {
  accessToken: string | null
  refreshToken: string | null
  user: UserProfile | null
  /** Secret that identifies this device as a registered terminal. Set once during device setup. */
  deviceKey: string | null
  online: boolean
  setAuth: (auth: AuthResponse) => void
  setUser: (user: UserProfile) => void
  setDeviceKey: (key: string | null) => void
  setOnline: (online: boolean) => void
  clear: () => void
  has: (permission: string) => boolean
}

export const useSession = create<SessionState>()(
  persist(
    (set, get) => ({
      accessToken: null,
      refreshToken: null,
      user: null,
      deviceKey: null,
      online: typeof navigator === 'undefined' ? true : navigator.onLine,
      setAuth: (auth) => set({ accessToken: auth.accessToken, refreshToken: auth.refreshToken, user: auth.user }),
      setUser: (user) => set({ user }),
      setDeviceKey: (deviceKey) => set({ deviceKey }),
      setOnline: (online) => set({ online }),
      clear: () => set({ accessToken: null, refreshToken: null, user: null }),
      has: (permission) => {
        const p = get().user?.permissions ?? []
        // "a|b" means either (used for pages several roles reach, e.g. the facility desk).
        return p.includes('*') || permission.split('|').some((x) => p.includes(x))
      },
    }),
    {
      name: 'osampim.session',
      partialize: (s) => ({ accessToken: s.accessToken, refreshToken: s.refreshToken, user: s.user, deviceKey: s.deviceKey }),
    },
  ),
)

if (typeof window !== 'undefined') {
  window.addEventListener('online', () => useSession.getState().setOnline(true))
  window.addEventListener('offline', () => useSession.getState().setOnline(false))
  // Sign-in tokens are swapped on every refresh and an old one used again ends every session, so all tabs share the newest.
  window.addEventListener('storage', (e) => { if (e.key === 'osampim.session') void useSession.persist.rehydrate() })
}
