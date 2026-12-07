using FluentAssertions;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Services;

namespace Osampim.Tests;

public class OrderCalculatorTests
{
    private static readonly List<TaxComponentInfo> Taxes = new()
    {
        new("TL", "Tourism Levy", 0.01m, "Cascading", 1, true),
        new("VAT", "VAT", 0.20m, "Flat", 10, true),
    };

    private static Order Sample()
    {
        var o = new Order();
        o.Lines.Add(new OrderLine { Qty = 2, UnitPrice = 65m, ModifiersTotal = 5m });          // 140.00
        o.Lines.Add(new OrderLine { Qty = 1, UnitPrice = 20m, DiscountType = DiscountType.Percent, DiscountValue = 50 }); // 10.00
        o.Lines.Add(new OrderLine { Qty = 3, UnitPrice = 10m, IsVoided = true });                // ignored
        return o;
    }

    [Fact]
    public void Inclusive_prices_back_out_tax_and_keep_total()
    {
        var o = Sample();
        OrderCalculator.Compute(o, Taxes, pricesIncludeTax: true, serviceChargeRate: 0m);
        o.Subtotal.Should().Be(150m);
        o.Total.Should().Be(150m);
        o.TaxTotal.Should().BeApproximately(150m - 150m / 1.212m, 0.01m);
        o.Lines[2].LineTotal.Should().Be(0m);
    }

    [Fact]
    public void Exclusive_prices_add_tax_and_service_charge()
    {
        var o = Sample();
        o.DiscountType = DiscountType.Amount; o.DiscountValue = 10m;
        OrderCalculator.Compute(o, Taxes, pricesIncludeTax: false, serviceChargeRate: 0.10m);
        o.DiscountAmount.Should().Be(10m);
        o.ServiceChargeAmount.Should().Be(14m);           // 10% of 140
        o.TaxTotal.Should().Be(29.68m);                   // 140 × (1.01×1.2 − 1) = 29.68
        o.Total.Should().Be(140m + 14m + 29.68m);
    }

    [Fact]
    public void Tax_exempt_lines_are_excluded_from_the_taxable_base()
    {
        var o = new Order();
        o.Lines.Add(new OrderLine { Qty = 1, UnitPrice = 100m, TaxExempt = true });
        o.Lines.Add(new OrderLine { Qty = 1, UnitPrice = 121.2m });
        OrderCalculator.Compute(o, Taxes, pricesIncludeTax: true, serviceChargeRate: 0m);
        o.TaxTotal.Should().Be(21.2m);
        o.Total.Should().Be(221.2m);
    }

    [Fact]
    public void Percent_discount_is_clamped_to_100()
    {
        var o = new Order { DiscountType = DiscountType.Percent, DiscountValue = 250 };
        o.Lines.Add(new OrderLine { Qty = 1, UnitPrice = 50m });
        OrderCalculator.Compute(o, Taxes, true, 0m);
        o.DiscountAmount.Should().Be(50m);
        o.Total.Should().Be(0m);
    }
}

public class RefundMathTests
{
    [Fact]
    public void Line_refund_allocates_order_discount_pro_rata()
    {
        // Bill: 2 × 50 = 100 subtotal, 10% order discount → 90 paid. Refund 1 unit → 45.
        var line = new OrderLine { Qty = 2, UnitPrice = 50m, LineTotal = 100m };
        decimal subtotal = 100m, discount = 10m;
        var ratio = (subtotal - discount) / subtotal;
        var amount = OrderCalculator.R2(line.LineTotal / line.Qty * 1 * ratio);
        amount.Should().Be(45m);
    }
}
