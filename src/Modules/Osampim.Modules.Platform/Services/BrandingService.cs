using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Platform.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Platform.Services;

public sealed record BrandingDto(string ProductName, string ShortName, string? LogoUrl, string? PrimaryColor, string? SupportEmail, string? SupportPhone, string? SupportUrl,
    bool ShowPoweredBy, bool WhiteLabel);
public sealed record SaveBrandingRequest(string? ProductName, string? ShortName, string? LogoDataUrl, bool RemoveLogo, string? PrimaryColor, string? SupportEmail, string? SupportPhone,
    string? SupportUrl, bool ShowPoweredBy);

/// <summary>
/// Sprint 5.1 — white labelling: the product name, logo, colour and support contacts shown in the app, on receipts and on guests' pages.
/// The logo, colour and contacts are for everyone; renaming the product and hiding "Powered by Osampim" need the licence's White label feature.
/// </summary>
public sealed class BrandingService
{
    public const string DefaultName = "Osampim POS";
    public const int MaxLogoBytes = 256 * 1024;
    private readonly PlatformDbContext _db;
    private readonly IClock _clock;
    private readonly LicenceService _licence;
    private readonly ICurrentUser _user;

    public BrandingService(PlatformDbContext db, IClock clock, LicenceService licence, ICurrentUser user) { _db = db; _clock = clock; _licence = licence; _user = user; }

    public async Task<BrandingDto> GetAsync(CancellationToken ct)
    {
        var row = await LicenceService.EnsureAsync(_db, _clock, ct);
        var white = await _licence.HasAsync("whiteLabel", ct);
        var name = white && !string.IsNullOrWhiteSpace(row.ProductName) ? row.ProductName! : DefaultName;
        var shortName = white && !string.IsNullOrWhiteSpace(row.ShortName) ? row.ShortName! : name.Length <= 16 ? name : "Osampim";
        return new BrandingDto(name, shortName, row.Logo is null ? null : $"/api/branding/logo?v={row.BrandingUpdatedAt?.ToUnixTimeSeconds() ?? 0}", row.PrimaryColor,
            row.SupportEmail, row.SupportPhone, row.SupportUrl, !white || row.ShowPoweredBy, white);
    }

    public async Task<(byte[] Bytes, string Type)?> LogoAsync(CancellationToken ct)
    {
        var row = await _db.State.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        return row?.Logo is null ? null : (row.Logo, row.LogoType ?? "image/png");
    }

    /// <summary>Only PNG, JPEG, WebP or SVG-free images: the logo is shown to guests too, so no scripts.</summary>
    public static (byte[]? Bytes, string? Type, string? Error) ReadLogo(string dataUrl)
    {
        var comma = dataUrl.IndexOf(',');
        if (!dataUrl.StartsWith("data:", StringComparison.Ordinal) || comma < 0 || !dataUrl[..comma].EndsWith(";base64", StringComparison.Ordinal)) return (null, null, "Choose a PNG, JPEG or WebP picture.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]); } catch (FormatException) { return (null, null, "The picture could not be read."); }
        if (bytes.Length > MaxLogoBytes) return (null, null, "The logo can be at most 256 KB.");
        var type = bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 ? "image/png"
            : bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF ? "image/jpeg"
            : bytes.Length >= 12 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' ? "image/webp"
            : null;
        return type is null ? (null, null, "Choose a PNG, JPEG or WebP picture.") : (bytes, type, null);
    }

    public async Task<Result<BrandingDto>> SaveAsync(SaveBrandingRequest r, CancellationToken ct)
    {
        static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > max ? s.Trim()[..max] : s.Trim();
        if (r.PrimaryColor is { Length: > 0 } c && !System.Text.RegularExpressions.Regex.IsMatch(c.Trim(), "^#[0-9a-fA-F]{6}$")) return Error.Validation("Write the colour as #RRGGBB.");
        if (r.SupportUrl is { Length: > 0 } u && (!Uri.TryCreate(u.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)) return Error.Validation("The support address must start with https://.");
        var white = await _licence.HasAsync("whiteLabel", ct);
        var renaming = !string.IsNullOrWhiteSpace(r.ProductName) && r.ProductName.Trim() != DefaultName || !string.IsNullOrWhiteSpace(r.ShortName) || !r.ShowPoweredBy;
        if (renaming && !white) return Error.Forbidden("Renaming the product and hiding \"Powered by Osampim\" need the White label feature of the licence.");
        var row = await LicenceService.EnsureAsync(_db, _clock, ct);
        if (r.RemoveLogo) { row.Logo = null; row.LogoType = null; }
        else if (!string.IsNullOrWhiteSpace(r.LogoDataUrl))
        {
            var (bytes, type, error) = ReadLogo(r.LogoDataUrl);
            if (error is not null) return Error.Validation(error);
            row.Logo = bytes; row.LogoType = type;
        }
        row.ProductName = Clean(r.ProductName, 64); row.ShortName = Clean(r.ShortName, 24); row.PrimaryColor = Clean(r.PrimaryColor, 16);
        row.SupportEmail = Clean(r.SupportEmail, 128); row.SupportPhone = Clean(r.SupportPhone, 32); row.SupportUrl = Clean(r.SupportUrl, 256); row.ShowPoweredBy = r.ShowPoweredBy;
        row.BrandingUpdatedAt = _clock.UtcNow; row.BrandingUpdatedByName = _user.Username;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(ct);
    }
}
