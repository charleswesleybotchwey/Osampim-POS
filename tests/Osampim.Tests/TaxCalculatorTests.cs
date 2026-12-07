using FluentAssertions;
using Osampim.Modules.Organisation.Contracts;

namespace Osampim.Tests;

public class TaxCalculatorTests
{
    private static readonly List<TaxComponentInfo> Ghana2026 = new()
    {
        new("TL", "Tourism Levy", 0.01m, "Cascading", 1, true),
        new("VAT", "VAT", 0.20m, "Flat", 10, true),
    };

    [Fact]
    public void Exclusive_price_adds_levy_then_vat_on_top()
    {
        var r = TaxCalculator.Compute(100m, Ghana2026, amountIncludesTax: false);
        r.Net.Should().Be(100m);
        r.Lines.Single(l => l.Code == "TL").Amount.Should().Be(1m);
        r.Lines.Single(l => l.Code == "VAT").Amount.Should().Be(20.2m);
        r.Gross.Should().Be(121.2m);
    }

    [Fact]
    public void Inclusive_price_backs_out_the_same_amounts()
    {
        var r = TaxCalculator.Compute(121.2m, Ghana2026, amountIncludesTax: true);
        r.Net.Should().Be(100m);
        r.TotalTax.Should().Be(21.2m);
        r.Gross.Should().Be(121.2m);
    }

    [Fact]
    public void No_active_components_means_no_tax()
    {
        var r = TaxCalculator.Compute(50m, new List<TaxComponentInfo>(), true);
        r.Gross.Should().Be(50m);
        r.Lines.Should().BeEmpty();
    }
}
