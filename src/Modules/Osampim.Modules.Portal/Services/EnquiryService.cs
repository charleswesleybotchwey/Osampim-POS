using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Portal.Domain;
using Osampim.Modules.Portal.Dtos;
using Osampim.Modules.Portal.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Portal.Services;

/// <summary>Event, group and general enquiries from the site, followed up by staff.</summary>
public sealed class EnquiryService
{
    private readonly PortalDbContext _db;
    private readonly PortalContext _ctx;
    private readonly SiteService _sites;
    private readonly INotifier _notifier;

    public EnquiryService(PortalDbContext db, PortalContext ctx, SiteService sites, INotifier notifier) { _db = db; _ctx = ctx; _sites = sites; _notifier = notifier; }

    public async Task<Result> CreateAsync(PublicEnquiryRequest r, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(r.Website)) return Result.Failure(Error.Validation("Please try again."));
        if (await _sites.ResolveAsync(r.Branch, ct) is not { } found || !found.Site.EnquiriesEnabled) return Result.Failure(Error.Conflict("Enquiries are closed. Please call us."));
        var name = r.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 128) return Result.Failure(Error.Validation("Enter your name."));
        if (string.IsNullOrWhiteSpace(r.Phone) && string.IsNullOrWhiteSpace(r.Email)) return Result.Failure(Error.Validation("Give a phone number or an e-mail address so we can reply."));
        if (!string.IsNullOrWhiteSpace(r.Email) && !PortalMath.IsEmail(r.Email.Trim())) return Result.Failure(Error.Validation("The e-mail address does not look right."));
        if (r.Phone?.Trim().Length > 32) return Result.Failure(Error.Validation("The phone number is too long."));
        var message = r.Message?.Trim() ?? "";
        if (message.Length is < 5 or > 2000) return Result.Failure(Error.Validation("Tell us a little about what you need (up to 2000 characters)."));
        if (r.Guests is < 1 or > 100000) return Result.Failure(Error.Validation("Check the number of guests."));
        if (r.EventDate is { } d && d < DateOnly.FromDateTime(_ctx.Now.UtcDateTime).AddDays(-1)) return Result.Failure(Error.Validation("The date is in the past."));
        if (!Enum.IsDefined(r.Kind)) return Result.Failure(Error.Validation("Choose what the enquiry is about."));
        var e = new Enquiry
        {
            CompanyId = found.Site.CompanyId, BranchId = found.Site.BranchId, Kind = r.Kind, Name = name, Phone = Clean(r.Phone), Email = Clean(r.Email)?.ToLowerInvariant(),
            EventDate = r.EventDate, Guests = r.Guests, Message = message, CreatedAt = _ctx.Now
        };
        _db.Enquiries.Add(e);
        await _db.SaveChangesAsync(ct);
        await _notifier.BranchAsync(e.BranchId, "portal.enquiry", new { e.Id, e.Kind, e.Name }, ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<EnquiryDto>> ListAsync(Guid? branchId, EnquiryStatus? status, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(branchId, ct);
        var q = _db.Enquiries.AsNoTracking().Where(x => x.CompanyId == _ctx.CompanyId && x.BranchId == branch);
        if (status is { } s) q = q.Where(x => x.Status == s);
        return (await q.OrderByDescending(x => x.CreatedAt).Take(300).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<Result<EnquiryDto>> UpdateAsync(Guid id, UpdateEnquiryRequest r, CancellationToken ct)
    {
        if (!Enum.IsDefined(r.Status)) return Error.Validation("Choose a status.");
        if (r.StaffNote?.Length > 1024) return Error.Validation("The note is too long.");
        var e = await _db.Enquiries.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (e is null) return Error.NotFound("Enquiry");
        e.Status = r.Status; e.StaffNote = Clean(r.StaffNote); e.HandledAt = _ctx.Now; e.HandledByName = await _ctx.UserNameAsync(ct);
        await _db.SaveChangesAsync(ct);
        return ToDto(e);
    }

    private static EnquiryDto ToDto(Enquiry e) => new(e.Id, e.Kind, e.Name, e.Phone, e.Email, e.EventDate, e.Guests, e.Message, e.Status, e.StaffNote, e.CreatedAt, e.HandledAt, e.HandledByName);
    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
