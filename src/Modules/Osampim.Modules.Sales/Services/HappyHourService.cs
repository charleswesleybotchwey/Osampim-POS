using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Dtos;
using Osampim.Modules.Sales.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Sales.Services;

/// <summary>Timed promotions applied automatically when items are rung up.</summary>
public sealed class HappyHourService
{
    private readonly SalesDbContext _db;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    public HappyHourService(SalesDbContext db, ICurrentUser user, IClock clock) { _db = db; _user = user; _clock = clock; }
    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");

    private HappyHourDto ToDto(HappyHour h)
    {
        var local = TimeZoneInfo.ConvertTime(_clock.UtcNow, _clock.TimeZone).DateTime;
        var now = h.IsActive && KitchenMath.HappyHourApplies(h.Days, h.StartTime, h.EndTime, Array.Empty<Guid>(), local, Guid.Empty);
        return new HappyHourDto(h.Id, h.OutletId, h.Name, h.Days, h.StartTime, h.EndTime, h.DiscountPct, h.CategoryIds, h.IsActive, now);
    }

    public async Task<IReadOnlyList<HappyHourDto>> ListAsync(CancellationToken ct) =>
        (await _db.HappyHours.AsNoTracking().Where(h => h.CompanyId == CompanyId).OrderBy(h => h.StartTime).ThenBy(h => h.Name).ToListAsync(ct)).Select(ToDto).ToList();

    private static Error? Validate(SaveHappyHourRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Give the promotion a name.");
        if (r.DiscountPct is <= 0 or > 100) return Error.Validation("The discount must be between 0 and 100 %.");
        if (r.Days is <= 0 or > 127) return Error.Validation("Choose at least one day.");
        if (r.StartTime == r.EndTime) return Error.Validation("Start and end times must differ.");
        return null;
    }

    public async Task<Result<HappyHourDto>> CreateAsync(SaveHappyHourRequest r, CancellationToken ct)
    {
        if (Validate(r) is { } e) return e;
        var h = new HappyHour { CompanyId = CompanyId };
        Apply(h, r);
        _db.HappyHours.Add(h);
        await _db.SaveChangesAsync(ct);
        return ToDto(h);
    }

    public async Task<Result<HappyHourDto>> UpdateAsync(Guid id, SaveHappyHourRequest r, CancellationToken ct)
    {
        if (Validate(r) is { } e) return e;
        var h = await _db.HappyHours.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (h is null) return Error.NotFound("Happy hour");
        Apply(h, r);
        await _db.SaveChangesAsync(ct);
        return ToDto(h);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct)
    {
        var h = await _db.HappyHours.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (h is null) return Result.Failure(Error.NotFound("Happy hour"));
        _db.HappyHours.Remove(h);   // soft delete
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private static void Apply(HappyHour h, SaveHappyHourRequest r)
    {
        h.Name = r.Name.Trim(); h.OutletId = r.OutletId; h.Days = r.Days; h.StartTime = r.StartTime; h.EndTime = r.EndTime;
        h.DiscountPct = Math.Round(r.DiscountPct, 2); h.CategoryIds = (r.CategoryIds ?? new()).Distinct().ToList(); h.IsActive = r.IsActive;
    }
}
