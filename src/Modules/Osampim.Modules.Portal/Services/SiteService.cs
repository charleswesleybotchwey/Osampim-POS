using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Portal.Domain;
using Osampim.Modules.Portal.Dtos;
using Osampim.Modules.Portal.Persistence;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Portal.Services;

/// <summary>The site's content and switches (staff), the public view of it, and uploaded pictures.</summary>
public sealed class SiteService
{
    private readonly PortalDbContext _db;
    private readonly PortalContext _ctx;
    private readonly IOnlineReservations _online;

    public SiteService(PortalDbContext db, PortalContext ctx, IOnlineReservations online) { _db = db; _ctx = ctx; _online = online; }

    // ---------- public ----------

    /// <summary>The branch a public call is for: the code given, else the first branch with a site that is open for something.</summary>
    internal async Task<(Site Site, BranchInfo Branch)?> ResolveAsync(string? branchCode, CancellationToken ct)
    {
        var branches = await _ctx.Branches.ListAsync(ct);
        var sites = await _db.Sites.AsNoTracking().ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(branchCode))
        {
            var b = branches.FirstOrDefault(x => string.Equals(x.Code, branchCode.Trim(), StringComparison.OrdinalIgnoreCase));
            var s = b is null ? null : sites.FirstOrDefault(x => x.BranchId == b.BranchId);
            return s is null ? null : (s, b!);
        }
        foreach (var b in branches.OrderBy(x => x.Name))
            if (sites.FirstOrDefault(x => x.BranchId == b.BranchId && (x.BookingEnabled || x.EnquiriesEnabled)) is { } s) return (s, b);
        return null;
    }

    public async Task<Result<PublicSiteDto>> PublicAsync(string? branchCode, CancellationToken ct)
    {
        if (await ResolveAsync(branchCode, ct) is not { } found || !(found.Site.BookingEnabled || found.Site.EnquiriesEnabled))
            return Error.NotFound("Site");
        var (s, b) = found;
        var branches = await _ctx.Branches.ListAsync(ct);
        var open = (await _db.Sites.AsNoTracking().Where(x => x.CompanyId == s.CompanyId && (x.BookingEnabled || x.EnquiriesEnabled)).Select(x => x.BranchId).ToListAsync(ct)).ToHashSet();
        var types = s.BookingEnabled ? await _online.RoomTypesAsync(s.CompanyId, ct) : Array.Empty<OnlineRoomType>();
        return new PublicSiteDto(b.Code, b.Name, b.Currency, s.Title, s.Tagline, s.About, s.Address, s.Phone, s.Email, s.WhatsApp, s.HeroImageUrl, s.AccentColor,
            s.BookingEnabled, s.EnquiriesEnabled, s.Terms, s.PaymentInstructions, s.HoldHours, types,
            branches.Where(x => open.Contains(x.BranchId)).OrderBy(x => x.Name).Select(x => new BranchLinkDto(x.Code, x.Name)).ToList());
    }

    // ---------- staff ----------

    public async Task<SiteDto> GetAsync(Guid? branchId, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(branchId, ct);
        var info = await _ctx.Branches.FindAsync(branch, ct);
        var s = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == branch && x.CompanyId == _ctx.CompanyId, ct);
        var url = await _ctx.PublicUrlAsync(branch, ct);
        return s is null
            ? new SiteDto(null, branch, info?.Code ?? "", info?.Name ?? "", null, null, null, null, null, null, null, null, false, 24, null, null, true, false, true, true, null, null, url)
            : ToDto(s, info?.Code ?? "", url);
    }

    private static SiteDto ToDto(Site s, string code, string? url) => new(s.Id, s.BranchId, code, s.Title, s.Tagline, s.About, s.Address, s.Phone, s.Email, s.WhatsApp, s.HeroImageUrl,
        s.AccentColor, s.BookingEnabled, s.HoldHours, s.PaymentInstructions, s.Terms, s.EnquiriesEnabled, s.QrEnabled, s.QrOrdering, s.QrSendToKitchen, s.UpdatedAt, s.UpdatedByName, url,
        s.WifiName, s.WifiPassword, s.CheckoutTime, s.RoomServiceOutletId);

    public async Task<Result<SiteDto>> SaveAsync(SaveSiteRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Title)) return Error.Validation("Give the site a title (usually the hotel's name).");
        if (r.HoldHours is < 1 or > 168) return Error.Validation("Unpaid bookings can be held for 1 to 168 hours.");
        if (PortalMath.CheckColor(r.AccentColor) is { } colour) return Error.Validation(colour);
        if (!string.IsNullOrWhiteSpace(r.HeroImageUrl) && !PortalMath.IsPictureAddress(r.HeroImageUrl.Trim())) return Error.Validation("The cover picture must be an uploaded picture or an https address.");
        if (!string.IsNullOrWhiteSpace(r.Email) && !PortalMath.IsEmail(r.Email.Trim())) return Error.Validation("The e-mail address does not look right.");
        var lengths = new (string? Value, int Max, string Name)[] { (r.Title, 128, "Title"), (r.Tagline, 256, "Tagline"), (r.About, 4000, "About"), (r.Address, 256, "Address"),
            (r.Phone, 32, "Phone"), (r.Email, 128, "E-mail"), (r.WhatsApp, 32, "WhatsApp"), (r.HeroImageUrl, 512, "Cover picture"), (r.PaymentInstructions, 1000, "Payment instructions"),
            (r.Terms, 4000, "Terms"), (r.WifiName, 64, "Wi-Fi name"), (r.WifiPassword, 64, "Wi-Fi password") };
        if (!string.IsNullOrWhiteSpace(r.CheckoutTime) && !TimeOnly.TryParseExact(r.CheckoutTime.Trim(), "HH:mm", out _)) return Error.Validation("Write the check-out time as HH:mm, e.g. 11:00.");
        foreach (var (value, max, field) in lengths)
            if (value?.Trim().Length > max) return Error.Validation($"{field} is too long (at most {max} characters).");
        if (r.BookingEnabled && string.IsNullOrWhiteSpace(r.PaymentInstructions))
            return Error.Validation("Say how guests pay the deposit (e.g. the MoMo number and name) before opening online booking.");

        var branch = await _ctx.BranchAsync(r.BranchId, ct);
        if (await _ctx.Branches.FindAsync(branch, ct) is not { } info || info.CompanyId != _ctx.CompanyId) return Error.NotFound("Branch");
        if (r.RoomServiceOutletId is { } rso && !(await _ctx.Branches.ListOutletsAsync(branch, ct)).Any(o => o.OutletId == rso && o.IsActive))
            return Error.Validation("Room service must come from an open outlet of this branch.");
        var s = await _db.Sites.FirstOrDefaultAsync(x => x.BranchId == branch, ct);
        if (s is null) { s = new Site { CompanyId = _ctx.CompanyId, BranchId = branch }; _db.Sites.Add(s); }
        s.Title = r.Title.Trim(); s.Tagline = Clean(r.Tagline); s.About = Clean(r.About); s.Address = Clean(r.Address); s.Phone = Clean(r.Phone); s.Email = Clean(r.Email)?.ToLowerInvariant();
        s.WhatsApp = Clean(r.WhatsApp); s.HeroImageUrl = Clean(r.HeroImageUrl); s.AccentColor = Clean(r.AccentColor); s.BookingEnabled = r.BookingEnabled; s.HoldHours = r.HoldHours;
        s.PaymentInstructions = Clean(r.PaymentInstructions); s.Terms = Clean(r.Terms); s.EnquiriesEnabled = r.EnquiriesEnabled; s.QrEnabled = r.QrEnabled; s.QrOrdering = r.QrOrdering;
        s.QrSendToKitchen = r.QrSendToKitchen; s.WifiName = Clean(r.WifiName); s.WifiPassword = Clean(r.WifiPassword); s.CheckoutTime = Clean(r.CheckoutTime);
        s.RoomServiceOutletId = r.RoomServiceOutletId; s.UpdatedAt = _ctx.Now; s.UpdatedByName = await _ctx.UserNameAsync(ct);
        await _db.SaveChangesAsync(ct);
        return ToDto(s, info.Code, await _ctx.PublicUrlAsync(branch, ct));
    }

    // ---------- pictures ----------

    public async Task<Result<ImageDto>> UploadAsync(UploadImageRequest r, CancellationToken ct)
    {
        if (!(_ctx.Has(Permissions.PortalManage) || _ctx.Has(Permissions.CatalogueManage) || _ctx.Has(Permissions.RoomsManage) || _ctx.Has(Permissions.PortalQrManage)))
            return Error.Forbidden("You are not allowed to upload pictures.");
        if (string.IsNullOrWhiteSpace(r.DataBase64)) return Error.Validation("Choose a picture.");
        var data = r.DataBase64;
        var comma = data.IndexOf(',');
        if (data.StartsWith("data:", StringComparison.Ordinal) && comma > 0) data = data[(comma + 1)..];
        if (data.Length > PortalMath.MaxImageBytes / 3 * 4 + 8) return Error.Validation("Pictures can be at most 2 MB. Make it smaller and try again.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(data); } catch (FormatException) { return Error.Validation("The picture could not be read."); }
        if (bytes.Length > PortalMath.MaxImageBytes) return Error.Validation("Pictures can be at most 2 MB. Make it smaller and try again.");
        if (PortalMath.SniffImage(bytes) is not { } type) return Error.Validation("Upload a JPEG, PNG or WebP picture.");
        var name = Path.GetFileName(r.FileName ?? "picture").Trim();
        if (name.Length == 0) name = "picture";
        if (name.Length > 128) name = name[^128..];
        var img = new Image { CompanyId = _ctx.CompanyId, ContentType = type, FileName = name, Size = bytes.Length, Bytes = bytes, UploadedAt = _ctx.Now,
            UploadedByName = await _ctx.UserNameAsync(ct) };
        _db.Images.Add(img);
        await _db.SaveChangesAsync(ct);
        return new ImageDto(img.Id, Url(img.Id), img.FileName, img.ContentType, img.Size, img.UploadedAt);
    }

    public static string Url(Guid id) => $"/api/public/images/{id:N}";

    public async Task<IReadOnlyList<ImageDto>> ImagesAsync(CancellationToken ct) =>
        (await _db.Images.AsNoTracking().Where(i => i.CompanyId == _ctx.CompanyId).OrderByDescending(i => i.UploadedAt).Take(200)
            .Select(i => new { i.Id, i.FileName, i.ContentType, i.Size, i.UploadedAt }).ToListAsync(ct))
        .Select(i => new ImageDto(i.Id, Url(i.Id), i.FileName, i.ContentType, i.Size, i.UploadedAt)).ToList();

    internal Task<Image?> ImageAsync(Guid id, CancellationToken ct) => _db.Images.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
