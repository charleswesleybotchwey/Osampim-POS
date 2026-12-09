using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Osampim.Modules.Platform.Services;

public sealed record LicenceLimits(int Branches, int Users, int Terminals)
{
    public int Of(string limit) => limit switch { "branches" => Branches, "users" => Users, "terminals" => Terminals, _ => 0 };
}

/// <summary>What a licence says. Limits of 0 mean no limit.</summary>
public sealed record Licence(string Id, string Customer, string Plan, DateOnly Issued, DateOnly Expires, int GraceDays, LicenceLimits Limits, IReadOnlyList<string> Features);

public enum LicenceStatus { Trial, Active, Grace, Expired, TrialEnded, Invalid }

/// <summary>Where this installation stands today.</summary>
public sealed record LicenceState(LicenceStatus Status, string Plan, string? Customer, DateOnly? Expires, int? DaysLeft, LicenceLimits Limits, IReadOnlyList<string> Features, string Message,
    string? LicenceId);

/// <summary>
/// Sprint 5.1 — Osampim licences: plans with limits and features, signed by the vendor (ECDSA P-256, SHA-256) and checked here with the
/// vendor's public key, so they work on a server without internet. "OSL1." + base64url(JSON) + "." + base64url(signature over "OSL1." + payload).
/// </summary>
public static class LicenceMath
{
    public const string VendorPublicKey = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEcOau8B8eRmLuD5uyjVtiCP8jgI2u
        58NKuUhp3LvUMm5+YdaiHBCtXcKhGsPNOFPaDuXdyr0sJSopRWbd2XruZA==
        -----END PUBLIC KEY-----
        """;

    public const int TrialDays = 30;
    public const string Prefix = "OSL1.";

    /// <summary>Features a licence can switch on; everything else (selling, menus, stock, reports, settings) is always included.</summary>
    public static readonly string[] AllFeatures =
        { "frontdesk", "accounting", "procurement", "hr", "vendors", "maintenance", "events", "crm", "online", "payments", "memberships", "cloudHub", "publicApi", "whiteLabel", "intelligence", "devices", "automation" };

    private static readonly string[] HotelFeatures = { "frontdesk", "accounting", "procurement", "hr", "maintenance", "events", "crm", "online", "payments", "devices" };

    /// <summary>The vendor's standard plans (a licence may list its own features and limits instead).</summary>
    public static (LicenceLimits Limits, string[] Features)? Plan(string plan) => plan.ToLowerInvariant() switch
    {
        "starter" => (new LicenceLimits(1, 10, 3), Array.Empty<string>()),
        "hotel" => (new LicenceLimits(1, 50, 15), HotelFeatures),
        "group" => (new LicenceLimits(10, 300, 80), HotelFeatures.Concat(new[] { "vendors", "memberships", "cloudHub", "publicApi", "intelligence", "automation" }).ToArray()),
        "enterprise" => (new LicenceLimits(0, 0, 0), AllFeatures),
        _ => null
    };

    public static readonly LicenceLimits TrialLimits = new(10, 300, 80);
    public static readonly LicenceLimits RestrictedLimits = Plan("starter")!.Value.Limits;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private sealed record Payload(string Id, string Customer, string Plan, DateOnly Issued, DateOnly Expires, int? GraceDays, LicenceLimits? Limits, string[]? Features);

    public static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static byte[] UnB64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    /// <summary>Reads and checks a licence. Null with the reason when it is not genuine or not readable.</summary>
    public static (Licence? Licence, string? Error) Parse(string? text, string publicKeyPem = VendorPublicKey)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, "Paste the licence.");
        var t = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (!t.StartsWith(Prefix, StringComparison.Ordinal)) return (null, "This is not an Osampim licence.");
        var parts = t.Split('.');
        if (parts.Length != 3) return (null, "The licence is incomplete; copy all of it.");
        byte[] payload, sig;
        try { payload = UnB64(parts[1]); sig = UnB64(parts[2]); } catch (FormatException) { return (null, "The licence is damaged; copy it again."); }
        using var ec = ECDsa.Create();
        ec.ImportFromPem(publicKeyPem);
        if (!ec.VerifyData(Encoding.ASCII.GetBytes(Prefix + parts[1]), sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            return (null, "The licence was not issued by Osampim or has been changed.");
        Payload? p;
        try { p = JsonSerializer.Deserialize<Payload>(payload, Json); } catch (JsonException) { return (null, "The licence could not be read."); }
        if (p is null || string.IsNullOrWhiteSpace(p.Id) || string.IsNullOrWhiteSpace(p.Customer)) return (null, "The licence could not be read.");
        var plan = Plan(p.Plan);
        var limits = p.Limits ?? plan?.Limits ?? RestrictedLimits;
        var features = (p.Features ?? plan?.Features ?? Array.Empty<string>()).Where(f => AllFeatures.Contains(f)).Distinct().ToList();
        return (new Licence(p.Id, p.Customer, p.Plan, p.Issued, p.Expires, Math.Clamp(p.GraceDays ?? 14, 0, 90), limits, features), null);
    }

    /// <summary>The vendor's side: signs a licence (command line <c>issue-licence</c>; tests).</summary>
    public static string Sign(Licence l, string privateKeyPem)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new Payload(l.Id, l.Customer, l.Plan, l.Issued, l.Expires, l.GraceDays, l.Limits, l.Features.ToArray()), Json);
        var payload = B64(json);
        using var ec = ECDsa.Create();
        ec.ImportFromPem(privateKeyPem);
        var sig = ec.SignData(Encoding.ASCII.GetBytes(Prefix + payload), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{Prefix}{payload}.{B64(sig)}";
    }

    /// <summary>
    /// Today's standing: a valid licence until it expires, then its grace days, then restricted to the Starter plan's features
    /// (data stays readable, selling and guests' check-out and payments keep working). Without a licence: a 30-day trial with everything.
    /// </summary>
    public static LicenceState Evaluate(Licence? l, DateOnly installed, DateOnly today)
    {
        var restricted = Plan("starter")!.Value;
        if (l is null)
        {
            var trialEnds = installed.AddDays(TrialDays);
            var left = trialEnds.DayNumber - today.DayNumber;
            return left > 0
                ? new LicenceState(LicenceStatus.Trial, "Trial", null, trialEnds, left, TrialLimits, AllFeatures, $"Trial: {left} day{(left == 1 ? "" : "s")} left. Install a licence under Settings → Licence.", null)
                : new LicenceState(LicenceStatus.TrialEnded, "Starter (unlicensed)", null, trialEnds, 0, restricted.Limits, restricted.Features,
                    "The trial has ended. Selling, stock and reports keep working; install a licence for the other modules.", null);
        }
        var daysLeft = l.Expires.DayNumber - today.DayNumber;
        if (daysLeft >= 0)
            return new LicenceState(LicenceStatus.Active, l.Plan, l.Customer, l.Expires, daysLeft, l.Limits, l.Features,
                daysLeft <= 30 ? $"The licence ends on {l.Expires:d MMM yyyy}; renew it to keep every module." : $"Licensed to {l.Customer} until {l.Expires:d MMM yyyy}.", l.Id);
        var graceLeft = l.GraceDays + daysLeft;
        return graceLeft >= 0
            ? new LicenceState(LicenceStatus.Grace, l.Plan, l.Customer, l.Expires, graceLeft, l.Limits, l.Features,
                $"The licence ended on {l.Expires:d MMM yyyy}. Everything works for {graceLeft} more day{(graceLeft == 1 ? "" : "s")}; renew it now.", l.Id)
            : new LicenceState(LicenceStatus.Expired, $"{l.Plan} (expired)", l.Customer, l.Expires, 0, restricted.Limits, restricted.Features,
                $"The licence ended on {l.Expires:d MMM yyyy}. Selling, stock and reports keep working; renew it for the other modules.", l.Id);
    }

    /// <summary>The later of the clock's day and the latest day already seen, so setting the clock back cannot extend a trial or licence.</summary>
    public static DateOnly EffectiveToday(DateOnly clock, int lastSeenDay) => lastSeenDay > clock.DayNumber ? DateOnly.FromDayNumber(lastSeenDay) : clock;

    /// <summary>Null when one more may be added.</summary>
    public static string? CanAdd(LicenceState s, string limit, int current)
    {
        var max = s.Limits.Of(limit);
        if (max <= 0 || current < max) return null;
        var what = limit switch { "branches" => "branches", "users" => "active users", "terminals" => "tills and devices", _ => limit };
        return $"Your licence ({s.Plan}) allows {max} {what}. Deactivate one, or ask Osampim for a larger plan.";
    }

    // ---------- which part of the API needs which feature ----------

    private static readonly (string Prefix, string Feature, bool ReadsToo)[] Routes =
    {
        ("/api/frontdesk", "frontdesk", false), ("/api/housekeeping", "frontdesk", false), ("/api/laundry", "frontdesk", false),
        ("/api/accounting", "accounting", false), ("/api/procurement", "procurement", false), ("/api/hr", "hr", false), ("/api/vendors", "vendors", false),
        ("/api/maintenance", "maintenance", false), ("/api/assets", "maintenance", false), ("/api/events", "events", false), ("/api/crm", "crm", false),
        ("/api/portal", "online", false), ("/api/channel", "online", true), ("/api/payments", "payments", false), ("/api/memberships", "memberships", false), ("/api/intelligence", "intelligence", false),
        ("/api/devices", "devices", false), ("/api/automation", "automation", false),
        ("/api/cloud/overview", "cloudHub", true), ("/api/cloud/sites", "cloudHub", true), ("/api/cloud/alerts", "cloudHub", true), ("/api/cloud/ingest", "cloudHub", true),
        ("/api/v1", "publicApi", true),
    };

    /// <summary>Requests that always go through, so guests can always leave and pay and nobody is locked out.</summary>
    private static readonly string[] AlwaysAllowed = { "/check-out", "/payments", "/refunds", "/stay-requests" };

    /// <summary>The feature a request needs, or null when it needs none.</summary>
    public static string? FeatureFor(string path, string method)
    {
        var p = path.ToLowerInvariant();
        foreach (var (prefix, feature, readsToo) in Routes)
        {
            if (!p.StartsWith(prefix, StringComparison.Ordinal) || (p.Length > prefix.Length && p[prefix.Length] != '/')) continue;
            var read = method is "GET" or "HEAD" or "OPTIONS";
            if (read && !readsToo) return null;
            if (!readsToo && p.StartsWith("/api/frontdesk", StringComparison.Ordinal) && AlwaysAllowed.Any(a => p.Contains(a, StringComparison.Ordinal))) return null;
            return feature;
        }
        return null;
    }

    public static string FeatureName(string f) => f switch
    {
        "frontdesk" => "Front desk and housekeeping", "accounting" => "Accounting", "procurement" => "Purchasing", "hr" => "People and payroll", "vendors" => "Vendors",
        "maintenance" => "Maintenance", "events" => "Events", "crm" => "Guests and loyalty", "online" => "Online booking and QR", "payments" => "Payment gateways",
        "memberships" => "Memberships", "cloudHub" => "Cloud hub", "publicApi" => "Public API", "whiteLabel" => "White label", "intelligence" => "Insights and AI assistant",
        "devices" => "Time clocks and room keys", "automation" => "Workflow rules and custom fields", _ => f
    };
}
