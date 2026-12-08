using FluentAssertions;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Services;

namespace Osampim.Tests;

public class KitchenTests
{
    [Fact]
    public void Only_unsent_quantities_with_a_station_make_tickets()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid(); var d = Guid.NewGuid();
        var deltas = KitchenMath.Deltas(new[]
        {
            new KitchenMath.LineState(a, "Kitchen", 2, 0),   // new: 2 to cook
            new KitchenMath.LineState(b, "bar", 3, 1),       // 2 more beers
            new KitchenMath.LineState(c, "kitchen", 0, 1),   // voided after sending: cancel 1
            new KitchenMath.LineState(d, null, 5, 0),        // retail item, no station
        });
        deltas.Should().HaveCount(3);
        deltas.Single(x => x.LineId == a).Should().Be(new KitchenMath.Delta(a, "kitchen", 2));
        deltas.Single(x => x.LineId == b).Qty.Should().Be(2);
        deltas.Single(x => x.LineId == c).Qty.Should().Be(-1);
        KitchenMath.Deltas(new[] { new KitchenMath.LineState(a, "kitchen", 2, 2) }).Should().BeEmpty();
    }

    [Fact]
    public void Tickets_follow_the_kitchen_flow()
    {
        KitchenMath.CanMove(TicketStatus.New, TicketStatus.Preparing).Should().BeTrue();
        KitchenMath.CanMove(TicketStatus.Preparing, TicketStatus.Ready).Should().BeTrue();
        KitchenMath.CanMove(TicketStatus.Ready, TicketStatus.Preparing).Should().BeTrue();   // recall
        KitchenMath.CanMove(TicketStatus.Served, TicketStatus.New).Should().BeFalse();
        KitchenMath.CanMove(TicketStatus.Ready, TicketStatus.New).Should().BeFalse();
    }

    [Fact]
    public void Happy_hour_windows_by_day_time_and_category()
    {
        var beers = Guid.NewGuid(); var food = Guid.NewGuid();
        const int weekdays = 0b0111110; // Mon–Fri
        var cats = new[] { beers };
        var friday6pm = new DateTime(2026, 12, 11, 18, 0, 0);
        KitchenMath.HappyHourApplies(weekdays, new TimeOnly(17, 0), new TimeOnly(19, 0), cats, friday6pm, beers).Should().BeTrue();
        KitchenMath.HappyHourApplies(weekdays, new TimeOnly(17, 0), new TimeOnly(19, 0), cats, friday6pm, food).Should().BeFalse();
        KitchenMath.HappyHourApplies(weekdays, new TimeOnly(17, 0), new TimeOnly(19, 0), cats, friday6pm.AddHours(1), beers).Should().BeFalse(); // ends at 19:00
        KitchenMath.HappyHourApplies(weekdays, new TimeOnly(17, 0), new TimeOnly(19, 0), cats, friday6pm.AddDays(1), beers).Should().BeFalse(); // Saturday
        // Late show 22:00–02:00 on Fridays only: Saturday 01:00 still counts, Saturday 23:00 does not.
        const int friday = 1 << 5;
        KitchenMath.HappyHourApplies(friday, new TimeOnly(22, 0), new TimeOnly(2, 0), Array.Empty<Guid>(), new DateTime(2026, 12, 12, 1, 0, 0), food).Should().BeTrue();
        KitchenMath.HappyHourApplies(friday, new TimeOnly(22, 0), new TimeOnly(2, 0), Array.Empty<Guid>(), new DateTime(2026, 12, 12, 23, 0, 0), food).Should().BeFalse();
    }
}
