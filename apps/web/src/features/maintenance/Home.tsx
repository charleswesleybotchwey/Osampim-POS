import { Navigate } from 'react-router-dom'
import { useSession } from '@/stores/session'

/** Managers land on the overview; everyone else who reports faults lands on the tickets. */
export function MaintenanceHome() {
  const has = useSession((s) => s.has)
  return <Navigate to={has('maintenance.view') ? 'overview' : 'tickets'} replace />
}
