using Osampim.Modules.Maintenance.Domain;

namespace Osampim.Modules.Maintenance.Services;

/// <summary>Pure rules: straight-line depreciation with catch-up, disposal gain or loss, response times, preventive due dates, fuel consumption.</summary>
public static class MaintenanceMath
{
    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    public static DateOnly MonthOf(DateOnly d) => new(d.Year, d.Month, 1);
    public static int MonthsBetween(DateOnly fromMonth, DateOnly toMonth) => (toMonth.Year - fromMonth.Year) * 12 + toMonth.Month - fromMonth.Month;

    public static decimal Depreciable(decimal cost, decimal salvage) => Math.Max(0, cost - salvage);
    public static decimal Monthly(decimal cost, decimal salvage, int lifeMonths) => lifeMonths <= 0 ? 0 : R2(Depreciable(cost, salvage) / lifeMonths);

    /// <summary>
    /// Depreciation due for an asset up to and including <paramref name="month"/>: every month from the later of its start and the month after the last
    /// posted one, at cost less salvage over the life, never beyond what is left to depreciate. The last month takes the rounding remainder.
    /// </summary>
    public static (decimal Amount, int Months) Due(decimal cost, decimal salvage, int lifeMonths, DateOnly? start, decimal accumulated, DateOnly? depreciatedTo, DateOnly month)
    {
        if (lifeMonths <= 0 || start is null) return (0, 0);
        var first = MonthOf(start.Value);
        if (depreciatedTo is { } done && MonthOf(done).AddMonths(1) > first) first = MonthOf(done).AddMonths(1);
        var target = MonthOf(month);
        if (target < first) return (0, 0);
        var months = MonthsBetween(first, target) + 1;
        var left = Depreciable(cost, salvage) - accumulated;
        if (left <= 0) return (0, months);
        var amount = Monthly(cost, salvage, lifeMonths) * months;
        // the final month of the life absorbs rounding
        var lifeEnd = MonthOf(start.Value).AddMonths(lifeMonths - 1);
        if (target >= lifeEnd || amount > left) amount = left;
        return (R2(amount), months);
    }

    public static decimal BookValue(decimal cost, decimal accumulated) => cost - accumulated;

    /// <summary>Gain (+) or loss (−) on disposal.</summary>
    public static decimal DisposalResult(decimal cost, decimal accumulated, decimal proceeds) => R2(proceeds - BookValue(cost, accumulated));

    /// <summary>Parses "Urgent:4,High:24,Normal:72,Low:168".</summary>
    public static Dictionary<TicketPriority, int> ResponseHours(string? setting)
    {
        var map = new Dictionary<TicketPriority, int> { [TicketPriority.Urgent] = 4, [TicketPriority.High] = 24, [TicketPriority.Normal] = 72, [TicketPriority.Low] = 168 };
        foreach (var part in (setting ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split(':', StringSplitOptions.TrimEntries);
            if (kv.Length == 2 && Enum.TryParse<TicketPriority>(kv[0], true, out var p) && int.TryParse(kv[1], out var h) && h > 0) map[p] = h;
        }
        return map;
    }

    /// <summary>A schedule is due when its date (less the lead days) has come, or the asset has run its meter interval since the last service.</summary>
    public static bool IsDue(DateOnly nextDue, int leadDays, DateOnly today, decimal everyMeter, decimal lastMeter, decimal currentMeter) =>
        nextDue.AddDays(-leadDays) <= today || (everyMeter > 0 && currentMeter - lastMeter >= everyMeter);

    public static DateOnly NextDue(DateOnly done, int everyDays, DateOnly current) => everyDays > 0 ? done.AddDays(everyDays) : current.AddYears(1);

    /// <summary>Consumption between two fills: litres of the later fill over the meter units run since the earlier one (litres per hour or per km).</summary>
    public static decimal? Consumption(decimal previousMeter, decimal meter, decimal litres) =>
        meter > previousMeter && previousMeter > 0 ? Math.Round(litres / (meter - previousMeter), 3) : null;

    public static decimal Units(decimal previous, decimal reading, decimal rollover = 0)
    {
        if (reading >= previous) return reading - previous;
        if (rollover > previous) return rollover - previous + reading;
        throw new ArgumentException("The reading is below the previous one.");
    }
}
