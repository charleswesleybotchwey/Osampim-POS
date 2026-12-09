using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Platform.Domain;
using Osampim.Modules.Platform.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Platform.Services;

/// <summary>Rules of the public API and webhooks that need no database (unit-tested).</summary>
public static class ApiMath
{
    public static readonly string[] Scopes = { "catalogue.read", "rooms.read", "reservations.read", "reservations.write", "reports.read", "memberships.read" };
    public static readonly string[] Events = { "reservation.changed", "order.closed", "order.refunded", "payment.received", "membership.changed", "membership.payment" };

    public static string NewKey() => "osp_" + LicenceMath.B64(RandomNumberGenerator.GetBytes(24));
    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
    public static string Prefix(string key) => key[..16];
    public static bool LooksLikeKey(string? key) => key is { Length: 36 } && key.StartsWith("osp_", StringComparison.Ordinal);
    public static string NewSecret() => "whsec_" + LicenceMath.B64(RandomNumberGenerator.GetBytes(24));

    /// <summary>The signature header: "t=&lt;unix seconds&gt;,v1=&lt;hex HMAC-SHA256 of "t.body" with the secret&gt;". Receivers recompute it and refuse old timestamps.</summary>
    public static string Signature(string secret, long unixSeconds, string body) =>
        $"t={unixSeconds},v1={Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{unixSeconds}.{body}"))).ToLowerInvariant()}";

    /// <summary>When to try a failed delivery again (after attempt n), or null to give up.</summary>
    public static TimeSpan? Backoff(int attempts) => attempts switch
    {
        1 => TimeSpan.FromMinutes(1), 2 => TimeSpan.FromMinutes(5), 3 => TimeSpan.FromMinutes(30), 4 => TimeSpan.FromHours(2), 5 => TimeSpan.FromHours(6), _ => null
    };

    /// <summary>Webhook addresses: https to a public host. Plain http and private addresses only when <paramref name="allowLocal"/> (testing).</summary>
    public static string? CheckUrl(string? url, bool allowLocal)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.UserInfo.Length > 0) return "Enter the full address, starting with https://.";
        if (u.Scheme != Uri.UriSchemeHttps && !(allowLocal && u.Scheme == Uri.UriSchemeHttp)) return "Webhook addresses must use https.";
        if (!allowLocal && IsPrivateHost(u.Host)) return "Webhook addresses must be on the internet, not this network.";
        return null;
    }

    public static bool IsPrivateHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host.Trim('[', ']'), out var ip)) return false;
        return IsPrivate(ip);
    }

    public static bool IsPrivate(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || b[0] == 0 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
    }
}

public sealed record ApiKeyDto(Guid Id, string Name, string Prefix, IReadOnlyList<string> Scopes, Guid? BranchId, DateTimeOffset CreatedAt, string CreatedByName, DateTimeOffset? LastUsedAt,
    DateOnly? ExpiresOn, DateTimeOffset? RevokedAt);
public sealed record CreateApiKeyRequest(string Name, List<string> Scopes, Guid? BranchId, DateOnly? ExpiresOn);
public sealed record ApiKeyCreatedDto(ApiKeyDto Key, string Secret);
public sealed record ApiCaller(Guid KeyId, Guid CompanyId, Guid? BranchId, string Name, IReadOnlyList<string> Scopes);

/// <summary>Sprint 5.1 — keys for the public API: made by an administrator (shown once), limited to scopes and optionally a branch, revocable.</summary>
public sealed class ApiKeyService
{
    private readonly PlatformDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;

    public ApiKeyService(PlatformDbContext db, IClock clock, ICurrentUser user) { _db = db; _clock = clock; _user = user; }

    private static ApiKeyDto Dto(ApiKey k) => new(k.Id, k.Name, k.Prefix, k.Scopes, k.BranchId, k.CreatedAt, k.CreatedByName, k.LastUsedAt, k.ExpiresOn, k.RevokedAt);

    public async Task<IReadOnlyList<ApiKeyDto>> ListAsync(CancellationToken ct)
    {
        var company = _user.CompanyId ?? Guid.Empty;
        return (await _db.ApiKeys.AsNoTracking().Where(k => k.CompanyId == company).OrderBy(k => k.RevokedAt != null).ThenBy(k => k.Name).ToListAsync(ct)).Select(Dto).ToList();
    }

    public async Task<Result<ApiKeyCreatedDto>> CreateAsync(CreateApiKeyRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 128) return Error.Validation("Name the key after what uses it (at most 128 characters).");
        var scopes = (r.Scopes ?? new()).Distinct().ToList();
        if (scopes.Count == 0 || scopes.Any(s => !ApiMath.Scopes.Contains(s))) return Error.Validation($"Choose what the key may do: {string.Join(", ", ApiMath.Scopes)}.");
        if (r.ExpiresOn is { } e && e <= DateOnly.FromDateTime(_clock.Now.DateTime)) return Error.Validation("The expiry date must be in the future.");
        var secret = ApiMath.NewKey();
        var k = new ApiKey(Guid.NewGuid())
        {
            CompanyId = _user.CompanyId ?? throw new InvalidOperationException("No tenant."), BranchId = r.BranchId, Name = r.Name.Trim(), Prefix = ApiMath.Prefix(secret), Hash = ApiMath.Hash(secret),
            Scopes = scopes, CreatedAt = _clock.UtcNow, CreatedByName = _user.Username ?? "System", ExpiresOn = r.ExpiresOn
        };
        _db.ApiKeys.Add(k);
        await _db.SaveChangesAsync(ct);
        return new ApiKeyCreatedDto(Dto(k), secret);
    }

    public async Task<Result<ApiKeyDto>> RevokeAsync(Guid id, CancellationToken ct)
    {
        var k = await _db.ApiKeys.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _user.CompanyId, ct);
        if (k is null) return Error.NotFound("API key");
        k.RevokedAt ??= _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Dto(k);
    }

    /// <summary>The caller behind a key, if the key is current.</summary>
    public async Task<ApiCaller?> AuthenticateAsync(string? key, CancellationToken ct)
    {
        if (!ApiMath.LooksLikeKey(key)) return null;
        var prefix = ApiMath.Prefix(key!);
        var k = await _db.ApiKeys.FirstOrDefaultAsync(x => x.Prefix == prefix, ct);
        if (k is null || k.RevokedAt is not null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(ApiMath.Hash(key!)), Encoding.ASCII.GetBytes(k.Hash))) return null;
        if (k.ExpiresOn is { } e && e < DateOnly.FromDateTime(_clock.Now.DateTime)) return null;
        if (k.LastUsedAt is null || _clock.UtcNow - k.LastUsedAt > TimeSpan.FromMinutes(1)) { k.LastUsedAt = _clock.UtcNow; await _db.SaveChangesAsync(ct); }
        return new ApiCaller(k.Id, k.CompanyId, k.BranchId, k.Name, k.Scopes);
    }
}
