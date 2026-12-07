import { useQuery } from '@tanstack/react-query'
import { get } from '@/lib/api'
import type { Corporate, Guest, RatePlan, Room, RoomType } from './types'

export const useRoomTypes = () => useQuery({ queryKey: ['fd-room-types'], queryFn: () => get<RoomType[]>('/api/frontdesk/room-types'), staleTime: 60_000 })
export const useRooms = () => useQuery({ queryKey: ['fd-rooms'], queryFn: () => get<Room[]>('/api/frontdesk/rooms'), staleTime: 30_000 })
export const useRatePlans = () => useQuery({ queryKey: ['fd-rate-plans'], queryFn: () => get<RatePlan[]>('/api/frontdesk/rate-plans'), staleTime: 60_000 })
export const useCorporates = () => useQuery({ queryKey: ['fd-corporates'], queryFn: () => get<Corporate[]>('/api/frontdesk/corporates'), staleTime: 60_000 })
export const useGuestSearch = (search: string, enabled = true) => useQuery({ queryKey: ['fd-guests', search], enabled, queryFn: () => get<Guest[]>('/api/frontdesk/guests', { search, take: 20 }) })
