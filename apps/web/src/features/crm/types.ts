export interface TierRef { id: string; name: string; color: string | null; isVip: boolean }
export interface GuestCard {
  id: string; fullName: string; phone: string | null; email: string | null; corporateName: string | null; isVip: boolean; membershipNumber: string | null; tier: TierRef | null
  pointsBalance: number; pointsValue: number; visits: number; totalSpend: number; lastVisitAt: string | null; preferences: string | null; birthday: string | null
}
export interface Consent { email: boolean; sms: boolean; whatsApp: boolean; doNotContact: boolean; updatedAt: string | null; source: string | null }
export interface Activity { id: string; channel: 'Stay' | 'Pos' | 'Event'; reference: string; description: string; amount: number; points: number; occurredAt: string; reversal: boolean }
export type PointsKind = 'Earn' | 'Bonus' | 'Adjust' | 'Redeem' | 'RedeemReversal' | 'Reverse' | 'Expire'
export interface PointsEntry { id: string; kind: PointsKind; points: number; value: number; remaining: number; expiresOn: string | null; description: string; at: string; byName: string }
export interface StayRef { reservationId: string; number: string; status: string; arrival: string; departure: string; rooms: string; total: number }
export interface Profile {
  card: GuestCard; nationality: string | null; address: string | null; corporateAccountId: string | null; notes: string | null; crmNotes: string | null; anniversary: string | null
  enrolledAt: string | null; tierLocked: boolean; tierNote: string | null; consent: Consent; pointsEarned: number; pointsRedeemed: number; spendLast12Months: number
  nextTier: TierRef | null; spendToNextTier: number | null; nextPointsExpiry: string | null; pointsExpiringSoon: number; firstVisitAt: string | null
  activity: Activity[]; points: PointsEntry[]; stays: StayRef[]; vouchers: Voucher[]; feedback: FeedbackSummary[]; messages: Message[]; possibleDuplicates: GuestCard[]
}
export interface SaveProfile {
  fullName: string; phone: string | null; email: string | null; nationality: string | null; address: string | null; corporateAccountId: string | null; notes: string | null
  birthday: string | null; anniversary: string | null; preferences: string | null; crmNotes: string | null; enrol?: boolean | null; consent?: { email: boolean; sms: boolean; whatsApp: boolean; source: string } | null
}
export interface LoyaltySettings { pointsPerCedi: number; pointValue: number; expiryMonths: number; minRedeem: number; enrolBonus: number; channels: string[] }
export interface Tier { id: string; name: string; rank: number; minSpend: number; earnMultiplier: number; isVip: boolean; benefits: string | null; color: string | null; isActive: boolean; members: number }
export interface UpcomingDate { guestId: string; fullName: string; kind: 'Birthday' | 'Anniversary'; date: string; inDays: number; tier: string | null }
export interface LoyaltyDashboard {
  members: number; newMembers30: number; pointsOutstanding: number; liabilityValue: number; earned30: number; redeemed30: number; expiring60: number
  tiers: Tier[]; topGuests: GuestCard[]; upcoming: UpcomingDate[]; repeatRatePercent: number
}
export type VoucherKind = 'Gift' | 'Promotional'
export type VoucherStatus = 'Active' | 'Redeemed' | 'Expired' | 'Cancelled'
export interface Voucher {
  id: string; code: string; kind: VoucherKind; value: number; balance: number; guestId: string | null; issuedToName: string | null; expiresOn: string | null; status: VoucherStatus
  price: number; issuedAt: string; issuedByName: string; note: string | null; cancelReason: string | null; uses: { id: string; amount: number; reference: string; at: string; reversed: boolean }[]
}
export type DiscountKind = 'Percent' | 'Amount'
export interface Coupon {
  id: string; code: string; description: string; discountType: DiscountKind; discountValue: number; minSpend: number; maxDiscount: number | null; validFrom: string | null; validTo: string | null
  usageLimit: number | null; perGuestLimit: number | null; membersOnly: boolean; isActive: boolean; uses: number; discountGiven: number
}
export type FeedbackKind = 'Compliment' | 'Complaint' | 'Suggestion' | 'Survey'
export type FeedbackChannel = 'InPerson' | 'Phone' | 'Email' | 'WhatsApp' | 'Online' | 'SurveyCard'
export type FeedbackStatus = 'Open' | 'InProgress' | 'Resolved' | 'Closed'
export interface FeedbackSummary {
  id: string; number: string; kind: FeedbackKind; channel: FeedbackChannel; department: string; rating: number | null; subject: string; status: FeedbackStatus
  guestId: string | null; guestName: string | null; assignedToName: string | null; reportedAt: string; dueAt: string | null; overdue: boolean
}
export interface Feedback { summary: FeedbackSummary; contact: string | null; details: string | null; reference: string | null; resolvedAt: string | null; resolution: string | null; assignedTo: string | null; reportedByName: string; voucher: Voucher | null }
export interface FeedbackDashboard {
  open: number; overdue: number; complaints30: number; compliments30: number; averageRating30: number | null
  byDepartment: { department: string; complaints: number; compliments: number; averageRating: number | null; open: number }[]; attention: FeedbackSummary[]
}
export type CampaignKind = 'Manual' | 'Birthday' | 'Anniversary'
export type Channel = 'Email' | 'Sms' | 'WhatsApp'
export type CampaignStatus = 'Draft' | 'Sent' | 'Active' | 'Paused'
export interface Audience { tierId?: string | null; membersOnly?: boolean | null; lastVisitWithinDays?: number | null; noVisitForDays?: number | null; minSpend?: number | null; birthdayMonth?: number | null; preference?: string | null }
export interface Campaign {
  id: string; name: string; kind: CampaignKind; channel: Channel; subject: string | null; body: string; audience: Audience; status: CampaignStatus; sentAt: string | null
  recipients: number; skipped: number; sent: number; failed: number; queued: number; createdByName: string; createdAt: string
}
export interface AudiencePreview { matching: number; reachable: number; noConsent: number; noAddress: number; sample: string[]; sampleMessage: string }
export type MessageStatus = 'Queued' | 'Sent' | 'Failed' | 'Skipped'
export interface Message { id: string; channel: Channel; to: string; subject: string | null; body: string; status: MessageStatus; error: string | null; queuedAt: string; sentAt: string | null; guestId: string | null; guestName: string | null; campaignId: string | null }
export interface MessagingStatus { mode: string; emailReady: boolean; smsReady: boolean; whatsAppReady: boolean; queued: number; failed24h: number }
export interface Staff { id: string; name: string }
export interface Account { id: string; code: string; name: string }
