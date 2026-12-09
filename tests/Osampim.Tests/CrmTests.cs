using FluentAssertions;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Crm.Domain;
using Osampim.Modules.Crm.Services;
using Osampim.Modules.FrontDesk.Services;

namespace Osampim.Tests;

public class CrmTests
{
    [Fact]
    public void Points_are_whole_and_follow_the_rate_and_tier_multiplier()
    {
        CrmMath.PointsFor(249.90m, 1, 1).Should().Be(249);
        CrmMath.PointsFor(249.90m, 1, 1.5m).Should().Be(374);
        CrmMath.PointsFor(100m, 0.5m, 2).Should().Be(100);
        CrmMath.PointsFor(-50m, 1, 1).Should().Be(0);
        CrmMath.PointsFor(80m, 0, 1).Should().Be(0);
        CrmMath.ValueOf(1250, 0.02m).Should().Be(25m);
        CrmMath.PointsNeeded(25m, 0.02m).Should().Be(1250);
        CrmMath.PointsNeeded(25.01m, 0.02m).Should().Be(1251);           // rounded up to whole points
    }

    [Fact]
    public void A_refund_takes_back_its_share_of_the_points_never_more()
    {
        CrmMath.PointsToReverse(300, 300m, 100m).Should().Be(100);
        CrmMath.PointsToReverse(300, 300m, 450m).Should().Be(300);
        CrmMath.PointsToReverse(0, 300m, 100m).Should().Be(0);
        CrmMath.PointsToReverse(99, 300m, 100m).Should().Be(33);
    }

    [Fact]
    public void The_tier_is_the_highest_one_the_last_years_spend_reaches()
    {
        var silver = new Tier { Name = "Silver", Rank = 1, MinSpend = 0 };
        var gold = new Tier { Name = "Gold", Rank = 2, MinSpend = 5000 };
        var platinum = new Tier { Name = "Platinum", Rank = 3, MinSpend = 20000, IsVip = true };
        var retired = new Tier { Name = "Old", Rank = 4, MinSpend = 1000, IsActive = false };
        var tiers = new[] { silver, gold, platinum, retired };
        CrmMath.PickTier(0, tiers).Should().Be(silver);
        CrmMath.PickTier(4999.99m, tiers).Should().Be(silver);
        CrmMath.PickTier(5000, tiers).Should().Be(gold);
        CrmMath.PickTier(25000, tiers).Should().Be(platinum);
        CrmMath.NextTier(gold, 6000, tiers).Should().Be(platinum);
        (CrmMath.NextTier(platinum, 25000, tiers) is null).Should().BeTrue();
    }

    [Fact]
    public void Redemptions_use_the_lots_that_expire_first()
    {
        var a = new PointsEntry { Remaining = 100, ExpiresOn = new DateOnly(2027, 6, 1), At = DateTimeOffset.Parse("2026-06-01T10:00:00Z") };
        var b = new PointsEntry { Remaining = 50, ExpiresOn = new DateOnly(2027, 1, 1), At = DateTimeOffset.Parse("2026-01-01T10:00:00Z") };
        var c = new PointsEntry { Remaining = 70, ExpiresOn = null, At = DateTimeOffset.Parse("2026-02-01T10:00:00Z") };
        var (takes, shortBy) = CrmMath.Consume(new[] { a, b, c }, 120);
        takes.Select(t => (t.Lot, t.Take)).Should().Equal((b, 50m), (a, 70m));
        shortBy.Should().Be(0);
        CrmMath.Consume(new[] { b }, 80).Short.Should().Be(30);
    }

    [Fact]
    public void Coupons_check_dates_limits_members_and_minimum_spend()
    {
        var today = new DateOnly(2026, 12, 9);
        var c = new Coupon { Code = "XMAS10", DiscountType = DiscountKind.Percent, DiscountValue = 10, MinSpend = 100, MaxDiscount = 50, IsActive = true,
            ValidFrom = new DateOnly(2026, 12, 1), ValidTo = new DateOnly(2026, 12, 31), UsageLimit = 2, PerGuestLimit = 1 };
        CrmMath.CouponProblem(c, today, 200, 0, 0, true, false).Should().BeNull();
        CrmMath.CouponProblem(c, new DateOnly(2027, 1, 1), 200, 0, 0, true, false).Should().Contain("expired");
        CrmMath.CouponProblem(c, new DateOnly(2026, 11, 30), 200, 0, 0, true, false).Should().Contain("starts");
        CrmMath.CouponProblem(c, today, 99, 0, 0, true, false).Should().Contain("at least");
        CrmMath.CouponProblem(c, today, 200, 2, 0, true, false).Should().Contain("used up");
        CrmMath.CouponProblem(c, today, 200, 1, 1, true, false).Should().Contain("already used");
        CrmMath.CouponProblem(c, today, 200, 0, 0, false, false).Should().Contain("add the guest");
        c.MembersOnly = true;
        CrmMath.CouponProblem(c, today, 200, 0, 0, true, false).Should().Contain("loyalty members");
        CrmMath.CouponDiscount(DiscountKind.Percent, 10, 200, 50).Should().Be(20);
        CrmMath.CouponDiscount(DiscountKind.Percent, 10, 900, 50).Should().Be(50);
        CrmMath.CouponDiscount(DiscountKind.Amount, 30, 20, null).Should().Be(20);
        CrmMath.CouponLabel(DiscountKind.Percent, 10, 50).Should().Be("10% off (up to GH₵50.00)");
    }

    [Fact]
    public void Birthdays_on_29_February_are_kept_on_28_February_in_other_years()
    {
        var leap = new DateOnly(1992, 2, 29);
        CrmMath.OccurrenceIn(leap, 2027).Should().Be(new DateOnly(2027, 2, 28));
        CrmMath.OccurrenceIn(leap, 2028).Should().Be(new DateOnly(2028, 2, 29));
        CrmMath.DaysUntil(new DateOnly(1990, 12, 9), new DateOnly(2026, 12, 9)).Should().Be(0);
        CrmMath.DaysUntil(new DateOnly(1990, 12, 8), new DateOnly(2026, 12, 9)).Should().Be(364);
        CrmMath.DaysUntil(new DateOnly(1990, 1, 2), new DateOnly(2026, 12, 30)).Should().Be(3);
    }

    [Fact]
    public void Messages_need_consent_for_the_channel_and_an_address()
    {
        var p = new CustomerProfile { ConsentSms = true, ConsentEmail = false };
        CrmMath.Reach(MessageChannel.Sms, p, "024 411 1222", null).Should().Be(("233244111222", (string?)null));
        CrmMath.Reach(MessageChannel.Email, p, null, "ama@example.com").Reason.Should().Be("no consent");
        CrmMath.Reach(MessageChannel.Sms, new CustomerProfile { ConsentSms = true }, null, null).Reason.Should().Be("no address");
        CrmMath.Reach(MessageChannel.WhatsApp, null, "0244111222", null).Reason.Should().Be("no consent");
        p.DoNotContact = true;
        CrmMath.Reach(MessageChannel.Sms, p, "0244111222", null).Reason.Should().Be("unsubscribed");
        CrmMath.InternationalPhone("+233 20 123 4567").Should().Be("233201234567");
    }

    [Fact]
    public void Templates_fill_the_guests_details()
    {
        var values = new Dictionary<string, string> { ["first_name"] = CrmMath.FirstName("Mrs. Akosua Mensah"), ["points"] = "1,250", ["hotel"] = "Osampim Lodge" };
        CrmMath.Render("Akwaaba {first_name}! You have {points} points at {hotel}. {unknown}", values)
            .Should().Be("Akwaaba Akosua! You have 1,250 points at Osampim Lodge. {unknown}");
        CrmMath.FirstName("Kofi").Should().Be("Kofi");
        CrmMath.JsonEscape("Say \"hi\"\nnow").Should().Be("Say \\\"hi\\\"\\nnow");
    }

    [Fact]
    public void Audiences_filter_by_tier_membership_visits_spend_and_birthday_month()
    {
        var gold = Guid.NewGuid();
        var today = new DateOnly(2026, 12, 9);
        var p = new CustomerProfile { TierId = gold, MembershipNumber = "MBR-000001", LastVisitAt = DateTimeOffset.Parse("2026-11-20T12:00:00Z"), Birthday = new DateOnly(1990, 12, 25), Preferences = "Vegetarian,High floor" };
        CrmMath.Matches(new AudienceFilter(), p, 0, today).Should().BeTrue();
        CrmMath.Matches(new AudienceFilter(TierId: gold, MembersOnly: true), p, 0, today).Should().BeTrue();
        CrmMath.Matches(new AudienceFilter(TierId: Guid.NewGuid()), p, 0, today).Should().BeFalse();
        CrmMath.Matches(new AudienceFilter(LastVisitWithinDays: 30), p, 0, today).Should().BeTrue();
        CrmMath.Matches(new AudienceFilter(NoVisitForDays: 90), p, 0, today).Should().BeFalse();
        CrmMath.Matches(new AudienceFilter(MinSpend: 1000), p, 999, today).Should().BeFalse();
        CrmMath.Matches(new AudienceFilter(BirthdayMonth: 12, Preference: "vegetarian"), p, 0, today).Should().BeTrue();
    }

    [Fact]
    public void Voucher_codes_are_readable_and_typed_codes_are_recognised()
    {
        var code = CrmMath.VoucherCode();
        code.Should().MatchRegex("^GV-[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}$");
        VoucherService.VoucherKey("gv7k3m 9qx2").Should().Be("GV-7K3M-9QX2");
        VoucherService.VoucherKey(" gv-7k3m-9qx2 ").Should().Be("GV-7K3M-9QX2");
        CrmMath.Mask("0244111222", false).Should().Be("*******222");
        CrmMath.Mask("ama@example.com", true).Should().Be("a**@example.com");
        GuestDirectory.NormalisePhone("+233 24 411 1222").Should().Be("0244111222");
    }
}
