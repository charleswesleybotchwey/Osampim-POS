// Sprint 5.1 — licence, API keys and webhooks (mirrors Osampim.Modules.Platform.Services).
export type LicenceStatus = 'Trial' | 'Active' | 'Grace' | 'Expired' | 'TrialEnded' | 'Invalid'

export interface Licence {
  status: LicenceStatus
  plan: string
  customer: string | null
  expires: string | null
  daysLeft: number | null
  limits: { branches: number; users: number; terminals: number }
  features: string[]
  allFeatures: { key: string; name: string; included: boolean }[]
  message: string
  licenceId: string | null
  installedAt: string
  licenceInstalledAt: string | null
  licenceInstalledByName: string | null
  inUse: Record<string, number>
  enforced: boolean
}

export interface ApiKey {
  id: string
  name: string
  prefix: string
  scopes: string[]
  branchId: string | null
  createdAt: string
  createdByName: string
  lastUsedAt: string | null
  expiresOn: string | null
  revokedAt: string | null
}

export interface Webhook {
  id: string
  name: string
  url: string
  events: string[]
  active: boolean
  createdAt: string
  createdByName: string
  failCount: number
  lastSuccessAt: string | null
  lastFailureAt: string | null
  lastError: string | null
}

export interface Delivery {
  id: string
  event: string
  status: 'Pending' | 'Sent' | 'Failed'
  attempts: number
  nextAttemptAt: string
  lastStatusCode: number | null
  lastError: string | null
  createdAt: string
  sentAt: string | null
}

export const SCOPES: { key: string; label: string }[] = [
  { key: 'catalogue.read', label: 'Outlets and menus' },
  { key: 'rooms.read', label: 'Room types, rates and availability' },
  { key: 'reservations.read', label: 'Read bookings' },
  { key: 'reservations.write', label: 'Make bookings' },
  { key: 'reports.read', label: 'Daily figures' },
  { key: 'memberships.read', label: 'Member standing' },
]

export const EVENTS: { key: string; label: string }[] = [
  { key: 'reservation.changed', label: 'Booking made or changed' },
  { key: 'order.closed', label: 'Bill paid' },
  { key: 'order.refunded', label: 'Bill refunded' },
  { key: 'payment.received', label: 'Online payment received' },
  { key: 'membership.changed', label: 'Membership joined, renewed, lapsed or cancelled' },
  { key: 'membership.payment', label: 'Membership payment' },
]
