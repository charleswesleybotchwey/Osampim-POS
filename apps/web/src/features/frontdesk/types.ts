export type HousekeepingStatus = 'Clean' | 'Dirty' | 'Inspected'
export type BlockKind = 'OutOfOrder' | 'OutOfService'
export type RatePlanKind = 'Rack' | 'Corporate' | 'Package' | 'Promotional' | 'Group'
export type ReservationKind = 'Individual' | 'Group' | 'Corporate' | 'WalkIn'
export type ReservationStatus = 'Tentative' | 'Confirmed' | 'CheckedIn' | 'CheckedOut' | 'Cancelled' | 'NoShow'
export type BookingSource = 'Direct' | 'Phone' | 'Email' | 'WalkIn' | 'Website' | 'BookingCom' | 'Expedia' | 'Airbnb' | 'TravelAgent' | 'Corporate' | 'Other'
export type DepositMethod = 'Cash' | 'MobileMoney' | 'Card' | 'BankTransfer'

export interface RoomType { id: string; code: string; name: string; description?: string | null; bedType?: string | null; baseOccupancy: number; maxAdults: number; maxChildren: number; maxOccupancy: number; amenities: string[]; sortOrder: number; isActive: boolean; roomCount: number; photos?: string[] }
export interface RoomBlock { id: string; roomId: string; kind: BlockKind; from: string; to: string; reason: string }
export interface Room { id: string; number: string; roomTypeId: string; roomTypeName: string; floor: number; building?: string | null; features?: string | null; housekeeping: HousekeepingStatus; isOccupied: boolean; isActive: boolean; sortOrder: number; notes?: string | null; currentBlock?: RoomBlock | null }
export interface RatePlanPrice { roomTypeId: string; rate: number; weekendRate?: number | null; extraAdult: number; extraChild: number }
export interface RateSeason { id?: string | null; name: string; from: string; to: string; roomTypeId?: string | null; adjustPercent: number; fixedRate?: number | null }
export interface RatePlan { id: string; code: string; name: string; kind: RatePlanKind; description?: string | null; pricesIncludeTax: boolean; includesBreakfast: boolean; corporateAccountId?: string | null; minNights: number; validFrom?: string | null; validTo?: string | null; depositPercent: number; freeCancellationHours: number; cancellationFeePercent: number; noShowNights: number; isActive: boolean; sortOrder: number; prices: RatePlanPrice[]; seasons: RateSeason[]; isOnline?: boolean }
export interface Corporate { id: string; code: string; name: string; contactName?: string | null; phone?: string | null; email?: string | null; tin?: string | null; address?: string | null; creditLimit: number; paymentTermsDays: number; defaultRatePlanId?: string | null; isActive: boolean; notes?: string | null }
export interface Guest { id: string; fullName: string; phone?: string | null; email?: string | null; nationality?: string | null; idType?: string | null; idNumber?: string | null; address?: string | null; corporateAccountId?: string | null; isVip: boolean; notes?: string | null; stays: number }

export interface Night { date: string; rate: number; isOverride: boolean }
export interface Quote { rooms: { roomTypeId: string; ratePlanId: string; nights: Night[]; total: number; deposit: number }[]; total: number; taxes: { code: string; name: string; rate: number; amount: number }[]; taxTotal: number; grandTotal: number; depositRequired: number; shortages: { roomTypeId: string; roomTypeName: string; date: string; available: number; requested: number }[]; warnings: string[] }

export interface CalendarBooking { reservationRoomId: string; reservationId: string; number: string; status: ReservationStatus; kind: ReservationKind; guestName: string; roomTypeId: string; roomId?: string | null; arrival: string; departure: string; adults: number; children: number; depositBalance: number; depositRequired: number }
export interface Calendar { from: string; days: number; roomTypes: { id: string; code: string; name: string; rooms: { id: string; number: string; floor: number; housekeeping: HousekeepingStatus; isOccupied: boolean }[]; available: number[] }[]; bookings: CalendarBooking[]; blocks: RoomBlock[] }

export interface ReservationRoom { id: string; roomTypeId: string; roomTypeName: string; ratePlanId: string; ratePlanName: string; roomId?: string | null; roomNumber?: string | null; arrival: string; departure: string; adults: number; children: number; guestName?: string | null; isCancelled: boolean; total: number; nights: Night[] }
export interface Deposit { id: string; amount: number; method: DepositMethod; reference?: string | null; note?: string | null; refundOfId?: string | null; receivedAt: string; receivedBy?: string | null; gatewayChargeId?: string | null }
export interface Reservation {
  id: string; number: string; kind: ReservationKind; status: ReservationStatus; source: BookingSource; externalReference?: string | null; guest: Guest; corporateAccountId?: string | null; corporateName?: string | null; groupName?: string | null
  arrival: string; departure: string; nights: number; eta?: string | null; notes?: string | null; specialRequests?: string | null; totalAmount: number; depositRequired: number; depositBalance: number
  confirmedAt?: string | null; cancelledAt?: string | null; cancelReason?: string | null; cancellationFee: number; noShowAt?: string | null; noShowFee: number; version: number; createdAt: string; rooms: ReservationRoom[]; deposits: Deposit[]
}
export interface ReservationSummary { id: string; number: string; kind: ReservationKind; status: ReservationStatus; source: BookingSource; guestName: string; guestPhone?: string | null; corporateName?: string | null; groupName?: string | null; arrival: string; departure: string; rooms: number; roomNumbers: string; totalAmount: number; depositRequired: number; depositBalance: number }

export const STATUS_LABEL: Record<ReservationStatus, string> = { Tentative: 'Tentative', Confirmed: 'Confirmed', CheckedIn: 'In house', CheckedOut: 'Checked out', Cancelled: 'Cancelled', NoShow: 'No-show' }
export const STATUS_VARIANT: Record<ReservationStatus, 'warning' | 'accent' | 'success' | 'secondary' | 'destructive'> = { Tentative: 'warning', Confirmed: 'accent', CheckedIn: 'success', CheckedOut: 'secondary', Cancelled: 'destructive', NoShow: 'destructive' }
export const KIND_LABEL: Record<ReservationKind, string> = { Individual: 'Individual', Group: 'Group', Corporate: 'Corporate', WalkIn: 'Walk-in' }
export const SOURCE_LABEL: Record<BookingSource, string> = { Direct: 'Direct', Phone: 'Phone', Email: 'Email', WalkIn: 'Walk-in', Website: 'Website', BookingCom: 'Booking.com', Expedia: 'Expedia', Airbnb: 'Airbnb', TravelAgent: 'Travel agent', Corporate: 'Corporate', Other: 'Other' }
export const DEPOSIT_LABEL: Record<DepositMethod, string> = { Cash: 'Cash', MobileMoney: 'Mobile money', Card: 'Card', BankTransfer: 'Bank transfer' }
export const ID_TYPES = ['Ghana Card', 'Passport', "Driver's licence", 'Voter ID', 'ECOWAS card', 'Other']

export const addDays = (iso: string, n: number) => { const d = new Date(`${iso}T00:00:00`); d.setDate(d.getDate() + n); return d.toLocaleDateString('en-CA') }
export const nightsBetween = (a: string, b: string) => Math.round((new Date(`${b}T00:00:00`).getTime() - new Date(`${a}T00:00:00`).getTime()) / 86_400_000)
export const fmtDay = (iso: string, opts: Intl.DateTimeFormatOptions = { day: 'numeric', month: 'short' }) => new Date(`${iso}T00:00:00`).toLocaleDateString('en-GH', opts)
export const todayIso = () => new Date().toLocaleDateString('en-CA')
