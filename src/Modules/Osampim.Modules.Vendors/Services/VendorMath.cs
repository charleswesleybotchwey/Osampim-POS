using Osampim.Modules.Vendors.Domain;

namespace Osampim.Modules.Vendors.Services;

/// <summary>The pure rules of vendor statements: rent for a period, commission with a monthly minimum, utilities from meter readings, the net due.</summary>
public static class VendorMath
{
    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public static decimal MonthlyRent(decimal rent, RentPeriod p) => p switch { RentPeriod.Quarterly => rent / 3m, RentPeriod.Annual => rent / 12m, _ => rent };

    /// <summary>Months (fractional, by days in each calendar month) of the period that the contract covers.</summary>
    public static decimal CoveredMonths(DateOnly from, DateOnly to, DateOnly contractStart, DateOnly? contractEnd)
    {
        var start = from > contractStart ? from : contractStart;
        var end = contractEnd is { } e && e < to ? e : to;
        if (end < start) return 0;
        decimal months = 0;
        for (var m = new DateOnly(start.Year, start.Month, 1); m <= end; m = m.AddMonths(1))
        {
            var mEnd = m.AddMonths(1).AddDays(-1);
            var a = start > m ? start : m; var b = end < mEnd ? end : mEnd;
            if (b >= a) months += (decimal)(b.DayNumber - a.DayNumber + 1) / (mEnd.DayNumber - m.DayNumber + 1);
        }
        return months;
    }

    public sealed record Figures(decimal CollectedSales, decimal CommissionBase, decimal Commission, decimal Rent, decimal Net);

    /// <summary>
    /// Sales collected by the hotel for the vendor (less refunds) − commission (share of sales before tax, or of everything collected; at least the monthly minimum)
    /// − rent − utilities − other charges = net due to the vendor (negative: the vendor owes the hotel).
    /// </summary>
    public static Figures Compute(decimal sales, decimal taxes, decimal refunds, decimal refundedTax, decimal sharePercent, decimal minimumMonthly, bool onNet,
        decimal monthlyRent, decimal months, decimal utilities, decimal otherCharges)
    {
        var collected = R2(sales - refunds);
        var commissionBase = R2(onNet ? collected - (taxes - refundedTax) : collected);
        var commission = R2(Math.Max(commissionBase * sharePercent / 100m, minimumMonthly * months));
        var rent = R2(monthlyRent * months);
        return new Figures(collected, commissionBase, commission, rent, R2(collected - commission - rent - utilities - otherCharges));
    }

    /// <summary>Units used since the previous reading; a reading below the previous one is a meter that rolled over at its maximum.</summary>
    public static decimal Units(decimal previous, decimal reading, decimal rollover = 0)
    {
        if (reading >= previous) return reading - previous;
        if (rollover > previous) return rollover - previous + reading;
        throw new ArgumentException("The reading is lower than the previous one.");
    }
}
