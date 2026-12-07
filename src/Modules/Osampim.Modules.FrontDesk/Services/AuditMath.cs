namespace Osampim.Modules.FrontDesk.Services;

/// <summary>Hotel statistics for one business date.</summary>
public static class AuditMath
{
    /// <summary>Occupancy % (sold / available), ADR (room revenue / sold) and RevPAR (room revenue / available).</summary>
    public static (decimal Occupancy, decimal Adr, decimal RevPar) Stats(int available, int sold, decimal roomRevenue) => (
        available > 0 ? Math.Round(100m * sold / available, 1, MidpointRounding.AwayFromZero) : 0m,
        sold > 0 ? StayMath.R2(roomRevenue / sold) : 0m,
        available > 0 ? StayMath.R2(roomRevenue / available) : 0m);

    /// <summary>The nights an in-house guest owes up to <paramref name="upTo"/> (exclusive) that are not yet on the folio.</summary>
    public static IReadOnlyList<DateOnly> DueNights(IEnumerable<DateOnly> stayNights, IEnumerable<DateOnly?> posted, DateOnly upTo)
    {
        var done = posted.Where(d => d != null).Select(d => d!.Value).ToHashSet();
        return stayNights.Where(d => d < upTo && !done.Contains(d)).Distinct().OrderBy(d => d).ToList();
    }

    /// <summary>Overstay: nights from the booked departure up to <paramref name="end"/>, charged at the last booked rate.</summary>
    public static IReadOnlyList<(DateOnly Date, decimal Rate)> Overstay(DateOnly bookedDeparture, DateOnly end, decimal lastRate)
    {
        var list = new List<(DateOnly, decimal)>();
        for (var d = bookedDeparture; d < end; d = d.AddDays(1)) list.Add((d, lastRate));
        return list;
    }

    /// <summary>Days an invoice is past due (0 when not due yet or settled).</summary>
    public static int DaysOverdue(DateOnly due, DateOnly today, decimal balance) => balance > 0.004m && today > due ? today.DayNumber - due.DayNumber : 0;
}
