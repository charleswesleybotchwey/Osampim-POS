import { Navigate, Outlet, useLocation } from 'react-router-dom'
import { useSession } from '@/stores/session'

export function RequireAuth() {
  const { accessToken, user } = useSession()
  const location = useLocation()
  if (!accessToken || !user) return <Navigate to="/login" replace state={{ from: location.pathname }} />
  if (user.mustChangePassword && location.pathname !== '/change-password') return <Navigate to="/change-password" replace />
  return <Outlet />
}

export function RequirePermission({ permission }: { permission: string }) {
  const has = useSession((s) => s.has)
  if (!has(permission)) return <Navigate to="/" replace />
  return <Outlet />
}
