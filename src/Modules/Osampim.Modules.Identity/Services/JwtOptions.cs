namespace Osampim.Modules.Identity.Services;

public sealed class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "osampim";
    public string Audience { get; set; } = "osampim";
    /// <summary>At least 32 characters. Set by the installer; never commit a real value.</summary>
    public string Key { get; set; } = string.Empty;
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 30;
    public int MaxFailedLogins { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
}
