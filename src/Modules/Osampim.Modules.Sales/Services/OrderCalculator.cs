using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Sales.Domain;

namespace Osampim.Modules.Sales.Services;

/// <summary>
/// Pure totals computation (unit-tested; mirrored in apps/web/src/features/pos/calc.ts for the cart display).
/// Lines: lineGross = qty × (unitPrice + modifiers); line discount applied; Subtotal = Σ non-voided line totals.
/// Order discount applied on Subtotal; service charge on (Subtotal − discount); tax computed on the taxable part
/// (non-exempt lines, discount allocated pro-rata) either backed out of inclusive prices or added on top.
/// </summary>
public static class OrderCalculator
{
    public static void Compute(Order order, IReadOnlyList<TaxComponentInfo> taxes, bool pricesIncludeTax, decimal serviceChargeRate)
    {
        decimal subtotal = 0m, taxableSubtotal = 0m;
        foreach (var line in order.Lines)
        {
            if (line.IsVoided) { line.LineTotal = 0m; line.DiscountAmount = 0m; continue; }
            var unit = line.UnitPrice + line.ModifiersTotal;
            var gross = R2(line.Qty * unit);
            line.DiscountAmount = line.DiscountType switch
            {
                DiscountType.Percent => R2(gross * Math.Clamp(line.DiscountValue, 0m, 100m) / 100m),
                DiscountType.Amount => Math.Min(R2(line.DiscountValue), gross),
                _ => 0m
            };
            line.LineTotal = gross - line.DiscountAmount;
            subtotal += line.LineTotal;
            if (!line.TaxExempt) taxableSubtotal += line.LineTotal;
        }

        order.Subtotal = R2(subtotal);
        order.DiscountAmount = order.DiscountType switch
        {
            DiscountType.Percent => R2(order.Subtotal * Math.Clamp(order.DiscountValue, 0m, 100m) / 100m),
            DiscountType.Amount => Math.Min(R2(order.DiscountValue), order.Subtotal),
            _ => 0m
        };
        var afterDiscount = order.Subtotal - order.DiscountAmount;
        order.ServiceChargeRate = serviceChargeRate;
        order.ServiceChargeAmount = R2(afterDiscount * serviceChargeRate);

        // Allocate the order discount to the taxable part pro-rata.
        var taxableAfterDiscount = order.Subtotal == 0m ? 0m : afterDiscount * (taxableSubtotal / order.Subtotal);
        var breakdown = TaxCalculator.Compute(R2(taxableAfterDiscount), taxes, pricesIncludeTax);
        order.PricesIncludeTax = pricesIncludeTax;
        order.TaxTotal = R2(breakdown.TotalTax);
        order.TaxLinesJson = System.Text.Json.JsonSerializer.Serialize(breakdown.Lines.Select(l => new { l.Code, l.Name, l.Rate, Amount = R2(l.Amount) }));
        order.Total = R2(afterDiscount + order.ServiceChargeAmount + (pricesIncludeTax ? 0m : order.TaxTotal));
    }

    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
