using FluentAssertions;
using Osampim.Modules.FrontDesk.Services;

namespace Osampim.Tests;

public class FrontOfficeTests
{
    private static DateOnly D(int day) => new(2026, 12, day);

    [Fact]
    public void Statistics_for_a_night()
    {
        // 18 rooms (one out of order of 19), 12 sold, GH₵ 9,000 room revenue.
        var (occ, adr, revpar) = AuditMath.Stats(18, 12, 9000m);
        occ.Should().Be(66.7m);
        adr.Should().Be(750m);
        revpar.Should().Be(500m);
        AuditMath.Stats(0, 0, 0m).Should().Be((0m, 0m, 0m));
    }

    [Fact]
    public void Only_unposted_nights_before_the_cut_off_are_due()
    {
        var nights = new[] { D(7), D(8), D(9), D(10) };
        // Night audit for the 8th (cut-off 9th) after the 7th was posted at a late check-in.
        AuditMath.DueNights(nights, new DateOnly?[] { D(7) }, D(9)).Should().Equal(D(8));
        // Running it again posts nothing (idempotent).
        AuditMath.DueNights(nights, new DateOnly?[] { D(7), D(8) }, D(9)).Should().BeEmpty();
        // Check-out on the 10th catches up the 9th.
        AuditMath.DueNights(nights, new DateOnly?[] { D(7), D(8), null }, D(10)).Should().Equal(D(9));
    }

    [Fact]
    public void Overstay_rolls_on_at_the_last_rate()
    {
        var extra = AuditMath.Overstay(D(9), D(11), 650m);
        extra.Should().HaveCount(2);
        extra[0].Should().Be((D(9), 650m));
        extra[1].Should().Be((D(10), 650m));
        AuditMath.Overstay(D(9), D(9), 650m).Should().BeEmpty();
    }

    [Fact]
    public void Invoice_overdue_days()
    {
        AuditMath.DaysOverdue(D(1), D(7), 100m).Should().Be(6);
        AuditMath.DaysOverdue(D(7), D(7), 100m).Should().Be(0);
        AuditMath.DaysOverdue(D(1), D(7), 0m).Should().Be(0);
    }
}
