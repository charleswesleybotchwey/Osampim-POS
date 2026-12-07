using FluentAssertions;
using Osampim.Modules.Inventory.Services;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Dtos;
using Osampim.Modules.Sales.Services;

namespace Osampim.Tests;

public class RestaurantTests
{
    [Fact]
    public void Table_state_follows_bills_and_clearing()
    {
        TableMath.State(0, false, false).Should().Be(TableState.Free);
        TableMath.State(0, false, true).Should().Be(TableState.Dirty);
        TableMath.State(2, false, false).Should().Be(TableState.Occupied);
        TableMath.State(2, true, true).Should().Be(TableState.Bill);
    }

    [Fact]
    public void Deliveries_only_move_forward()
    {
        TableMath.CanAdvance(DeliveryStatus.Pending, DeliveryStatus.Dispatched).Should().BeTrue();
        TableMath.CanAdvance(DeliveryStatus.Dispatched, DeliveryStatus.Delivered).Should().BeTrue();
        TableMath.CanAdvance(DeliveryStatus.Delivered, DeliveryStatus.Pending).Should().BeFalse();
        TableMath.CanAdvance(DeliveryStatus.Dispatched, DeliveryStatus.Pending).Should().BeFalse();
    }

    [Fact]
    public void Split_moves_are_checked_against_the_bill()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var lines = new[] { (a, 3m), (b, 1m) };
        TableMath.PlanMoves(lines, new[] { (a, 2m, Guid.NewGuid()) }).IsSuccess.Should().BeTrue();
        TableMath.PlanMoves(lines, new[] { (a, 4m, Guid.NewGuid()) }).IsSuccess.Should().BeFalse();
        TableMath.PlanMoves(lines, new[] { (Guid.NewGuid(), 1m, Guid.NewGuid()) }).IsSuccess.Should().BeFalse();
        TableMath.PlanMoves(lines, new[] { (a, 1m, Guid.NewGuid()), (a, 1m, Guid.NewGuid()) }).IsSuccess.Should().BeFalse();
        TableMath.PlanMoves(lines, new[] { (b, 0m, Guid.NewGuid()) }).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void Portions_come_from_the_scarcest_ingredient_after_open_bills()
    {
        var jollof = Guid.NewGuid(); var beer = Guid.NewGuid();
        var rice = Guid.NewGuid(); var chicken = Guid.NewGuid(); var bottle = Guid.NewGuid();
        var stock = new Dictionary<Guid, decimal> { [rice] = 5m, [chicken] = 3m, [bottle] = 24m };
        // Jollof: 0.25 kg rice + 1 chicken portion; beer: 1 bottle.
        var unit = new[] { (jollof, rice, 0.25m), (jollof, chicken, 1m), (beer, bottle, 1m) };
        var none = Stock.Portions(stock, unit, Array.Empty<(Guid, decimal)>());
        none[jollof].Should().Be(3m);
        none[beer].Should().Be(24m);
        // One jollof and 4 beers already on open bills.
        var after = Stock.Portions(stock, unit, new[] { (rice, 0.25m), (chicken, 1m), (bottle, 4m) });
        after[jollof].Should().Be(2m);
        after[beer].Should().Be(20m);
        // Oversold stock never shows negative.
        Stock.Portions(stock, unit, new[] { (chicken, 10m) })[jollof].Should().Be(0m);
    }

    private static class Stock
    {
        public static IReadOnlyDictionary<Guid, decimal> Portions(Dictionary<Guid, decimal> s, (Guid, Guid, decimal)[] u, (Guid, decimal)[] r) =>
            StockAvailability.Portions(s, u.ToList(), r.ToList());
    }
}
