using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Osampim.Modules.Identity.Domain;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Security;

namespace Osampim.Modules.Identity.Services;

public sealed class TokenService
{
    private readonly JwtOptions _options;
    public TokenService(IOptions<JwtOptions> options) => _options = options.Value;

    public (string token, DateTimeOffset expiresAt) CreateAccessToken(User user, IReadOnlyCollection<string> permissions, TerminalInfo? terminal, Guid companyId)
    {
        var now = DateTimeOffset.UtcNow;
        var expires = now.AddMinutes(_options.AccessTokenMinutes);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.Username),
            new("name", user.FullName),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
        };
        claims.Add(new Claim("tenant", companyId.ToString()));
        var branchId = terminal?.BranchId ?? user.BranchId;
        if (branchId is not null) claims.Add(new Claim("branch", branchId.Value.ToString()));
        if (terminal is not null)
        {
            claims.Add(new Claim("outlet", terminal.OutletId.ToString()));
            claims.Add(new Claim("terminal", terminal.TerminalId.ToString()));
        }
        foreach (var role in user.Roles.Select(r => r.Role.Name)) claims.Add(new Claim(ClaimTypes.Role, role));
        foreach (var p in permissions) claims.Add(new Claim(Permissions.ClaimType, p));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Key));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(_options.Issuer, _options.Audience, claims, now.UtcDateTime, expires.UtcDateTime, creds);
        return (new JwtSecurityTokenHandler().WriteToken(jwt), expires);
    }

    public static string NewRefreshToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public DateTimeOffset RefreshExpiry() => DateTimeOffset.UtcNow.AddDays(_options.RefreshTokenDays);
}
