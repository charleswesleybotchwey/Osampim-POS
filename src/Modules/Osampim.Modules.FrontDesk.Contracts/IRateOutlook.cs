using Osampim.Shared.Results;

namespace Osampim.Modules.FrontDesk.Contracts;

/// <summary>
/// One room type on one night: rooms that can be sold, rooms taken (bookings, stays and blocks), the base plan's rate for that night (Rate) and
/// what it would be without rates set from accepted suggestions (BaseRate), so suggestions are always measured from the usual rate.
/// </summary>
public sealed record RoomNightOutlook(Guid RoomTypeId, string RoomTypeCode, string RoomTypeName, DateOnly Night, int Rooms, int Sold, int Blocked, decimal Rate, decimal BaseRate);

public sealed record BaseRatePlan(Guid Id, string Code, string Name);

/// <summary>Sprint 5.2 — rooms sold and prices per night for forecasts and pricing suggestions (FrontDesk implements it; no signed-in user needed).</summary>
public interface IRateOutlook
{
    /// <summary>The rack plan the suggestions are about (the first active rack plan).</summary>
    Task<BaseRatePlan?> BasePlanAsync(Guid companyId, CancellationToken ct);
    /// <summary>Nights from <paramref name="from"/> up to (not including) <paramref name="to"/>, past or future. Sold counts confirmed, tentative, in-house and departed stays.</summary>
    Task<IReadOnlyList<RoomNightOutlook>> OutlookAsync(Guid companyId, Guid branchId, DateOnly from, DateOnly to, CancellationToken ct);
    /// <summary>Sets one night's rate for one room type on a plan (a one-night fixed season, replacing an earlier one for the same night).</summary>
    Task<Result> SetNightRateAsync(Guid companyId, Guid ratePlanId, Guid roomTypeId, DateOnly night, decimal rate, string label, CancellationToken ct);
}
