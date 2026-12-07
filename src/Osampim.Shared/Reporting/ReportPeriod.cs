namespace Osampim.Shared.Reporting;

/// <summary>
/// A report period in business days (inclusive), converted to UTC instants in the property's time zone.
/// Ghana is UTC+0 all year, but the conversion keeps reports right for any configured zone.
/// </summary>
public sealed record ReportPeriod(DateOnly From, DateOnly To, DateTimeOffset StartUtc, DateTimeOffset EndUtc, TimeZoneInfo TimeZone)
{
    public const int MaxDays = 400;

    /// <summary>Defaults to today. Returns null with a message when the range is reversed or too long.</summary>
    public static (ReportPeriod? Period, string? Error) Resolve(DateOnly? from, DateOnly? to, DateTimeOffset utcNow, TimeZoneInfo tz)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, tz).DateTime);
        var f = from ?? to ?? today;
        var t = to ?? from ?? today;
        if (t < f) return (null, "The end date is before the start date.");
        if (t.DayNumber - f.DayNumber + 1 > MaxDays) return (null, $"Choose a period of at most {MaxDays} days.");
        return (new ReportPeriod(f, t, StartOf(f, tz), StartOf(t.AddDays(1), tz), tz), null);
    }

    public static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo tz)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, tz.GetUtcOffset(local)).ToUniversalTime();
    }

    public DateOnly DayOf(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, TimeZone).DateTime);
    public int HourOf(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, TimeZone).Hour;
    public bool Contains(DateTimeOffset instant) => instant >= StartUtc && instant < EndUtc;
}
