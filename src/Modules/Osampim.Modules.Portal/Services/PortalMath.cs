using System.Security.Cryptography;
using System.Text;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Portal.Domain;
using Osampim.Modules.Portal.Dtos;

namespace Osampim.Modules.Portal.Services;

/// <summary>Rules of the online surfaces that need no database: tokens, keys, signatures, holds, carts, mappings. Unit-tested.</summary>
public static class PortalMath
{
    public const int MaxLinesPerOrder = 30;
    public const int MaxQtyPerLine = 20;
    public const int MaxItemsPerOrder = 60;
    public const int MaxPendingOrdersPerCode = 5;
    public const int MaxImageBytes = 2 * 1024 * 1024;
    public const string KeyPrefix = "osk_";

    // ---------- tokens and keys ----------

    /// <summary>A random, URL-safe code: 16 bytes = 128 bits, 22 characters.</summary>
    public static string Token(int bytes = 16) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    public static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>A new API key: "osk_" and 32 random bytes. Only its hash is stored; the first 12 characters find the connection.</summary>
    public static (string Key, string Prefix, string Hash) NewApiKey()
    {
        var key = KeyPrefix + Base64Url(RandomNumberGenerator.GetBytes(32));
        return (key, key[..12], Hash(key));
    }

    public static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    /// <summary>Checks a presented key against the stored hash in constant time.</summary>
    public static bool KeyMatches(string presented, string storedHash)
    {
        var a = Encoding.ASCII.GetBytes(Hash(presented));
        var b = Encoding.ASCII.GetBytes(storedHash);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>
    /// The webhook signature header: <c>t=&lt;unix seconds&gt;,v1=&lt;hex HMAC-SHA256 of "t.body" with the secret&gt;</c>.
    /// Receivers recompute it and reject old timestamps, so a captured call cannot be replayed later.
    /// </summary>
    public static string Signature(string secret, long unixSeconds, string body)
    {
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var mac = h.ComputeHash(Encoding.UTF8.GetBytes($"{unixSeconds}.{body}"));
        return $"t={unixSeconds},v1={Convert.ToHexString(mac).ToLowerInvariant()}";
    }

    /// <summary>Webhooks go to public https addresses only (plain http is allowed for a machine on the same network during set-up).</summary>
    public static string? CheckWebhookUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (url.Length > 512 || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp))
            return "The webhook must be an http(s) address.";
        if (!string.IsNullOrEmpty(u.UserInfo)) return "Put credentials in the channel's settings, not in the address.";
        return null;
    }

    // ---------- holds ----------

    /// <summary>
    /// How long an unpaid online booking keeps its rooms: the site's hold, but never past 18:00 on the day before arrival
    /// (so the rooms can still be sold), and at least two hours so the guest has time to pay.
    /// </summary>
    public static DateTimeOffset HoldUntil(DateTimeOffset now, int hours, DateOnly arrival, TimeZoneInfo tz)
    {
        var wanted = now.AddHours(Math.Clamp(hours, 1, 168));
        var cutoffLocal = arrival.AddDays(-1).ToDateTime(new TimeOnly(18, 0), DateTimeKind.Unspecified);
        var cutoff = new DateTimeOffset(cutoffLocal, tz.GetUtcOffset(cutoffLocal));
        var until = wanted < cutoff ? wanted : cutoff;
        var floor = now.AddHours(2);
        return until < floor ? floor : until;
    }

    // ---------- QR orders ----------

    /// <summary>
    /// Prices a guest's cart against the live menu and checks it item by item (sold out, options inside each group's limits).
    /// The estimate is what the guest sees; the till prices the bill again when staff accept it.
    /// </summary>
    public static (List<RequestItem>? Items, string? Error) PriceCart(PublicMenu menu, IReadOnlyList<RequestItemInput>? input)
    {
        if (input is null || input.Count == 0) return (null, "Your order is empty.");
        if (input.Count > MaxLinesPerOrder) return (null, $"At most {MaxLinesPerOrder} different items per order.");
        if (input.Sum(i => Math.Max(0, i.Qty)) > MaxItemsPerOrder) return (null, $"At most {MaxItemsPerOrder} items per order. Ask a waiter for large orders.");
        var byId = menu.Items.ToDictionary(i => i.Id);
        var items = new List<RequestItem>();
        foreach (var line in input)
        {
            if (!byId.TryGetValue(line.ProductId, out var item)) return (null, "An item in your order is no longer on the menu.");
            if (item.SoldOut) return (null, $"Sorry, {item.Name} is sold out.");
            if (line.Qty < 1 || line.Qty > MaxQtyPerLine) return (null, $"Choose between 1 and {MaxQtyPerLine} of {item.Name}.");
            var chosen = (line.ModifierIds ?? new()).Distinct().ToList();
            var options = item.Groups.SelectMany(g => g.Options.Select(o => (Group: g, Option: o))).ToDictionary(x => x.Option.Id);
            if (chosen.Any(c => !options.ContainsKey(c))) return (null, $"An option for {item.Name} is no longer available.");
            foreach (var g in item.Groups)
            {
                var n = chosen.Count(c => options[c].Group.Id == g.Id);
                if (n < g.MinSelect) return (null, $"Choose {(g.MinSelect == 1 ? "an option" : $"at least {g.MinSelect} options")} for {g.Name} ({item.Name}).");
                if (n > g.MaxSelect) return (null, $"Choose at most {g.MaxSelect} for {g.Name} ({item.Name}).");
            }
            var notes = string.IsNullOrWhiteSpace(line.Notes) ? null : line.Notes.Trim();
            if (notes?.Length > 200) return (null, "Keep each item's note under 200 characters.");
            var unit = item.Price + chosen.Sum(c => options[c].Option.PriceDelta);
            items.Add(new RequestItem(item.Id, item.Name, line.Qty, unit, chosen, chosen.Select(c => options[c].Option.Name).ToList(), notes, Math.Round(unit * line.Qty, 2)));
        }
        return (items, null);
    }

    public static decimal Estimate(IEnumerable<RequestItem> items) => Math.Round(items.Sum(i => i.LineTotal), 2);

    /// <summary>Pending requests older than this have been missed; they are closed so the guest is not left waiting.</summary>
    public static readonly TimeSpan RequestLifetime = TimeSpan.FromHours(3);

    // ---------- channel pushes ----------

    /// <summary>Clamps a changed range to what the channel sells: from today up to its horizon. Null when nothing is left to send.</summary>
    public static (DateOnly From, DateOnly To)? Clamp(DateOnly from, DateOnly to, DateOnly today, int horizonDays)
    {
        var end = today.AddDays(Math.Clamp(horizonDays, 1, 400));
        var f = from < today ? today : from;
        var t = to > end ? end : to;
        return t > f ? (f, t) : null;
    }

    /// <summary>Merges a new changed range into a pending one, so one call carries every change made before it goes out.</summary>
    public static (DateOnly From, DateOnly To) Merge(DateOnly aFrom, DateOnly aTo, DateOnly bFrom, DateOnly bTo) =>
        (aFrom < bFrom ? aFrom : bFrom, aTo > bTo ? aTo : bTo);

    /// <summary>Waits between failed webhook attempts: 1, 2, 4… minutes, at most an hour; after 12 attempts the push is marked failed.</summary>
    public static TimeSpan Backoff(int attempts) => TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Math.Max(0, attempts - 1))));
    public const int MaxAttempts = 12;

    /// <summary>
    /// Finds our id for a channel's room or rate code: its mapping first, then our own code (case-insensitive) so a channel set up
    /// with our codes needs no mapping.
    /// </summary>
    public static Guid? Resolve(string? code, IReadOnlyDictionary<string, Guid> mapped, IReadOnlyDictionary<string, Guid> ours)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var c = code.Trim();
        if (mapped.TryGetValue(c, out var id)) return id;
        return ours.TryGetValue(c, out id) ? id : null;
    }

    /// <summary>
    /// Builds the availability and rates message. When the connection maps room types (or rates), only mapped ones are sent and under the
    /// channel's codes; without mappings our own codes are used.
    /// </summary>
    public static AriPayload BuildAri(AriSnapshot snap, string branchCode, string currency, IReadOnlyCollection<(MappingKind Kind, string External, Guid Internal)> mappings)
    {
        var roomMap = mappings.Where(m => m.Kind == MappingKind.Room).GroupBy(m => m.Internal).ToDictionary(g => g.Key, g => g.First().External);
        var rateMap = mappings.Where(m => m.Kind == MappingKind.Rate).GroupBy(m => m.Internal).ToDictionary(g => g.Key, g => g.First().External);
        var planCodes = snap.Plans.ToDictionary(p => p.Id, p => p.Code);
        var rooms = new List<AriRoomOut>();
        foreach (var t in snap.RoomTypes)
        {
            var code = roomMap.Count > 0 ? roomMap.GetValueOrDefault(t.RoomTypeId) : t.Code;
            if (code is null) continue;
            var rates = new List<AriRateOut>();
            foreach (var r in t.Rates)
            {
                var rc = rateMap.Count > 0 ? rateMap.GetValueOrDefault(r.RatePlanId) : planCodes.GetValueOrDefault(r.RatePlanId);
                if (rc is not null) rates.Add(new AriRateOut(rc, r.Rates));
            }
            rooms.Add(new AriRoomOut(code, t.Name, t.Rooms, t.Available, rates));
        }
        return new AriPayload("ari.changed", branchCode, snap.From, snap.To, currency, rooms);
    }

    // ---------- images ----------

    /// <summary>The picture's type from its first bytes (never from the name the browser sent). Null for anything else.</summary>
    public static string? SniffImage(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A) return "image/png";
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return "image/webp";
        return null;
    }

    public static bool IsEmail(string s)
    {
        if (s.Length > 128 || s.Contains(' ')) return false;
        try { var a = new System.Net.Mail.MailAddress(s); return a.Address == s && a.Host.Contains('.'); } catch (FormatException) { return false; }
    }

    public static string? CheckColor(string? color) =>
        string.IsNullOrWhiteSpace(color) || System.Text.RegularExpressions.Regex.IsMatch(color.Trim(), "^#[0-9a-fA-F]{6}$") ? null : "Colours are written like #1F6F5C.";

    public static bool IsPictureAddress(string s) =>
        s.StartsWith("/api/public/images/", StringComparison.Ordinal) || (Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps);
}
