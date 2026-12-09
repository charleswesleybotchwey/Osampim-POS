using Osampim.Modules.Crm.Domain;

namespace Osampim.Modules.Crm.Contracts;

// ---------- profiles ----------
public sealed record TierRef(Guid Id, string Name, string? Color, bool IsVip);
/// <summary>Search result / POS lookup. Phone and e-mail are masked for users without crm.manage.</summary>
public sealed record GuestCardDto(Guid Id, string FullName, string? Phone, string? Email, string? CorporateName, bool IsVip, string? MembershipNumber, TierRef? Tier,
    decimal PointsBalance, decimal PointsValue, int Visits, decimal TotalSpend, DateTimeOffset? LastVisitAt, string? Preferences, DateOnly? Birthday);
public sealed record ConsentDto(bool Email, bool Sms, bool WhatsApp, bool DoNotContact, DateTimeOffset? UpdatedAt, string? Source);
public sealed record ActivityDto(Guid Id, string Channel, string Reference, string Description, decimal Amount, decimal Points, DateTimeOffset OccurredAt, bool Reversal);
public sealed record PointsEntryDto(Guid Id, PointsKind Kind, decimal Points, decimal Value, decimal Remaining, DateOnly? ExpiresOn, string Description, DateTimeOffset At, string ByName);
public sealed record StayRef(Guid ReservationId, string Number, string Status, DateOnly Arrival, DateOnly Departure, string Rooms, decimal Total);
public sealed record ProfileDto(GuestCardDto Card, string? Nationality, string? Address, Guid? CorporateAccountId, string? Notes, string? CrmNotes, DateOnly? Anniversary,
    DateTimeOffset? EnrolledAt, bool TierLocked, string? TierNote, ConsentDto Consent, decimal PointsEarned, decimal PointsRedeemed, decimal SpendLast12Months,
    TierRef? NextTier, decimal? SpendToNextTier, DateOnly? NextPointsExpiry, decimal PointsExpiringSoon, DateTimeOffset? FirstVisitAt,
    IReadOnlyList<ActivityDto> Activity, IReadOnlyList<PointsEntryDto> Points, IReadOnlyList<StayRef> Stays, IReadOnlyList<VoucherDto> Vouchers,
    IReadOnlyList<FeedbackSummaryDto> Feedback, IReadOnlyList<MessageDto> Messages, IReadOnlyList<GuestCardDto> PossibleDuplicates);
public sealed record SaveProfileRequest(string FullName, string? Phone, string? Email, string? Nationality, string? Address, Guid? CorporateAccountId, string? Notes,
    DateOnly? Birthday, DateOnly? Anniversary, string? Preferences, string? CrmNotes, bool? Enrol = null, ConsentRequest? Consent = null);
public sealed record ConsentRequest(bool Email, bool Sms, bool WhatsApp, string Source);
public sealed record TierOverrideRequest(Guid? TierId, string Reason);
public sealed record PointsAdjustRequest(Guid Id, decimal Points, string Reason);
public sealed record GuestListQuery(string? Search, Guid? TierId, bool? Members, string? Sort, int Take = 100);

// ---------- loyalty ----------
public sealed record LoyaltySettingsDto(decimal PointsPerCedi, decimal PointValue, int ExpiryMonths, decimal MinRedeem, decimal EnrolBonus, IReadOnlyList<string> Channels);
public sealed record TierDto(Guid Id, string Name, int Rank, decimal MinSpend, decimal EarnMultiplier, bool IsVip, string? Benefits, string? Color, bool IsActive, int Members);
public sealed record SaveTierRequest(string Name, int Rank, decimal MinSpend, decimal EarnMultiplier, bool IsVip, string? Benefits, string? Color, bool IsActive);
public sealed record LoyaltyDashboardDto(int Members, int NewMembers30, decimal PointsOutstanding, decimal LiabilityValue, decimal Earned30, decimal Redeemed30, decimal Expiring60,
    IReadOnlyList<TierDto> Tiers, IReadOnlyList<GuestCardDto> TopGuests, IReadOnlyList<UpcomingDateDto> Upcoming, decimal RepeatRatePercent);
public sealed record UpcomingDateDto(Guid GuestId, string FullName, string Kind, DateOnly Date, int InDays, string? Tier);

// ---------- vouchers and coupons ----------
public sealed record VoucherDto(Guid Id, string Code, VoucherKind Kind, decimal Value, decimal Balance, Guid? GuestId, string? IssuedToName, DateOnly? ExpiresOn, VoucherStatus Status,
    decimal Price, DateTimeOffset IssuedAt, string IssuedByName, string? Note, string? CancelReason, IReadOnlyList<VoucherUseDto> Uses);
public sealed record VoucherUseDto(Guid Id, decimal Amount, string Reference, DateTimeOffset At, bool Reversed);
public sealed record IssueVoucherRequest(Guid Id, VoucherKind Kind, decimal Value, decimal Price, Guid? PaidFromAccountId, Guid? GuestId, string? IssuedToName, DateOnly? ExpiresOn, string? Note);
public sealed record CancelRequest(string Reason, Guid? RefundFromAccountId = null);
public sealed record CouponDto(Guid Id, string Code, string Description, DiscountKind DiscountType, decimal DiscountValue, decimal MinSpend, decimal? MaxDiscount, DateOnly? ValidFrom,
    DateOnly? ValidTo, int? UsageLimit, int? PerGuestLimit, bool MembersOnly, bool IsActive, int Uses, decimal DiscountGiven);
public sealed record SaveCouponRequest(string Code, string Description, DiscountKind DiscountType, decimal DiscountValue, decimal MinSpend, decimal? MaxDiscount, DateOnly? ValidFrom,
    DateOnly? ValidTo, int? UsageLimit, int? PerGuestLimit, bool MembersOnly, bool IsActive);
public sealed record CouponCheckRequest(string Code, Guid? GuestId, decimal Subtotal);

// ---------- feedback ----------
public sealed record FeedbackSummaryDto(Guid Id, string Number, FeedbackKind Kind, FeedbackChannel Channel, string Department, int? Rating, string Subject, FeedbackStatus Status,
    Guid? GuestId, string? GuestName, string? AssignedToName, DateTimeOffset ReportedAt, DateTimeOffset? DueAt, bool Overdue);
public sealed record FeedbackDto(FeedbackSummaryDto Summary, string? Contact, string? Details, string? Reference, DateTimeOffset? ResolvedAt, string? Resolution, Guid? AssignedTo,
    string ReportedByName, VoucherDto? Voucher);
public sealed record LogFeedbackRequest(Guid Id, FeedbackKind Kind, FeedbackChannel Channel, string Department, int? Rating, string Subject, string? Details, string? Reference,
    Guid? GuestId, string? GuestName, string? Contact);
public sealed record AssignFeedbackRequest(Guid? UserId, FeedbackStatus? Status);
public sealed record ResolveFeedbackRequest(string Resolution, decimal? GoodwillVoucher, bool Close);
public sealed record FeedbackDashboardDto(int Open, int Overdue, int Complaints30, int Compliments30, decimal? AverageRating30, IReadOnlyList<DepartmentFeedback> ByDepartment,
    IReadOnlyList<FeedbackSummaryDto> Attention);
public sealed record DepartmentFeedback(string Department, int Complaints, int Compliments, decimal? AverageRating, int Open);

// ---------- campaigns and messages ----------
public sealed record AudienceFilter(Guid? TierId = null, bool? MembersOnly = null, int? LastVisitWithinDays = null, int? NoVisitForDays = null, decimal? MinSpend = null,
    int? BirthdayMonth = null, string? Preference = null);
public sealed record CampaignDto(Guid Id, string Name, CampaignKind Kind, MessageChannel Channel, string? Subject, string Body, AudienceFilter Audience, CampaignStatus Status,
    DateTimeOffset? SentAt, int Recipients, int Skipped, int Sent, int Failed, int Queued, string CreatedByName, DateTimeOffset CreatedAt);
public sealed record SaveCampaignRequest(string Name, CampaignKind Kind, MessageChannel Channel, string? Subject, string Body, AudienceFilter? Audience);
public sealed record AudiencePreviewDto(int Matching, int Reachable, int NoConsent, int NoAddress, IReadOnlyList<string> Sample, string SampleMessage);
public sealed record MessageDto(Guid Id, MessageChannel Channel, string To, string? Subject, string Body, MessageStatus Status, string? Error, DateTimeOffset QueuedAt, DateTimeOffset? SentAt,
    Guid? GuestId, string? GuestName, Guid? CampaignId);
public sealed record MessagingStatusDto(string Mode, bool EmailReady, bool SmsReady, bool WhatsAppReady, int Queued, int Failed24h);
public sealed record CrmAccountDto(Guid Id, string Code, string Name);
/// <summary>Adding a customer at the POS or the front desk: name and phone, optionally joining the programme and consenting to messages.</summary>
public sealed record QuickGuestRequest(string FullName, string? Phone, string? Email, bool Enrol, bool ConsentSms, bool ConsentWhatsApp, bool ConsentEmail);
public sealed record StaffDto(Guid Id, string Name);
