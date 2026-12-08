using FluentAssertions;
using Osampim.Modules.Accounting.Services;

namespace Osampim.Tests;

public class StatementsTests
{
    [Fact]
    public void Cash_is_classified_by_where_it_came_from()
    {
        StatementsMath.Classify("Sales", false, false).Should().Be((StatementsMath.FlowSection.Operating, "Receipts from outlet sales (net of refunds)"));
        StatementsMath.Classify("AssetAcquisition", false, true).Section.Should().Be(StatementsMath.FlowSection.Investing);
        StatementsMath.Classify("AssetDisposal", false, true).Section.Should().Be(StatementsMath.FlowSection.Investing);
        StatementsMath.Classify("Manual", true, false).Section.Should().Be(StatementsMath.FlowSection.Financing);
        StatementsMath.Classify("Manual", false, true).Section.Should().Be(StatementsMath.FlowSection.Investing);
        StatementsMath.Classify("Manual", false, false).Section.Should().Be(StatementsMath.FlowSection.Operating);
        StatementsMath.Classify("PayrollPayment", false, false).Label.Should().Be("Payments to and on behalf of staff");
    }

    [Fact]
    public void Lines_go_to_their_own_then_the_outlet_then_the_source_cost_centre()
    {
        Guid rooms = Guid.NewGuid(), bar = Guid.NewGuid(), own = Guid.NewGuid(), outlet = Guid.NewGuid();
        var byOutlet = new Dictionary<Guid, Guid> { [outlet] = bar };
        var bySource = new Dictionary<string, Guid> { ["FrontOffice"] = rooms, ["Sales"] = rooms };
        StatementsMath.Attribute(own, outlet, "Sales", byOutlet, bySource).Should().Be(own);
        StatementsMath.Attribute(null, outlet, "Sales", byOutlet, bySource).Should().Be(bar);
        StatementsMath.Attribute(null, null, "FrontOffice", byOutlet, bySource).Should().Be(rooms);
        (StatementsMath.Attribute(null, Guid.NewGuid(), "Manual", byOutlet, bySource) is null).Should().BeTrue();
    }

    [Fact]
    public void Comparison_periods()
    {
        StatementsMath.Compare(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), "previous").Should().Be((new DateOnly(2026, 10, 2), new DateOnly(2026, 10, 31)));
        StatementsMath.Compare(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), "year").Should().Be((new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)));
        (StatementsMath.Compare(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), null) is null).Should().BeTrue();
    }

    [Fact]
    public void Budgets_are_prorated_for_part_months()
    {
        var b = new[] { (2026, 11, 3000m), (2026, 12, 3100m) };
        StatementsMath.BudgetFor(b, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)).Should().Be(3000m);
        StatementsMath.BudgetFor(b, new DateOnly(2026, 11, 16), new DateOnly(2026, 12, 31)).Should().Be(4600m);
        StatementsMath.BudgetFor(b, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10)).Should().Be(1000m);
    }

    [Fact]
    public void Year_end_moves_income_and_expenses_to_retained_earnings()
    {
        Guid sales = Guid.NewGuid(), wages = Guid.NewGuid(), cogs = Guid.NewGuid(), re = Guid.NewGuid();
        var (lines, net) = StatementsMath.Closing(new[] { (sales, 0m, 100000m), (sales, 2000m, 0m), (wages, 40000m, 0m), (cogs, 30000m, 0m) }, re);
        net.Should().Be(28000);
        lines.Single(l => l.AccountId == sales).Debit.Should().Be(98000);
        lines.Single(l => l.AccountId == wages).Credit.Should().Be(40000);
        lines.Single(l => l.AccountId == re).Credit.Should().Be(28000);
        lines.Sum(l => l.Debit).Should().Be(lines.Sum(l => l.Credit));
        var (loss, n2) = StatementsMath.Closing(new[] { (sales, 0m, 10m), (wages, 25m, 0m) }, re);
        n2.Should().Be(-15); loss.Single(l => l.AccountId == re).Debit.Should().Be(15);
    }
}
