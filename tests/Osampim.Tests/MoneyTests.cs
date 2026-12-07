using FluentAssertions;
using Osampim.Shared.Domain;

namespace Osampim.Tests;

public class MoneyTests
{
    [Fact]
    public void Allocate_sums_exactly_to_total()
    {
        var total = Money.Of(100m);
        var parts = total.Allocate(3);
        parts.Sum(p => p.Amount).Should().Be(100m);
        parts[0].Amount.Should().Be(33.34m);
        parts[2].Amount.Should().Be(33.33m);
    }

    [Fact]
    public void Currency_mismatch_throws()
    {
        var a = Money.Of(1m, "GHS");
        var b = Money.Of(1m, "USD");
        var act = () => a + b;
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Rounded_uses_pesewas()
    {
        Money.Of(10.005m).Rounded().Amount.Should().Be(10.01m);
    }
}
