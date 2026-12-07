namespace Osampim.Modules.Sales.Services;

/// <summary>
/// Splits a bill's order discount and tax across its lines so product reports add up to the bill.
/// Net = what the outlet earned on the line: after line and order discounts, without tax and service charge.
/// Rounding differences go to the largest line, so Σ line net equals the bill's net exactly.
/// </summary>
public static class ReportMath
{
    public sealed record OrderFigures(decimal Subtotal, decimal OrderDiscount, decimal TaxTotal, bool PricesIncludeTax);
    public sealed record LineFigures(decimal LineTotal, decimal LineDiscount, bool TaxExempt);
    public sealed record LineAmounts(decimal Gross, decimal Discount, decimal Net, decimal Tax);

    public static decimal OrderNet(OrderFigures o) => R2(o.Subtotal - o.OrderDiscount - (o.PricesIncludeTax ? o.TaxTotal : 0m));

    public static IReadOnlyList<LineAmounts> Allocate(OrderFigures o, IReadOnlyList<LineFigures> lines)
    {
        if (lines.Count == 0) return Array.Empty<LineAmounts>();
        var ratio = o.Subtotal == 0m ? 0m : (o.Subtotal - o.OrderDiscount) / o.Subtotal;
        var after = lines.Select(l => l.LineTotal * ratio).ToList();
        var taxableAfter = lines.Select((l, i) => l.TaxExempt ? 0m : after[i]).Sum();

        var result = new LineAmounts[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var tax = l.TaxExempt || taxableAfter == 0m ? 0m : o.TaxTotal * after[i] / taxableAfter;
            var net = after[i] - (o.PricesIncludeTax ? tax : 0m);
            result[i] = new LineAmounts(R2(l.LineTotal + l.LineDiscount), R2(l.LineDiscount + (l.LineTotal - after[i])), R2(net), R2(tax));
        }

        // Put rounding residue on the largest line.
        var big = Array.IndexOf(result, result.OrderByDescending(r => Math.Abs(r.Net)).First());
        var netGap = OrderNet(o) - result.Sum(r => r.Net);
        var taxGap = (taxableAfter == 0m ? 0m : o.TaxTotal) - result.Sum(r => r.Tax);
        var discountGap = R2(lines.Sum(l => l.LineDiscount) + o.OrderDiscount) - result.Sum(r => r.Discount);
        if (netGap != 0m || taxGap != 0m || discountGap != 0m)
            result[big] = result[big] with { Net = result[big].Net + netGap, Tax = result[big].Tax + taxGap, Discount = result[big].Discount + discountGap };
        return result;
    }

    private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
