using Osampim.Modules.Organisation.Contracts;

namespace Osampim.Modules.Events.Services;

public sealed record PricedLine(decimal Qty, decimal Amount);
public sealed record EventTotals(decimal Subtotal, decimal Discount, decimal Net, IReadOnlyList<TaxLine> Taxes, decimal TaxTotal, decimal Total);

/// <summary>Pure rules: line pricing per guest, totals with taxes, deposits and instalments, venue charges and clashes, profitability.</summary>
public static class EventsMath
{
    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public static PricedLine Price(decimal qty, decimal unitPrice, bool perGuest, int guests)
    {
        var q = perGuest ? guests * (qty <= 0 ? 1 : qty) : qty;
        return new PricedLine(q, R2(q * unitPrice));
    }

    /// <summary>Totals after a discount; taxes are added on top or taken out of tax-inclusive prices.</summary>
    public static EventTotals Totals(IEnumerable<decimal> amounts, decimal discount, IReadOnlyList<TaxComponentInfo> taxes, bool pricesIncludeTax)
    {
        var subtotal = R2(amounts.Sum());
        var d = Math.Clamp(R2(discount), 0, subtotal);
        var b = TaxCalculator.Compute(subtotal - d, taxes, pricesIncludeTax);
        var taxTotal = b.Lines.Sum(l => l.Amount);
        var total = pricesIncludeTax ? subtotal - d : R2(subtotal - d + taxTotal);
        return new EventTotals(subtotal, d, R2(total - taxTotal), b.Lines, taxTotal, total);
    }

    public static decimal Deposit(decimal total, decimal percent) => R2(total * Math.Clamp(percent, 0, 100) / 100m);

    /// <summary>Default plan: the deposit now, the balance a number of days before the event (or now if that has passed).</summary>
    public static IReadOnlyList<(string Label, DateOnly Due, decimal Amount)> Plan(decimal total, decimal depositPercent, DateOnly today, DateOnly eventDate, int balanceDaysBefore)
    {
        var deposit = Deposit(total, depositPercent);
        var balanceDue = eventDate.AddDays(-balanceDaysBefore);
        if (balanceDue < today) balanceDue = today;
        var plan = new List<(string, DateOnly, decimal)>();
        if (deposit > 0) plan.Add(("Deposit", today, deposit));
        if (total - deposit > 0) plan.Add(("Balance", balanceDue, R2(total - deposit)));
        return plan;
    }

    /// <summary>The cheapest of hourly, half-day (up to 5 hours) and full-day rates for the hours booked; days beyond the first at the full-day rate.</summary>
    public static decimal VenueCharge(double hours, decimal hourly, decimal halfDay, decimal fullDay)
    {
        if (hours <= 0) return 0;
        var days = (int)Math.Floor(hours / 24);
        var rest = hours - days * 24;
        var options = new List<decimal>();
        if (hourly > 0) options.Add(R2(hourly * (decimal)Math.Ceiling(rest)));
        if (halfDay > 0 && rest <= 5) options.Add(halfDay);
        if (fullDay > 0) options.Add(fullDay);
        var part = rest <= 0 ? 0 : options.Count == 0 ? 0 : options.Min();
        return R2(days * (fullDay > 0 ? fullDay : hourly * 24) + part);
    }

    /// <summary>Two bookings clash when they overlap once each is widened by the venue's set-up buffer.</summary>
    public static bool Clash(DateTimeOffset aStart, DateTimeOffset aEnd, DateTimeOffset bStart, DateTimeOffset bEnd, int bufferMinutes) =>
        aStart < bEnd.AddMinutes(bufferMinutes) && bStart < aEnd.AddMinutes(bufferMinutes);

    /// <summary>What is due on an instalment plan by a date, and what of that is still unpaid.</summary>
    public static decimal OverdueAmount(IEnumerable<(DateOnly Due, decimal Amount)> plan, decimal paid, DateOnly today) =>
        Math.Max(0, R2(plan.Where(p => p.Due <= today).Sum(p => p.Amount) - paid));
}
