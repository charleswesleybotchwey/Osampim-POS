namespace Osampim.Shared.Security;

public static class AuthRules
{
    /// <summary>True when a refresh token that was already exchanged for a new one comes back after the grace period: someone kept a copy.</summary>
    public static bool IsReplay(DateTimeOffset? revokedAt, string? replacedBy, DateTimeOffset now, TimeSpan grace) =>
        revokedAt is { } at && !string.IsNullOrEmpty(replacedBy) && now - at > grace;
}
