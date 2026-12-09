using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Results;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>Sprint 5.2 — the numbers behind occupancy forecasts and pricing suggestions, and applying an accepted suggestion.</summary>
public sealed class RateOutlook : IRateOutlook
{
    /// <summary>A one-night season written by an accepted suggestion starts with this, so it is recognised and replaced next time.</summary>
    public const string SuggestedPrefix = "Suggested";
    private static readonly ReservationStatus[] Taken =
        { ReservationStatus.Tentative, ReservationStatus.Confirmed, ReservationStatus.CheckedIn, ReservationStatus.CheckedOut };
    private readonly FrontDeskDbContext _db;
    private readonly ISettingsReader _settings;

    public RateOutlook(FrontDeskDbContext db, ISettingsReader settings) { _db = db; _settings = settings; }

    public async Task<BaseRatePlan?> BasePlanAsync(Guid companyId, CancellationToken ct) =>
        await _db.RatePlans.AsNoTracking().Where(p => p.CompanyId == companyId && p.IsActive && p.Kind == RatePlanKind.Rack && p.CorporateAccountId == null)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Code).Select(p => new BaseRatePlan(p.Id, p.Code, p.Name)).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<RoomNightOutlook>> OutlookAsync(Guid companyId, Guid branchId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (to <= from) return Array.Empty<RoomNightOutlook>();
        var types = await _db.RoomTypes.AsNoTracking().Where(t => t.CompanyId == companyId && t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct);
        var rooms = (await _db.Rooms.AsNoTracking().Where(r => r.BranchId == branchId && r.IsActive).Select(r => new { r.Id, r.RoomTypeId }).ToListAsync(ct))
            .Select(r => (r.Id, r.RoomTypeId)).ToList();
        var blocks = (await _db.RoomBlocks.AsNoTracking().Where(b => b.BranchId == branchId && b.From < to && b.To > from).ToListAsync(ct))
            .Select(b => new StayMath.Block(b.RoomId, b.From, b.To)).ToList();
        var bookings = (await _db.ReservationRooms.AsNoTracking()
            .Where(x => x.Reservation.BranchId == branchId && Taken.Contains(x.Reservation.Status) && !x.IsCancelled && x.Arrival < to && x.Departure > from)
            .Select(x => new { x.RoomTypeId, x.RoomId, x.Arrival, x.Departure }).ToListAsync(ct))
            .Select(x => new StayMath.Booking(x.RoomTypeId, x.RoomId, x.Arrival, x.Departure)).ToList();
        var plan = await BasePlanAsync(companyId, ct);
        var prices = plan is null ? new() : await _db.Set<RatePlanPrice>().AsNoTracking().Where(p => p.RatePlanId == plan.Id).ToListAsync(ct);
        var seasonRows = plan is null ? new() : await _db.Set<RateSeason>().AsNoTracking().Where(s => s.RatePlanId == plan.Id && s.From < to && s.To >= from).ToListAsync(ct);
        var seasons = seasonRows.Select(s => new StayMath.Season(s.From, s.To, s.RoomTypeId, s.AdjustPercent, s.FixedRate)).ToList();
        var usualSeasons = seasonRows.Where(s => !s.Name.StartsWith(SuggestedPrefix, StringComparison.Ordinal))
            .Select(s => new StayMath.Season(s.From, s.To, s.RoomTypeId, s.AdjustPercent, s.FixedRate)).ToList();
        var weekend = StayMath.ParseWeekend(await _settings.GetAsync(branchId, "frontdesk.weekend_days", ct));
        var result = new List<RoomNightOutlook>();
        foreach (var t in types)
        {
            var count = rooms.Count(r => r.RoomTypeId == t.Id);
            if (count == 0) continue;
            var price = prices.FirstOrDefault(p => p.RoomTypeId == t.Id);
            for (var night = from; night < to; night = night.AddDays(1))
            {
                var free = StayMath.Available(night, t.Id, rooms, blocks, Array.Empty<StayMath.Booking>());
                var blocked = count - free;
                var sold = bookings.Count(b => b.RoomTypeId == t.Id && b.Arrival <= night && night < b.Departure);
                var p = price is null ? null : new StayMath.Price(price.Rate, price.WeekendRate, price.ExtraAdult, price.ExtraChild);
                var rate = p is null ? 0m : StayMath.NightRate(night, t.Id, p, seasons, weekend, t.BaseOccupancy, 0, t.BaseOccupancy);
                var usual = p is null ? 0m : StayMath.NightRate(night, t.Id, p, usualSeasons, weekend, t.BaseOccupancy, 0, t.BaseOccupancy);
                result.Add(new RoomNightOutlook(t.Id, t.Code, t.Name, night, count, sold, blocked, rate, usual));
            }
        }
        return result;
    }

    public async Task<Result> SetNightRateAsync(Guid companyId, Guid ratePlanId, Guid roomTypeId, DateOnly night, decimal rate, string label, CancellationToken ct)
    {
        if (rate <= 0) return Result.Failure(Error.Validation("The rate must be more than zero."));
        var plan = await _db.RatePlans.Include(p => p.Seasons).FirstOrDefaultAsync(p => p.Id == ratePlanId && p.CompanyId == companyId, ct);
        if (plan is null) return Result.Failure(Error.NotFound("Rate plan"));
        if (!await _db.RoomTypes.AnyAsync(t => t.Id == roomTypeId && t.CompanyId == companyId, ct)) return Result.Failure(Error.NotFound("Room type"));
        plan.Seasons.RemoveAll(s => s.RoomTypeId == roomTypeId && s.From == night && s.To == night && s.Name.StartsWith(SuggestedPrefix));
        plan.Seasons.Add(new RateSeason { RatePlan = plan, Name = $"{SuggestedPrefix}: {label}".Length > 64 ? $"{SuggestedPrefix}: {label}"[..64] : $"{SuggestedPrefix}: {label}",
            From = night, To = night, RoomTypeId = roomTypeId, FixedRate = StayMath.R2(rate) });
        if (plan.IsOnline) plan.Raise(new InventoryChanged(companyId, null, night, night.AddDays(1)));
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
