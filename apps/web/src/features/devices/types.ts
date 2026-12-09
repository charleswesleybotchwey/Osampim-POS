export interface Clock {
  id: string; branchId: string; branchName: string; serialNumber: string; name: string; status: 'Pending' | 'Active' | 'Disabled'; online: boolean
  lastSeenAt?: string | null; lastIp?: string | null; lockToIp: boolean; allowedIp?: string | null; punchCount: number; lastPunchAt?: string | null
  commandsWaiting: number; createdAt: string; acceptedAt?: string | null; acceptedByName?: string | null
}
export interface ClockStaff { employeeNumber: string; name: string; branchId?: string | null; pin?: number | null; active: boolean }
export interface SyncResult { pinsGiven: number; queued: number; removed: number; clocks: number }
export interface Punch { id: string; clockName: string; pin: number; employeeNumber?: string | null; name?: string | null; punchedAt: string; outcome: string; receivedAt: string }
export interface ClockCommand { id: string; seq: number; command: string; status: string; createdAt: string; sentAt?: string | null; doneAt?: string | null; returnCode?: number | null }

export type KeyStatus = 'Active' | 'Returned' | 'Lost' | 'Voided' | 'Expired'
export interface KeyCard {
  id: string; stayId: string; roomNumber: string; guestName: string; cardNumber?: string | null; validFrom: string; validUntil: string; status: KeyStatus; method: 'Encoder' | 'Manual'
  issuedAt: string; issuedByName: string; terminal?: string | null; closedAt?: string | null; closedByName?: string | null; closedReason?: string | null; needsRecut: boolean
}
export interface EncodeValues { room: string; from: string; until: string; guest: string }
export interface StayKeys { stayId: string; reservationNumber: string; roomNumber: string; guestName: string; arrival: string; departure: string; inHouse: boolean; activeKeys: number; needsRecut: boolean; keys: KeyCard[]; encode: EncodeValues }
export interface InHouseKeys { stayId: string; roomNumber: string; guestName: string; departure: string; activeKeys: number; needsRecut: boolean }
