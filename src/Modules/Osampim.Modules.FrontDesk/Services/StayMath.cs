namespace Osampim.Modules.FrontDesk.Services;

/// <summary>Pure pricing, availability and fee rules for stays (unit-tested).</summary>
public static class StayMath
{
    public sealed record Price(decimal Rate, decimal? WeekendRate, decimal ExtraAdult, decimal ExtraChild);
    public sealed record Season(DateOnly From, DateOnly To, Guid? RoomTypeId, decimal AdjustPercent, decimal? FixedRate);

    public static IEnumerable<DateOnly> Nights(DateOnly arrival, DateOnly departure)
    {
        for (var d = arrival; d < departure; d = d.AddDays(1)) yield return d;
    }

    /// <summary>
    /// Price of one night. A room-type season beats a plan-wide one; the latest-starting season wins.
    /// A fixed season rate replaces the base; otherwise the weekend rate (if set) or base rate is adjusted by the season %.
    /// Guests above the base occupancy pay supplements: adults first fill the included places, then children.
    /// </summary>
    public static decimal NightRate(DateOnly night, Guid roomTypeId, Price price, IReadOnlyList<Season> seasons, ISet<DayOfWeek> weekend,
        int adults, int children, int baseOccupancy)
    {
        var season = seasons.Where(s => s.From <= night && night <= s.To && (s.RoomTypeId is null || s.RoomTypeId == roomTypeId))
            .OrderByDescending(s => s.RoomTypeId is not null).ThenByDescending(s => s.From).FirstOrDefault();
        decimal rate;
        if (season?.FixedRate is { } fixedRate) rate = fixedRate;
        else
        {
            rate = weekend.Contains(night.DayOfWeek) && price.WeekendRate is { } w ? w : price.Rate;
            if (season is not null) rate *= 1m + season.AdjustPercent / 100m;
        }
        var extraAdults = Math.Max(0, adults - baseOccupancy);
        var freePlaces = Math.Max(0, baseOccupancy - adults);
        var paidChildren = Math.Max(0, children - freePlaces);
        return R2(rate + extraAdults * price.ExtraAdult + paidChildren * price.ExtraChild);
    }

    /// <summary>Weekend nights from a setting like "Fri,Sat" (the nights of Friday and Saturday).</summary>
    public static HashSet<DayOfWeek> ParseWeekend(string? setting)
    {
        var result = new HashSet<DayOfWeek>();
        foreach (var part in (setting ?? "Fri,Sat").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            foreach (var d in Enum.GetValues<DayOfWeek>())
                if (d.ToString().StartsWith(part, StringComparison.OrdinalIgnoreCase) && part.Length >= 2) result.Add(d);
        return result;
    }

    /// <summary>Fee for cancelling: nothing inside the free window, otherwise a % of the first night.</summary>
    public static decimal CancellationFee(DateTimeOffset now, DateTimeOffset checkInAt, int freeHours, decimal feePercent, decimal firstNight) =>
        now <= checkInAt.AddHours(-freeHours) ? 0m : R2(firstNight * Math.Clamp(feePercent, 0m, 100m) / 100m);

    /// <summary>Fee for a no-show: the first N nights.</summary>
    public static decimal NoShowFee(IReadOnlyList<decimal> nightRates, int nights) => R2(nightRates.Take(Math.Max(0, nights)).Sum());

    public sealed record Booking(Guid RoomTypeId, Guid? RoomId, DateOnly Arrival, DateOnly Departure);
    public sealed record Block(Guid RoomId, DateOnly From, DateOnly To);

    /// <summary>
    /// Rooms of a type still free on a night: active rooms − rooms blocked that night − bookings (assigned or not) that night.
    /// Can go negative when the hotel is overbooked.
    /// </summary>
    public static int Available(DateOnly night, Guid roomTypeId, IReadOnlyList<(Guid RoomId, Guid RoomTypeId)> rooms, IReadOnlyList<Block> blocks, IReadOnlyList<Booking> bookings)
    {
        var typeRooms = rooms.Where(r => r.RoomTypeId == roomTypeId).Select(r => r.RoomId).ToHashSet();
        var blocked = blocks.Where(b => b.From <= night && night < b.To && typeRooms.Contains(b.RoomId)).Select(b => b.RoomId).Distinct().Count();
        var booked = bookings.Count(b => b.RoomTypeId == roomTypeId && b.Arrival <= night && night < b.Departure);
        return typeRooms.Count - blocked - booked;
    }

    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
