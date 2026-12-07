namespace Osampim.Shared.Abstractions;

/// <summary>Who is calling, resolved from the JWT (or the system account for background jobs).</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    string? Username { get; }
    /// <summary>Tenant. Null only for unauthenticated calls.</summary>
    Guid? CompanyId { get; }
    Guid? BranchId { get; }
    Guid? OutletId { get; }
    Guid? TerminalId { get; }
    IReadOnlySet<string> Permissions { get; }
    bool Has(string permission);
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
    /// <summary>Local business time for the property (Africa/Accra by default).</summary>
    DateTimeOffset Now { get; }
    /// <summary>The property's time zone; business days and report periods are counted in it.</summary>
    TimeZoneInfo TimeZone { get; }
}

public sealed class SystemClock : IClock
{
    private readonly TimeZoneInfo _tz;
    public SystemClock(string timeZoneId = "Africa/Accra")
    {
        try { _tz = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId); }
        catch { _tz = TimeZoneInfo.Utc; }
    }
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    public DateTimeOffset Now => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _tz);
    public TimeZoneInfo TimeZone => _tz;
}
