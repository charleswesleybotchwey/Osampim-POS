using Osampim.Shared.Domain;

namespace Osampim.Modules.Memberships.Domain;

/// <summary>Pending: joined, first invoice not paid. PastDue: renewal unpaid but within the grace days. Lapsed: grace over. Cancelled: ended by staff.</summary>
public enum MemberStatus { Pending = 1, Active = 2, PastDue = 3, Lapsed = 4, Cancelled = 5 }
public enum InvoiceStatus { Open = 1, Paid = 2, Void = 3 }

/// <summary>A membership the hotel sells: gym, pool, spa or club access for a period, optionally with a number of visits per period.</summary>
public sealed class MembershipPlan : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public decimal JoiningFee { get; set; }
    public int PeriodMonths { get; set; } = 1;
    /// <summary>0 = unlimited.</summary>
    public int VisitsPerPeriod { get; set; }
    public List<string> Benefits { get; set; } = new();
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    /// <summary>Sprint 5.5: the facilities this plan lets the member into (ids of <see cref="Facility"/>); empty = every facility.</summary>
    public List<string> FacilityIds { get; set; } = new();
}

/// <summary>Sprint 5.5: a place members use — gym, pool, spa, tennis court. Plans say which ones they cover; non-members can buy a day pass.</summary>
public sealed class Facility : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool DayPassEnabled { get; set; }
    public decimal DayPassPrice { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>Sprint 5.5: a staff member who works at a facility (a gym attendant). Staff with any such rows check people in only there.</summary>
public sealed class FacilityStaff
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid FacilityId { get; set; }
    public Guid UserId { get; set; }
}

/// <summary>Sprint 5.5: one paid visit to one facility on one day, for someone who is not a member.</summary>
public sealed class DayPass : Entity
{
    public DayPass() { }
    public DayPass(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    /// <summary>Printed on the pass (also as a QR code), scanned at the door like a member card.</summary>
    public string Code { get; set; } = string.Empty;
    public Guid FacilityId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public DateOnly ValidOn { get; set; }
    public decimal Price { get; set; }
    public string Method { get; set; } = string.Empty;
    public Guid? AccountId { get; set; }
    public string? Reference { get; set; }
    public Guid? JournalId { get; set; }
    public DateTimeOffset SoldAt { get; set; }
    public string SoldByName { get; set; } = string.Empty;
    public DateTimeOffset? UsedAt { get; set; }
    public string? UsedByName { get; set; }
    public DateTimeOffset? VoidedAt { get; set; }
    public string? VoidReason { get; set; }
}

public sealed class Member : Entity
{
    public Member() { }
    public Member(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    /// <summary>The code on the member's card (also as a QR code), used at the door.</summary>
    public string Code { get; set; } = string.Empty;
    public Guid? GuestId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public Guid PlanId { get; set; }
    public MemberStatus Status { get; set; } = MemberStatus.Pending;
    public DateOnly JoinedOn { get; set; }
    /// <summary>Start of the period last paid for (visits are counted from here).</summary>
    public DateOnly? PeriodFrom { get; set; }
    public DateOnly? PaidThrough { get; set; }
    public bool AutoRenew { get; set; } = true;
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
}

/// <summary>What the member owes for one period (the first one includes the joining fee).</summary>
public sealed class MembershipInvoice : Entity
{
    public MembershipInvoice() { }
    public MembershipInvoice(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid MemberId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid PlanId { get; set; }
    public DateOnly PeriodFrom { get; set; }
    public DateOnly PeriodTo { get; set; }
    public decimal Amount { get; set; }
    public decimal JoiningFee { get; set; }
    public decimal Total { get; set; }
    public decimal Paid { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Open;
    public DateOnly DueOn { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public DateTimeOffset? ReminderSentAt { get; set; }
}

public sealed class MembershipPayment : Entity
{
    public MembershipPayment() { }
    public MembershipPayment(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid MemberId { get; set; }
    public Guid InvoiceId { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Cash, Bank, MobileMoney (the money account's kind) or Gateway.</summary>
    public string Method { get; set; } = string.Empty;
    public Guid? AccountId { get; set; }
    public string? Reference { get; set; }
    public Guid? GatewayChargeId { get; set; }
    public Guid? JournalId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string RecordedByName { get; set; } = string.Empty;
}

public sealed class MemberVisit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid MemberId { get; set; }
    public DateTimeOffset At { get; set; }
    public string? Facility { get; set; }
    public string ByName { get; set; } = string.Empty;
    /// <summary>Sprint 5.5.</summary>
    public Guid? FacilityId { get; set; }
}
