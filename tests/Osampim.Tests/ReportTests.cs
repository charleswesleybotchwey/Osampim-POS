using FluentAssertions;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Handlers;
using Osampim.Modules.Sales.Services;
using Osampim.Shared.Reporting;

namespace Osampim.Tests;

public class ReportMathTests
{
    [Fact]
    public void Inclusive_bill_with_order_discount_splits_back_to_the_bill_net()
    {
        // Two lines 100 + 50 (VAT-inclusive), 10% order discount → 135 after discount; tax backed out on the taxable 135.
        var o = new ReportMath.OrderFigures(Subtotal: 150m, OrderDiscount: 15m, TaxTotal: 23.85m, PricesIncludeTax: true);
        var lines = new[] { new ReportMath.LineFigures(100m, 0m, false), new ReportMath.LineFigures(50m, 0m, false) };
        var r = ReportMath.Allocate(o, lines);
        r.Sum(x => x.Net).Should().Be(ReportMath.OrderNet(o)).And.Be(111.15m);
        r.Sum(x => x.Tax).Should().Be(23.85m);
        r.Sum(x => x.Discount).Should().Be(15m);
        r[0].Net.Should().Be(74.10m);
        r[0].Gross.Should().Be(100m);
    }

    [Fact]
    public void Tax_exempt_line_carries_no_tax_and_exclusive_tax_is_not_in_net()
    {
        var o = new ReportMath.OrderFigures(Subtotal: 120m, OrderDiscount: 0m, TaxTotal: 20.2m, PricesIncludeTax: false);
        var lines = new[] { new ReportMath.LineFigures(100m, 0m, false), new ReportMath.LineFigures(20m, 5m, true) };
        var r = ReportMath.Allocate(o, lines);
        r[1].Tax.Should().Be(0m);
        r[1].Net.Should().Be(20m);
        r[1].Gross.Should().Be(25m);
        r[1].Discount.Should().Be(5m);
        r[0].Tax.Should().Be(20.2m);
        r.Sum(x => x.Net).Should().Be(120m);
    }

    [Fact]
    public void Rounding_residue_lands_on_the_largest_line()
    {
        var o = new ReportMath.OrderFigures(10m, 1m, 0m, true);
        var lines = new[] { new ReportMath.LineFigures(3.33m, 0, true), new ReportMath.LineFigures(3.33m, 0, true), new ReportMath.LineFigures(3.34m, 0, true) };
        ReportMath.Allocate(o, lines).Sum(x => x.Net).Should().Be(9m);
    }
}

public class ReportPeriodTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Defaults_to_today_and_ends_at_next_midnight()
    {
        var (p, error) = ReportPeriod.Resolve(null, null, Now, Utc);
        error.Should().BeNull();
        p!.From.Should().Be(new DateOnly(2026, 12, 7));
        p.StartUtc.Should().Be(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero));
        p.EndUtc.Should().Be(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero));
        p.Contains(new DateTimeOffset(2026, 12, 7, 23, 59, 59, TimeSpan.Zero)).Should().BeTrue();
        p.Contains(p.EndUtc).Should().BeFalse();
    }

    [Fact]
    public void Reversed_or_too_long_periods_are_refused()
    {
        ReportPeriod.Resolve(new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 1), Now, Utc).Error.Should().NotBeNull();
        ReportPeriod.Resolve(new DateOnly(2024, 1, 1), new DateOnly(2026, 1, 1), Now, Utc).Error.Should().NotBeNull();
    }
}

public class SaleCostSplitTests
{
    [Fact]
    public void Shared_ingredient_cost_is_split_by_each_products_need()
    {
        var cocktail = Guid.NewGuid(); var shot = Guid.NewGuid(); var rum = Guid.NewGuid(); var lime = Guid.NewGuid(); var cola = Guid.NewGuid();
        var recipes = new List<RecipeLine>
        {
            new() { ProductId = cocktail, ItemId = rum, Qty = 0.05m },
            new() { ProductId = cocktail, ItemId = lime, Qty = 1m, YieldPct = 50m },
            new() { ProductId = shot, ItemId = rum, Qty = 0.03m },
        };
        var lines = new List<(Guid, decimal, bool, IReadOnlyList<Guid>)> { (cocktail, 2m, false, Array.Empty<Guid>()), (shot, 1m, false, Array.Empty<Guid>()), (cola, 3m, true, Array.Empty<Guid>()) };
        var needs = SaleStockHandler.Requirements(lines, recipes, new List<(Guid, Guid)> { (Guid.NewGuid(), cola) });

        needs.Where(n => n.ItemId == rum).Sum(n => n.ItemQty).Should().Be(0.13m);
        needs.Single(n => n.ItemId == lime).ItemQty.Should().Be(4m); // 2 × 1 ÷ 50 %

        var costs = SaleStockHandler.SplitCosts(needs, new Dictionary<Guid, decimal> { [rum] = 200m, [lime] = 0.5m });
        var c = costs.Single(x => x.ProductId == cocktail);
        c.Qty.Should().Be(2m);
        c.Cost.Should().Be(22m);  // 0.10 l × 200 + 4 limes × 0.50
        costs.Single(x => x.ProductId == shot).Cost.Should().Be(6m);
        costs.Single(x => x.ProductId == cola).Qty.Should().Be(3m);
    }
}
