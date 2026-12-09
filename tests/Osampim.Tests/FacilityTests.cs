using FluentAssertions;
using Osampim.Modules.Memberships.Domain;
using Osampim.Modules.Memberships.Services;

namespace Osampim.Tests;

/// <summary>Sprint 5.5 — which plans cover which facilities, where facility staff may work, and when a day pass lets its holder in.</summary>
public class FacilityTests
{
    private static readonly DateOnly Today = new(2026, 12, 21);

    [Fact]
    public void A_plan_with_no_facilities_covers_them_all_and_a_gym_only_plan_covers_the_gym()
    {
        var gym = Guid.NewGuid(); var pool = Guid.NewGuid();
        MembershipMath.Covers(new List<string>(), pool).Should().BeTrue();
        var gymOnly = new List<string> { gym.ToString() };
        MembershipMath.Covers(gymOnly, gym).Should().BeTrue();
        MembershipMath.Covers(gymOnly, pool).Should().BeFalse();
    }

    [Fact]
    public void Staff_put_at_a_facility_work_only_there()
    {
        var gym = new Facility { Name = "Gym" }; var pool = new Facility { Name = "Pool" };
        var all = new List<Facility> { gym, pool };
        var (open, restricted) = MembershipMath.FacilitiesFor(all, new List<Guid>());
        open.Count.Should().Be(2); restricted.Should().BeFalse();
        (open, restricted) = MembershipMath.FacilitiesFor(all, new List<Guid> { pool.Id });
        open.Count.Should().Be(1); open[0].Name.Should().Be("Pool"); restricted.Should().BeTrue();
    }

    [Fact]
    public void A_day_pass_is_for_one_facility_on_one_day_once()
    {
        var gym = Guid.NewGuid(); var pool = Guid.NewGuid();
        var p = new DayPass { FacilityId = gym, ValidOn = Today };
        MembershipMath.PassProblem(p, gym, "Gym", Today).Should().BeNull();
        MembershipMath.PassProblem(p, pool, "Gym", Today)!.Should().Contain("for the Gym");
        MembershipMath.PassProblem(p, gym, "Gym", Today.AddDays(1))!.Should().Contain("21 Dec 2026");
        p.UsedAt = DateTimeOffset.UtcNow;
        MembershipMath.PassProblem(p, gym, "Gym", Today)!.Should().Contain("already been used");
        p.UsedAt = null; p.VoidedAt = DateTimeOffset.UtcNow;
        MembershipMath.PassProblem(p, gym, "Gym", Today)!.Should().Contain("cancelled");
    }
}
