using System.Globalization;

namespace Osampim.Shared.Abstractions;

/// <summary>
/// When a business operation actually happened. A terminal that sold while the server was unreachable replays the
/// sale later with the <c>X-Offline-At</c> header; inside the allowed window that time is used for the order,
/// payments and stock movements, so reports and receipts show when the sale really took place.
/// </summary>
public interface IOperationClock
{
    /// <summary>Offline capture time when the request is a replay, otherwise the server's UTC time.</summary>
    DateTimeOffset UtcNow { get; }

    /// <summary>Set when the request replays work captured offline (the trusted capture time).</summary>
    DateTimeOffset? CapturedOfflineAt { get; }
}

public static class OfflineTime
{
    public const string Header = "X-Offline-At";

    /// <summary>
    /// Parses and validates a device capture time. Returns null when the header is missing or unreadable (a normal
    /// online request). A time in the future beyond <paramref name="futureTolerance"/> or older than
    /// <paramref name="maxAge"/> cannot be trusted, so the server time is used, but the request still counts as offline.
    /// </summary>
    public static DateTimeOffset? Resolve(string? header, DateTimeOffset now, TimeSpan maxAge, TimeSpan futureTolerance)
    {
        if (string.IsNullOrWhiteSpace(header)) return null;
        if (!DateTimeOffset.TryParse(header.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)) return null;
        t = t.ToUniversalTime();
        if (t > now + futureTolerance || t < now - maxAge) return now;
        return t > now ? now : t;
    }
}
