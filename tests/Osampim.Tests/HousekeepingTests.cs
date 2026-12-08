using FluentAssertions;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Services;

namespace Osampim.Tests;

public class HousekeepingTests
{
    [Fact]
    public void Task_moves_follow_clean_then_inspect()
    {
        HousekeepingMath.CanMove(HkTaskStatus.Pending, HkTaskStatus.InProgress).Should().BeTrue();
        HousekeepingMath.CanMove(HkTaskStatus.InProgress, HkTaskStatus.Cleaned).Should().BeTrue();
        HousekeepingMath.CanMove(HkTaskStatus.Cleaned, HkTaskStatus.Passed).Should().BeTrue();
        HousekeepingMath.CanMove(HkTaskStatus.Cleaned, HkTaskStatus.Pending).Should().BeTrue();   // failed inspection
        HousekeepingMath.CanMove(HkTaskStatus.Pending, HkTaskStatus.Passed).Should().BeFalse();   // cannot inspect what was not cleaned
        HousekeepingMath.CanMove(HkTaskStatus.Passed, HkTaskStatus.InProgress).Should().BeFalse();
        HousekeepingMath.RoomAfter(HkTaskStatus.Cleaned, HousekeepingStatus.Dirty).Should().Be(HousekeepingStatus.Clean);
        HousekeepingMath.RoomAfter(HkTaskStatus.Passed, HousekeepingStatus.Clean).Should().Be(HousekeepingStatus.Inspected);
        HousekeepingMath.RoomAfter(HkTaskStatus.Pending, HousekeepingStatus.Clean).Should().Be(HousekeepingStatus.Dirty);
        HousekeepingMath.RoomAfter(HkTaskStatus.Skipped, HousekeepingStatus.Dirty).Should().Be(HousekeepingStatus.Dirty);
    }

    [Fact]
    public void Auto_assign_balances_load_and_keeps_floors_together()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var jobs = new List<HousekeepingMath.Job>();
        for (var i = 0; i < 6; i++) jobs.Add(new(Guid.NewGuid(), 1, HousekeepingMath.Credits(HkTaskKind.Departure), false));
        for (var i = 0; i < 6; i++) jobs.Add(new(Guid.NewGuid(), 2, HousekeepingMath.Credits(HkTaskKind.Stayover), false));
        var plan = HousekeepingMath.AutoAssign(jobs, new[] { a, b });
        plan.Should().HaveCount(12);
        int Load(Guid s) => jobs.Where(j => plan[j.Id] == s).Sum(j => j.Credits);
        (Math.Abs(Load(a) - Load(b)) <= 3).Should().BeTrue();
        // Each attendant ends up working mostly one floor.
        (jobs.Where(j => j.Floor == 1).Select(j => plan[j.Id]).Distinct().Count() <= 2).Should().BeTrue();
        (jobs.Select(j => (j.Floor, plan[j.Id])).Distinct().Count() <= 3).Should().BeTrue();
    }

    [Fact]
    public void Auto_assign_counts_existing_load_and_handles_priority_first()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var urgent = new HousekeepingMath.Job(Guid.NewGuid(), 3, 3, true);
        var plan = HousekeepingMath.AutoAssign(new[] { new HousekeepingMath.Job(Guid.NewGuid(), 1, 2, false), urgent }, new[] { a, b }, new Dictionary<Guid, int> { [a] = 10 });
        plan[urgent.Id].Should().Be(b);
        HousekeepingMath.AutoAssign(new[] { urgent }, Array.Empty<Guid>()).Should().BeEmpty();
    }

    [Fact]
    public void Linen_balance_tracks_each_pile()
    {
        var b = HousekeepingMath.Linen(new (LinenMoveKind, LinenState?, int)[]
        {
            (LinenMoveKind.Purchase, null, 100), (LinenMoveKind.Issue, null, 40), (LinenMoveKind.Soiled, null, 30), (LinenMoveKind.Laundered, null, 20),
            (LinenMoveKind.Discard, LinenState.Laundry, 2), (LinenMoveKind.Discard, null, 1),
        });
        b.Should().Be(new HousekeepingMath.LinenBalance(79, 10, 8, 3));
        b.InCirculation.Should().Be(97);
        HousekeepingMath.Source(LinenMoveKind.Issue, null).Should().Be(LinenState.Store);
        HousekeepingMath.Source(LinenMoveKind.Purchase, null).Should().BeNull();
        HousekeepingMath.Available(b, LinenState.Floors).Should().Be(10);
    }

    [Fact]
    public void Laundry_total_adds_express_surcharge()
    {
        var (sub, ex, total) = HousekeepingMath.LaundryTotal(new[] { (3, 20m), (1, 35m) }, true, 50m);
        sub.Should().Be(95m); ex.Should().Be(47.5m); total.Should().Be(142.5m);
        HousekeepingMath.LaundryTotal(new[] { (2, 12.5m) }, false, 50m).Should().Be((25m, 0m, 25m));
        HousekeepingMath.CanMove(LaundryStatus.Received, LaundryStatus.Cancelled).Should().BeTrue();
        HousekeepingMath.CanMove(LaundryStatus.Delivered, LaundryStatus.Cancelled).Should().BeFalse();
        HousekeepingMath.CanMove(LaundryStatus.Ready, LaundryStatus.Delivered).Should().BeTrue();
    }
}
