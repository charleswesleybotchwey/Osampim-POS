// Sprint 4.2 — booking site, QR ordering and channel manager (mirrors Osampim.Modules.Portal.Dtos and FrontDesk.Contracts).

export type QrKind = 'Table' | 'Pickup'
export type RequestKind = 'Order' | 'CallWaiter' | 'Bill'
export type RequestStatus = 'Pending' | 'Accepted' | 'Rejected' | 'Done' | 'Expired'
export type EnquiryKind = 'Event' | 'Group' | 'General'
export type EnquiryStatus = 'New' | 'Contacted' | 'Converted' | 'Closed'
export type BookingState = 'Held' | 'Confirmed' | 'Cancelled' | 'Expired' | 'Completed'
export type PushStatus = 'Pending' | 'Sent' | 'Failed'
export type MappingKind = 'Room' | 'Rate'

export interface OnlineRoomType { id: string; code: string; name: string; description: string | null; bedType: string | null; baseOccupancy: number; maxAdults: number; maxChildren: number; maxOccupancy: number; amenities: string[]; photos: string[] }
export interface OnlineRatePlan { id: string; code: string; name: string; description: string | null; includesBreakfast: boolean; pricesIncludeTax: boolean; minNights: number; depositPercent: number; freeCancellationHours: number; cancellationFeePercent: number }
export interface OnlineOffer { roomTypeId: string; ratePlanId: string; available: number; nights: { date: string; rate: number }[]; total: number; taxTotal: number; grandTotal: number; deposit: number }
export interface OnlineSearchResult { arrival: string; departure: string; nights: number; roomTypes: OnlineRoomType[]; plans: OnlineRatePlan[]; offers: OnlineOffer[]; notices: string[] }

export interface PublicSite {
  branchCode: string; branchName: string; currency: string; title: string; tagline: string | null; about: string | null; address: string | null; phone: string | null; email: string | null
  whatsApp: string | null; heroImageUrl: string | null; accentColor: string | null; bookingEnabled: boolean; enquiriesEnabled: boolean; terms: string | null; paymentInstructions: string | null
  holdHours: number; roomTypes: OnlineRoomType[]; branches: { code: string; name: string }[]
}
export interface OnlineBookingView {
  reservationId: string; number: string; status: string; guestName: string; arrival: string; departure: string; nights: number; eta: string | null; specialRequests: string | null
  rooms: { roomType: string; ratePlan: string; includesBreakfast: boolean; adults: number; children: number; total: number }[]
  total: number; depositRequired: number; depositPaid: number; freeCancellationUntil: string; cancellationFeeNow: number; canCancel: boolean; cancelReason: string | null
}
export interface PublicBooking { token: string; booking: OnlineBookingView; state: BookingState; holdUntil: string | null; currency: string; siteTitle: string; paymentInstructions: string | null; phone: string | null; email: string | null; whatsApp: string | null; pay?: PublicPayOptions | null }
/** Paying the deposit online through the hotel's payment gateway. */
export interface PublicPayOptions { amountDue: number; mobileMoney: boolean; card: boolean; networks: string[] }
export interface PublicCharge { id: string; status: 'Pending' | 'Succeeded' | 'Failed' | 'Expired' | 'Refunded' | 'PartRefunded'; message?: string | null; checkoutUrl?: string | null; needsOtp: boolean; amount: number; network?: string | null; phoneMasked?: string | null }

export interface MenuOption { id: string; name: string; priceDelta: number }
export interface MenuOptionGroup { id: string; name: string; minSelect: number; maxSelect: number; options: MenuOption[] }
export interface MenuItem { id: string; categoryId: string; name: string; description: string | null; imageUrl: string | null; price: number; soldOut: boolean; groups: MenuOptionGroup[] }
export interface PublicMenu { categories: { id: string; name: string; imageUrl: string | null; sortOrder: number }[]; items: MenuItem[] }
export interface PublicQr { token: string; kind: QrKind; label: string; outletName: string; siteTitle: string; accentColor: string | null; currency: string; ordering: boolean; menu: PublicMenu }
export interface RequestItem { productId: string; name: string; qty: number; unitPrice: number; modifierIds: string[]; modifiers: string[]; notes: string | null; lineTotal: number }
export interface PublicRequest { id: string; kind: RequestKind; status: RequestStatus; createdAt: string; handledAt: string | null; rejectReason: string | null; orderNumber: string | null; items: RequestItem[]; estimatedTotal: number }

// ---- staff ----
export interface Site {
  id: string | null; branchId: string; branchCode: string; title: string; tagline: string | null; about: string | null; address: string | null; phone: string | null; email: string | null
  whatsApp: string | null; heroImageUrl: string | null; accentColor: string | null; bookingEnabled: boolean; holdHours: number; paymentInstructions: string | null; terms: string | null
  enquiriesEnabled: boolean; qrEnabled: boolean; qrOrdering: boolean; qrSendToKitchen: boolean; updatedAt: string | null; updatedByName: string | null; publicUrl: string | null
  wifiName: string | null; wifiPassword: string | null; checkoutTime: string | null; roomServiceOutletId: string | null
}
export interface ImageRef { id: string; url: string; fileName: string; contentType: string; size: number; uploadedAt: string }
export interface QrPoint { id: string; outletId: string; tableId: string | null; kind: QrKind; label: string; token: string; path: string; isActive: boolean; createdAt: string }
export interface GuestRequest {
  id: string; outletId: string; tableId: string | null; label: string; kind: RequestKind; status: RequestStatus; customerName: string | null; customerPhone: string | null; note: string | null
  items: RequestItem[]; itemCount: number; estimatedTotal: number; createdAt: string; handledAt: string | null; handledByName: string | null; rejectReason: string | null; orderId: string | null; orderNumber: string | null
}
export interface OnlineBooking {
  id: string; reservationId: string; number: string; guestName: string; email: string | null; phone: string | null; arrival: string; departure: string; grandTotal: number; depositRequired: number
  state: BookingState; lastStatus: string; holdUntil: string | null; createdAt: string; confirmedAt: string | null; link: string
}
export interface Enquiry { id: string; kind: EnquiryKind; name: string; phone: string | null; email: string | null; eventDate: string | null; guests: number | null; message: string; status: EnquiryStatus; staffNote: string | null; createdAt: string; handledAt: string | null; handledByName: string | null }
export interface Channel {
  id: string; branchId: string; name: string; source: string; keyPrefix: string; webhookUrl: string | null; pushAvailability: boolean; pushReservations: boolean; horizonDays: number; isActive: boolean
  createdAt: string; lastInboundAt: string | null; lastPushAt: string | null; lastError: string | null; pendingPushes: number; failedPushes: number
}
export interface ChannelSecrets { channel: Channel; apiKey: string; webhookSecret: string }
export interface Mapping { kind: MappingKind; externalCode: string; internalId: string; internalCode: string | null; internalName: string | null }
export interface Push { id: string; topic: string; fromDate: string | null; toDate: string | null; reservationId: string | null; status: PushStatus; attempts: number; nextAttemptAt: string; lastError: string | null; responseCode: number | null; createdAt: string; sentAt: string | null }
export interface ChannelLog { id: string; action: string; externalReference: string | null; ok: boolean; message: string; reservationId: string | null; at: string }
export interface Overview { pendingRequests: number; heldBookings: number; bookingsToday: number; newEnquiries: number; activeChannels: number; failedPushes: number; siteReady: boolean; bookingEnabled: boolean; qrEnabled: boolean }

/** The hotel guide shown on guests' stay pages. */
export type GuideCategory = 'Hotel' | 'Dining' | 'Wellness' | 'Transport' | 'Explore' | 'Emergency'
export interface GuideEntry { id: string; branchId: string; category: GuideCategory; title: string; body: string; hours: string | null; phone: string | null; url: string | null; sortOrder: number; isActive: boolean; updatedAt: string; updatedByName: string | null }
