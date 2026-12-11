using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Events.Domain;
using Osampim.Modules.Events.Dtos;
using Osampim.Modules.Events.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Events.Services;

/// <summary>Venues and packages.</summary>
public sealed class SetupService
{
    private readonly EventsDbContext _db;
    private readonly EventsContext _ctx;
    public SetupService(EventsDbContext db, EventsContext ctx) { _db = db; _ctx = ctx; }

    private static VenueDto Dto(Venue v) => new(v.Id, v.Code, v.Name, v.CapacitySeated, v.CapacityStanding, v.HourlyRate, v.HalfDayRate, v.FullDayRate, v.BufferMinutes, v.IsActive, v.Notes);

    public async Task<IReadOnlyList<VenueDto>> VenuesAsync(CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        return (await _db.Venues.AsNoTracking().Where(v => v.BranchId == branch).OrderBy(v => v.Name).ToListAsync(ct)).Select(Dto).ToList();
    }

    public async Task<Result<VenueDto>> SaveVenueAsync(Guid? id, SaveVenueRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the venue.");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, r.Name, c => _db.Venues.AnyAsync(x => x.CompanyId == _ctx.CompanyId && x.Code == c && x.Id != (id ?? Guid.Empty), ct));
        if (r.CapacitySeated < 0 || r.CapacityStanding < 0 || r.HourlyRate < 0 || r.HalfDayRate < 0 || r.FullDayRate < 0 || r.BufferMinutes is < 0 or > 24 * 60)
            return Error.Validation("Capacities, rates and the buffer cannot be negative.");
        var branch = await _ctx.BranchAsync(ct);
        if (await _db.Venues.AnyAsync(v => v.BranchId == branch && v.Code == code && v.Id != (id ?? Guid.Empty), ct)) return Error.Conflict($"Venue code {code} is taken.");
        Venue? v = id is { } vid ? await _db.Venues.FirstOrDefaultAsync(x => x.Id == vid && x.BranchId == branch, ct) : null;
        if (id is not null && v is null) return Error.NotFound("Venue");
        if (v is null) { v = new Venue { CompanyId = _ctx.CompanyId, BranchId = branch }; _db.Venues.Add(v); }
        v.Code = code; v.Name = r.Name.Trim(); v.CapacitySeated = r.CapacitySeated; v.CapacityStanding = r.CapacityStanding; v.HourlyRate = r.HourlyRate; v.HalfDayRate = r.HalfDayRate;
        v.FullDayRate = r.FullDayRate; v.BufferMinutes = r.BufferMinutes; v.IsActive = r.IsActive; v.Notes = r.Notes?.Trim();
        await _db.SaveChangesAsync(ct);
        return Dto(v);
    }

    private static PackageDto Dto(Domain.Package p) => new(p.Id, p.Name, p.Kind, p.Description, p.MinimumGuests, p.IsActive,
        p.Items.Where(i => i.PerGuest).Sum(i => EventsMath.R2((i.Qty <= 0 ? 1 : i.Qty) * i.UnitPrice)), p.Items.Where(i => !i.PerGuest).Sum(i => EventsMath.R2(i.Qty * i.UnitPrice)),
        p.Items.OrderBy(i => i.SortOrder).Select(i => new PackageItemDto(i.Category, i.Description, i.Qty, i.UnitPrice, i.PerGuest)).ToList());

    public async Task<IReadOnlyList<PackageDto>> PackagesAsync(CancellationToken ct) =>
        (await _db.Packages.AsNoTracking().Include(p => p.Items).Where(p => p.CompanyId == _ctx.CompanyId).OrderBy(p => p.Kind).ThenBy(p => p.Name).ToListAsync(ct)).Select(Dto).ToList();

    public async Task<Result<PackageDto>> SavePackageAsync(Guid? id, SavePackageRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the package.");
        if (r.Items is null || r.Items.Count == 0) return Error.Validation("Add what the package includes.");
        if (r.Items.Any(i => string.IsNullOrWhiteSpace(i.Description) || i.Qty < 0 || i.UnitPrice < 0)) return Error.Validation("Every item needs a description, a quantity and a price.");
        var name = r.Name.Trim();
        if (await _db.Packages.AnyAsync(p => p.CompanyId == _ctx.CompanyId && p.Name == name && p.Id != (id ?? Guid.Empty), ct)) return Error.Conflict($"A package called {name} exists.");
        Domain.Package? p = id is { } pid ? await _db.Packages.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == pid && x.CompanyId == _ctx.CompanyId, ct) : null;
        if (id is not null && p is null) return Error.NotFound("Package");
        if (p is null) { p = new Domain.Package { CompanyId = _ctx.CompanyId }; _db.Packages.Add(p); }
        else { _db.PackageItems.RemoveRange(p.Items); p.Items.Clear(); }
        p.Name = name; p.Kind = r.Kind; p.Description = r.Description?.Trim(); p.MinimumGuests = Math.Max(0, r.MinimumGuests); p.IsActive = r.IsActive;
        var i = 0;
        foreach (var it in r.Items)
        {
            var item = new PackageItem { PackageId = p.Id, Package = p, Category = it.Category, Description = it.Description.Trim(), Qty = it.Qty, UnitPrice = it.UnitPrice, PerGuest = it.PerGuest, SortOrder = i++ };
            p.Items.Add(item); _db.PackageItems.Add(item);
        }
        await _db.SaveChangesAsync(ct);
        return Dto(p);
    }
}
