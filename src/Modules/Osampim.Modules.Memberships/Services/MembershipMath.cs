using System.Security.Cryptography;
using Osampim.Modules.Memberships.Domain;

namespace Osampim.Modules.Memberships.Services;

/// <summary>Sprint 5.1 — guest memberships (gym, pool, spa, club): periods, standing, renewals and visit allowances.</summary>
public static class MembershipMath
{
    public const int DefaultGraceDays = 7;
    public const int DefaultRemindDays = 7;
    public static readonly int[] Periods = { 1, 3, 6, 12 };

    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>Last day of a period of <paramref name="months"/> starting on <paramref name="from"/> (31 Jan + 1 month ends 28/29 Feb).</summary>
    public static DateOnly PeriodEnd(DateOnly from, int months) => from.AddMonths(months).AddDays(-1);

    /// <summary>Standing from what has been paid. Cancelled is set by staff and never computed.</summary>
    public static MemberStatus StatusOn(DateOnly? paidThrough, DateOnly today, int graceDays)
    {
        if (paidThrough is not { } p) return MemberStatus.Pending;
        if (today <= p) return MemberStatus.Active;
        return today.DayNumber - p.DayNumber <= graceDays ? MemberStatus.PastDue : MemberStatus.Lapsed;
    }

    /// <summary>Where the next period starts: straight after the paid one, or today when the membership has lapsed (no paying for time not used).</summary>
    public static DateOnly NextPeriodStart(DateOnly? paidThrough, DateOnly today, int graceDays) =>
        paidThrough is { } p && today.DayNumber - p.DayNumber <= graceDays ? p.AddDays(1) : today;

    /// <summary>Visits left this period, or null when unlimited.</summary>
    public static int? VisitsLeft(int allowance, int used) => allowance <= 0 ? null : Math.Max(0, allowance - used);

    /// <summary>Why the member may not come in now, or null. Past-due members still may (inside the grace days).</summary>
    public static string? MayEnter(MemberStatus status, int? visitsLeft) => status switch
    {
        MemberStatus.Cancelled => "The membership is cancelled.",
        MemberStatus.Pending => "The first payment has not been made.",
        MemberStatus.Lapsed => "The membership has lapsed. Renew it to come in.",
        _ when visitsLeft == 0 => "No visits are left this period.",
        _ => null,
    };

    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>Card code: 8 characters without look-alikes (0/O, 1/I).</summary>
    public static string NewCode()
    {
        var b = RandomNumberGenerator.GetBytes(8);
        return new string(b.Select(x => Alphabet[x % Alphabet.Length]).ToArray());
    }

    // ---------------- Sprint 5.5: facilities and day passes ----------------

    /// <summary>A plan with no facilities listed covers them all.</summary>
    public static bool Covers(IReadOnlyCollection<string> planFacilityIds, Guid facilityId) =>
        planFacilityIds.Count == 0 || planFacilityIds.Contains(facilityId.ToString());

    /// <summary>Staff put at one or more facilities work only there; everyone else may use every facility.</summary>
    public static (IReadOnlyList<Facility> Facilities, bool Restricted) FacilitiesFor(IReadOnlyList<Facility> all, IReadOnlyCollection<Guid> assigned) =>
        assigned.Count == 0 ? (all, false) : (all.Where(f => assigned.Contains(f.Id)).ToList(), true);

    /// <summary>Why a day pass does not let its holder in here and now, or null.</summary>
    public static string? PassProblem(DayPass p, Guid facilityId, string passFacility, DateOnly today) =>
        p.VoidedAt is not null ? "This pass was cancelled."
        : p.UsedAt is not null ? "This pass has already been used."
        : p.FacilityId != facilityId ? $"This pass is for the {passFacility}."
        : p.ValidOn != today ? $"This pass is for {p.ValidOn:d MMM yyyy}."
        : null;

    public static string CleanCode(string? s) => new((s ?? "").Trim().ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
}
