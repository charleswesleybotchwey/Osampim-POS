using FluentAssertions;
using Osampim.Modules.FrontDesk.Services;

namespace Osampim.Tests;

public class StayMathTests
{
    private static readonly Guid Std = Guid.NewGuid();
    private static readonly Guid Dlx = Guid.NewGuid();
    private static readonly HashSet<DayOfWeek> Weekend = StayMath.ParseWeekend("Fri,Sat");
    private static readonly StayMath.Price Price = new(950m, 1100m, 250m, 150m);

    [Fact]
    public void Weekday_weekend_and_supplements()
    {
        var thu = new DateOnly(2026, 12, 10); var fri = new DateOnly(2026, 12, 11);
        StayMath.NightRate(thu, Std, Price, Array.Empty<StayMath.Season>(), Weekend, 2, 0, 2).Should().Be(950m);
        StayMath.NightRate(fri, Std, Price, Array.Empty<StayMath.Season>(), Weekend, 2, 0, 2).Should().Be(1100m);
        // 3 adults: one extra adult. 1 adult + 2 children: one child takes the free place, one pays.
        StayMath.NightRate(thu, Std, Price, Array.Empty<StayMath.Season>(), Weekend, 3, 0, 2).Should().Be(1200m);
        StayMath.NightRate(thu, Std, Price, Array.Empty<StayMath.Season>(), Weekend, 1, 2, 2).Should().Be(1100m);
    }

    [Fact]
    public void Room_type_season_beats_plan_wide_season_and_fixed_rate_replaces_base()
    {
        var day = new DateOnly(2026, 12, 24);
        var seasons = new[]
        {
            new StayMath.Season(new DateOnly(2026, 12, 20), new DateOnly(2027, 1, 3), null, 20m, null),
            new StayMath.Season(new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 26), Dlx, 0m, 2000m),
        };
        StayMath.NightRate(day, Std, Price, seasons, Weekend, 2, 0, 2).Should().Be(1140m);   // 950 + 20 %
        StayMath.NightRate(day, Dlx, Price, seasons, Weekend, 2, 0, 2).Should().Be(2000m);
        StayMath.NightRate(new DateOnly(2027, 1, 4), Std, Price, seasons, Weekend, 2, 0, 2).Should().Be(950m);
    }

    [Fact]
    public void Cancellation_fee_only_after_the_free_window()
    {
        var checkIn = new DateTimeOffset(2026, 12, 20, 14, 0, 0, TimeSpan.Zero);
        StayMath.CancellationFee(checkIn.AddHours(-49), checkIn, 48, 100m, 950m).Should().Be(0m);
        StayMath.CancellationFee(checkIn.AddHours(-47), checkIn, 48, 50m, 950m).Should().Be(475m);
        StayMath.NoShowFee(new[] { 950m, 1100m, 1100m }, 2).Should().Be(2050m);
    }

    [Fact]
    public void Availability_counts_rooms_blocks_and_bookings()
    {
        var r1 = Guid.NewGuid(); var r2 = Guid.NewGuid(); var r3 = Guid.NewGuid();
        var rooms = new List<(Guid, Guid)> { (r1, Std), (r2, Std), (r3, Std) };
        var blocks = new[] { new StayMath.Block(r3, new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 12)) };
        var bookings = new[] { new StayMath.Booking(Std, null, new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 11)) };
        StayMath.Available(new DateOnly(2026, 12, 9), Std, rooms, blocks, bookings).Should().Be(2);
        StayMath.Available(new DateOnly(2026, 12, 10), Std, rooms, blocks, bookings).Should().Be(1);
        StayMath.Available(new DateOnly(2026, 12, 11), Std, rooms, blocks, bookings).Should().Be(2);
        StayMath.Available(new DateOnly(2026, 12, 12), Std, rooms, blocks, bookings).Should().Be(3);
        StayMath.ParseWeekend("Sat, Sun").Should().HaveCount(2);
    }
}
