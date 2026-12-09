using Osampim.Shared.Domain;

namespace Osampim.Modules.Crm.Domain;

public enum PointsKind { Earn = 1, Bonus = 2, Adjust = 3, Redeem = 4, RedeemReversal = 5, Reverse = 6, Expire = 7 }
public enum VoucherKind { Gift = 1, Promotional = 2 }
public enum VoucherStatus { Active = 1, Redeemed = 2, Expired = 3, Cancelled = 4 }
public enum DiscountKind { Percent = 1, Amount = 2 }
public enum FeedbackKind { Compliment = 1, Complaint = 2, Suggestion = 3, Survey = 4 }
public enum FeedbackChannel { InPerson = 1, Phone = 2, Email = 3, WhatsApp = 4, Online = 5, SurveyCard = 6 }
public enum FeedbackStatus { Open = 1, InProgress = 2, Resolved = 3, Closed = 4 }
public enum CampaignKind { Manual = 1, Birthday = 2, Anniversary = 3 }
public enum MessageChannel { Email = 1, Sms = 2, WhatsApp = 3 }
public enum CampaignStatus { Draft = 1, Sent = 2, Active = 3, Paused = 4 }
public enum MessageStatus { Queued = 1, Sent = 2, Failed = 3, Skipped = 4 }

/// <summary>CRM's side of a guest: the id is the front-desk guest id (one profile shared by every department).</summary>
public sealed class CustomerProfile : AuditableEntity
{
    public CustomerProfile() { }
    public CustomerProfile(Guid guestId) : base(guestId) { }
    public Guid CompanyId { get; set; }
    /// <summary>Set when the guest joins the loyalty programme; printed on the membership card.</summary>
    public string? MembershipNumber { get; set; }
    public DateTimeOffset? EnrolledAt { get; set; }
    public Guid? TierId { get; set; }
    /// <summary>A manager fixed the tier; spend no longer moves it.</summary>
    public bool TierLocked { get; set; }
    public string? TierNote { get; set; }
    public DateOnly? Birthday { get; set; }
    public DateOnly? Anniversary { get; set; }
    /// <summary>Comma-separated preference tags (e.g. "Non-smoking,High floor,No pork").</summary>
    public string? Preferences { get; set; }
    public string? Notes { get; set; }
    public bool ConsentEmail { get; set; }
    public bool ConsentSms { get; set; }
    public bool ConsentWhatsApp { get; set; }
    public DateTimeOffset? ConsentUpdatedAt { get; set; }
    public string? ConsentSource { get; set; }
    /// <summary>No marketing at all, whatever the channel consents say (set by unsubscribing).</summary>
    public bool DoNotContact { get; set; }
    public string UnsubscribeToken { get; set; } = string.Empty;
    public decimal PointsBalance { get; set; }
    public decimal PointsEarned { get; set; }
    public decimal PointsRedeemed { get; set; }
    public int Visits { get; set; }
    public decimal TotalSpend { get; set; }
    public DateTimeOffset? FirstVisitAt { get; set; }
    public DateTimeOffset? LastVisitAt { get; set; }
}

/// <summary>A stay, bill or event the guest paid for (or its reversal). Unique by channel + source.</summary>
public sealed class Activity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid GuestId { get; set; }
    public string Channel { get; set; } = string.Empty;
    public Guid SourceId { get; set; }
    public Guid? ReversalOfSourceId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal Points { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}

public sealed class Tier : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Rank { get; set; }
    /// <summary>Spend over the last 12 months needed to reach the tier.</summary>
    public decimal MinSpend { get; set; }
    public decimal EarnMultiplier { get; set; } = 1m;
    /// <summary>Guests in this tier are flagged VIP at the front desk.</summary>
    public bool IsVip { get; set; }
    public string? Benefits { get; set; }
    public string? Color { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>The points ledger. Earn/bonus entries are lots that redemptions and expiry use up oldest first (<see cref="Remaining"/>).</summary>
public sealed class PointsEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid GuestId { get; set; }
    public PointsKind Kind { get; set; }
    public decimal Points { get; set; }
    /// <summary>GH₵ value at the time (points × point value).</summary>
    public decimal Value { get; set; }
    public decimal Remaining { get; set; }
    public DateOnly? ExpiresOn { get; set; }
    /// <summary>Idempotency key, e.g. earn:{activity}, redeem:{payment}.</summary>
    public string Key { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTimeOffset At { get; set; }
    public string ByName { get; set; } = string.Empty;
    public Guid? JournalId { get; set; }
}

public sealed class Voucher : AuditableEntity
{
    public Voucher() { }
    public Voucher(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Code { get; set; } = string.Empty;
    public VoucherKind Kind { get; set; }
    public decimal Value { get; set; }
    public decimal Balance { get; set; }
    public Guid? GuestId { get; set; }
    public string? IssuedToName { get; set; }
    public DateOnly? ExpiresOn { get; set; }
    public VoucherStatus Status { get; set; } = VoucherStatus.Active;
    /// <summary>What the buyer paid (0 for promotional vouchers).</summary>
    public decimal Price { get; set; }
    public Guid? PaidAccountId { get; set; }
    public Guid? JournalId { get; set; }
    public DateTimeOffset IssuedAt { get; set; }
    public string IssuedByName { get; set; } = string.Empty;
    public string? Note { get; set; }
    public string? CancelReason { get; set; }
}

/// <summary>A payment made with a voucher; the id is the POS payment id.</summary>
public sealed class VoucherUse
{
    public Guid Id { get; set; }
    public Guid VoucherId { get; set; }
    public decimal Amount { get; set; }
    public string Reference { get; set; } = string.Empty;
    public DateTimeOffset At { get; set; }
    public DateTimeOffset? ReversedAt { get; set; }
}

public sealed class Coupon : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DiscountKind DiscountType { get; set; }
    public decimal DiscountValue { get; set; }
    public decimal MinSpend { get; set; }
    public decimal? MaxDiscount { get; set; }
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public int? UsageLimit { get; set; }
    public int? PerGuestLimit { get; set; }
    public bool MembersOnly { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A paid bill that used a coupon; the id is the bill (order) id.</summary>
public sealed class CouponUse
{
    public Guid Id { get; set; }
    public Guid CouponId { get; set; }
    public Guid? GuestId { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public decimal Discount { get; set; }
    public DateTimeOffset At { get; set; }
}

public sealed class FeedbackItem : AuditableEntity
{
    public FeedbackItem() { }
    public FeedbackItem(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid? GuestId { get; set; }
    public string? GuestName { get; set; }
    public string? Contact { get; set; }
    public FeedbackKind Kind { get; set; }
    public FeedbackChannel Channel { get; set; }
    public string Department { get; set; } = string.Empty;
    public int? Rating { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string? Details { get; set; }
    public string? Reference { get; set; }
    public FeedbackStatus Status { get; set; } = FeedbackStatus.Open;
    public Guid? AssignedTo { get; set; }
    public string? AssignedToName { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? Resolution { get; set; }
    /// <summary>A goodwill voucher given to settle a complaint.</summary>
    public Guid? VoucherId { get; set; }
    public DateTimeOffset ReportedAt { get; set; }
    public string ReportedByName { get; set; } = string.Empty;
}

public sealed class Campaign : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public CampaignKind Kind { get; set; }
    public MessageChannel Channel { get; set; }
    public string? Subject { get; set; }
    public string Body { get; set; } = string.Empty;
    /// <summary>JSON audience filter (see AudienceFilter).</summary>
    public string? Audience { get; set; }
    public CampaignStatus Status { get; set; } = CampaignStatus.Draft;
    public DateTimeOffset? SentAt { get; set; }
    public int Recipients { get; set; }
    public int Skipped { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
}

public sealed class Message
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid? GuestId { get; set; }
    public Guid? CampaignId { get; set; }
    public MessageChannel Channel { get; set; }
    public string To { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public string Body { get; set; } = string.Empty;
    /// <summary>Unique per company: stops a campaign or a birthday greeting going twice.</summary>
    public string Key { get; set; } = string.Empty;
    public MessageStatus Status { get; set; } = MessageStatus.Queued;
    public string? Error { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset QueuedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string? ProviderRef { get; set; }
}
