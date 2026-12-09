using System.Security.Cryptography;
using System.Text;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Crm.Domain;

namespace Osampim.Modules.Crm.Services;

/// <summary>Pure rules of the loyalty programme, coupons and messaging (unit tested).</summary>
public static class CrmMath
{
    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>Whole points for a spend: amount × points per GH₵ × tier multiplier, rounded down. Nothing for refunds or zero spend.</summary>
    public static decimal PointsFor(decimal amount, decimal pointsPerCedi, decimal multiplier) =>
        amount <= 0 || pointsPerCedi <= 0 ? 0 : Math.Floor(amount * pointsPerCedi * (multiplier <= 0 ? 1 : multiplier));

    public static decimal ValueOf(decimal points, decimal pointValue) => R2(points * pointValue);

    /// <summary>Points needed to pay <paramref name="amount"/> (rounded up to whole points).</summary>
    public static decimal PointsNeeded(decimal amount, decimal pointValue) => pointValue <= 0 ? 0 : Math.Ceiling(R2(amount) / pointValue - 0.0000001m);

    /// <summary>Points taken back when part of an earning bill is refunded: the refunded share of the points earned, never more than earned.</summary>
    public static decimal PointsToReverse(decimal earnedPoints, decimal originalAmount, decimal refundedAmount) =>
        originalAmount <= 0 || earnedPoints <= 0 ? 0 : Math.Min(earnedPoints, Math.Ceiling(earnedPoints * Math.Min(1m, Math.Abs(refundedAmount) / originalAmount)));

    /// <summary>The highest active tier the spend reaches (tiers with no minimum are the entry tier).</summary>
    public static Tier? PickTier(decimal spend12Months, IEnumerable<Tier> tiers) =>
        tiers.Where(t => t.IsActive && t.MinSpend <= spend12Months).OrderByDescending(t => t.Rank).ThenByDescending(t => t.MinSpend).FirstOrDefault();

    public static Tier? NextTier(Tier? current, decimal spend12Months, IEnumerable<Tier> tiers) =>
        tiers.Where(t => t.IsActive && t.MinSpend > spend12Months && (current is null || t.Rank > current.Rank)).OrderBy(t => t.MinSpend).FirstOrDefault();

    /// <summary>Uses up earn lots oldest-expiring first; returns (lot, points taken) and what could not be covered.</summary>
    public static (List<(PointsEntry Lot, decimal Take)> Takes, decimal Short) Consume(IEnumerable<PointsEntry> lots, decimal points)
    {
        var takes = new List<(PointsEntry, decimal)>();
        var left = points;
        foreach (var lot in lots.Where(l => l.Remaining > 0).OrderBy(l => l.ExpiresOn ?? DateOnly.MaxValue).ThenBy(l => l.At))
        {
            if (left <= 0) break;
            var take = Math.Min(lot.Remaining, left);
            takes.Add((lot, take)); left -= take;
        }
        return (takes, Math.Max(0, left));
    }

    // ---------- coupons ----------
    public static decimal CouponDiscount(DiscountKind kind, decimal value, decimal subtotal, decimal? max)
    {
        if (subtotal <= 0 || value <= 0) return 0;
        var d = kind == DiscountKind.Percent ? R2(subtotal * Math.Min(value, 100m) / 100m) : value;
        if (max is > 0) d = Math.Min(d, max.Value);
        return R2(Math.Min(d, subtotal));
    }

    /// <summary>Why the coupon cannot be used now, or null.</summary>
    public static string? CouponProblem(Coupon c, DateOnly today, decimal subtotal, int uses, int guestUses, bool hasGuest, bool isMember)
    {
        if (!c.IsActive) return $"Coupon {c.Code} is not active.";
        if (c.ValidFrom is { } f && today < f) return $"Coupon {c.Code} starts on {f:d MMM yyyy}.";
        if (c.ValidTo is { } t && today > t) return $"Coupon {c.Code} expired on {t:d MMM yyyy}.";
        if (c.UsageLimit is { } lim && uses >= lim) return $"Coupon {c.Code} has been used up.";
        if (c.MembersOnly && !isMember) return $"Coupon {c.Code} is for loyalty members; add the member to the bill.";
        if (c.PerGuestLimit is { } per)
        {
            if (!hasGuest) return $"Coupon {c.Code} is limited per guest; add the guest to the bill.";
            if (guestUses >= per) return $"This guest has already used coupon {c.Code}{(per == 1 ? "" : $" {per} times")}.";
        }
        if (subtotal < c.MinSpend) return $"Coupon {c.Code} needs a bill of at least GH₵{c.MinSpend:N2}.";
        return null;
    }

    public static string CouponLabel(DiscountKind kind, decimal value, decimal? max) =>
        kind == DiscountKind.Percent ? $"{value:0.##}% off{(max is > 0 ? $" (up to GH₵{max:N2})" : "")}" : $"GH₵{value:N2} off";

    // ---------- codes and dates ----------
    private const string CodeChars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    /// <summary>GV-XXXX-XXXX from an alphabet without look-alike characters.</summary>
    public static string VoucherCode()
    {
        Span<byte> b = stackalloc byte[8];
        RandomNumberGenerator.Fill(b);
        var sb = new StringBuilder("GV-");
        for (var i = 0; i < 8; i++) { if (i == 4) sb.Append('-'); sb.Append(CodeChars[b[i] % CodeChars.Length]); }
        return sb.ToString();
    }

    public static string NormaliseCode(string code) => code.Trim().ToUpperInvariant().Replace(" ", "");

    public static string Token()
    {
        Span<byte> b = stackalloc byte[16];
        RandomNumberGenerator.Fill(b);
        return Convert.ToHexString(b).ToLowerInvariant();
    }

    /// <summary>The day a birthday or anniversary falls on in <paramref name="year"/> (29 Feb → 28 Feb in other years).</summary>
    public static DateOnly OccurrenceIn(DateOnly date, int year) =>
        date.Month == 2 && date.Day == 29 && !DateTime.IsLeapYear(year) ? new DateOnly(year, 2, 28) : new DateOnly(year, date.Month, date.Day);

    /// <summary>Days from <paramref name="today"/> to the next occurrence (0 = today).</summary>
    public static int DaysUntil(DateOnly date, DateOnly today)
    {
        var next = OccurrenceIn(date, today.Year);
        if (next < today) next = OccurrenceIn(date, today.Year + 1);
        return next.DayNumber - today.DayNumber;
    }

    public static IReadOnlyList<string> Tags(string? csv) =>
        string.IsNullOrWhiteSpace(csv) ? Array.Empty<string>() : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    public static string? JoinTags(string? csv) => Tags(csv) is { Count: > 0 } t ? string.Join(",", t) : null;

    public static string? Mask(string? value, bool email)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        if (email) { var at = value.IndexOf('@'); return at <= 1 ? "***" + value[Math.Max(0, at)..] : value[0] + new string('*', at - 1) + value[at..]; }
        var digits = value.Where(char.IsDigit).ToArray();
        return digits.Length <= 4 ? "****" : new string('*', digits.Length - 3) + new string(digits[^3..]);
    }

    // ---------- messaging ----------
    public static string FirstName(string fullName)
    {
        var parts = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "";
        var titles = new[] { "mr", "mrs", "ms", "miss", "dr", "prof", "rev", "hon", "nana", "togbe" };
        return parts.Length > 1 && titles.Contains(parts[0].TrimEnd('.').ToLowerInvariant()) ? parts[1] : parts[0];
    }

    /// <summary>Fills {name}, {first_name}, {points}, {points_value}, {tier}, {membership}, {hotel} (unknown placeholders are left as typed).</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string> values)
    {
        var sb = new StringBuilder(template);
        foreach (var (k, v) in values) sb.Replace("{" + k + "}", v);
        return sb.ToString();
    }

    /// <summary>The address a message goes to, or why the guest cannot get it (marketing needs consent for the channel).</summary>
    public static (string? To, string? Reason) Reach(MessageChannel channel, CustomerProfile? p, string? phone, string? email)
    {
        if (p is null) return (null, "no consent");
        if (p.DoNotContact) return (null, "unsubscribed");
        var consent = channel switch { MessageChannel.Email => p.ConsentEmail, MessageChannel.Sms => p.ConsentSms, _ => p.ConsentWhatsApp };
        if (!consent) return (null, "no consent");
        var to = channel == MessageChannel.Email ? email?.Trim() : InternationalPhone(phone);
        return string.IsNullOrWhiteSpace(to) ? (null, "no address") : (to, null);
    }

    /// <summary>Ghana numbers in international form without + (024… → 23324…); others digits only.</summary>
    public static string? InternationalPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var d = new string(phone.Where(char.IsDigit).ToArray());
        if (d.Length == 10 && d.StartsWith('0')) d = "233" + d[1..];
        return d.Length >= 9 ? d : null;
    }

    public static bool Matches(AudienceFilter f, CustomerProfile p, decimal spend12, DateOnly today)
    {
        if (f.TierId is { } t && p.TierId != t) return false;
        if (f.MembersOnly == true && p.MembershipNumber is null) return false;
        if (f.LastVisitWithinDays is { } within && (p.LastVisitAt is null || DateOnly.FromDateTime(p.LastVisitAt.Value.UtcDateTime) < today.AddDays(-within))) return false;
        if (f.NoVisitForDays is { } lapsed && p.LastVisitAt is { } lv && DateOnly.FromDateTime(lv.UtcDateTime) >= today.AddDays(-lapsed)) return false;
        if (f.MinSpend is { } min && spend12 < min) return false;
        if (f.BirthdayMonth is { } m && p.Birthday?.Month != m) return false;
        if (!string.IsNullOrWhiteSpace(f.Preference) && !Tags(p.Preferences).Contains(f.Preference.Trim(), StringComparer.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>Escapes a value for a JSON string body template.</summary>
    public static string JsonEscape(string v) => System.Text.Json.JsonSerializer.Serialize(v, RelaxedJson)[1..^1];
    private static readonly System.Text.Json.JsonSerializerOptions RelaxedJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
