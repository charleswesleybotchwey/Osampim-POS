using System.Net;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Osampim.Modules.Accounting.Services;
using Osampim.Modules.Platform.Services;

namespace Osampim.Tests;

/// <summary>Sprint 5.1 — licences, the public API's keys and webhook signatures, white-label logos, inter-branch stock.</summary>
public class PlatformTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);
    private static (string Priv, string Pub) Keys()
    {
        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (k.ExportPkcs8PrivateKeyPem(), k.ExportSubjectPublicKeyInfoPem());
    }
    private static Licence Lic(DateOnly expires, params string[] features) =>
        new("L-1", "Hotel Ltd", "hotel", Today.AddDays(-10), expires, 14, new LicenceLimits(2, 20, 5), features);

    [Fact]
    public void A_signed_licence_reads_back_and_any_change_is_refused()
    {
        var (priv, pub) = Keys();
        var text = LicenceMath.Sign(Lic(Today.AddDays(300), "frontdesk", "accounting"), priv);
        text.StartsWith("OSL1.").Should().BeTrue();
        var (l, err) = LicenceMath.Parse(text, pub);
        err.Should().BeNull();
        l!.Customer.Should().Be("Hotel Ltd");
        l.Limits.Branches.Should().Be(2);
        (l.Features.Count == 2).Should().BeTrue();

        var parts = text.Split('.');
        var json = Encoding.UTF8.GetString(LicenceMath.UnB64(parts[1])).Replace("\"branches\":2", "\"branches\":99");
        var forged = $"OSL1.{LicenceMath.B64(Encoding.UTF8.GetBytes(json))}.{parts[2]}";
        LicenceMath.Parse(forged, pub).Licence.Should().BeNull();
        LicenceMath.Parse(text, Keys().Pub).Licence.Should().BeNull();       // signed by someone else
        LicenceMath.Parse("rubbish", pub).Licence.Should().BeNull();
        (LicenceMath.Parse(" " + text + "\n", pub).Licence is not null).Should().BeTrue(); // pasted with spaces
    }

    [Fact]
    public void The_built_in_vendor_key_is_a_real_public_key()
    {
        LicenceMath.Parse(LicenceMath.Sign(Lic(Today), Keys().Priv)).Licence.Should().BeNull();
        LicenceMath.VendorPublicKey.Contains("BEGIN PUBLIC KEY").Should().BeTrue();
    }

    [Fact]
    public void Trial_then_starter_without_a_licence()
    {
        var trial = LicenceMath.Evaluate(null, Today.AddDays(-5), Today);
        trial.Status.Should().Be(LicenceStatus.Trial);
        trial.DaysLeft.Should().Be(25);
        trial.Features.Contains("memberships").Should().BeTrue();
        var ended = LicenceMath.Evaluate(null, Today.AddDays(-30), Today);
        ended.Status.Should().Be(LicenceStatus.TrialEnded);
        ended.Features.Contains("frontdesk").Should().BeFalse();
        ended.Limits.Branches.Should().Be(1);
    }

    [Fact]
    public void Active_then_grace_then_expired()
    {
        var l = Lic(Today, "frontdesk");
        LicenceMath.Evaluate(l, Today.AddDays(-100), Today).Status.Should().Be(LicenceStatus.Active);
        var grace = LicenceMath.Evaluate(l, Today.AddDays(-100), Today.AddDays(3));
        grace.Status.Should().Be(LicenceStatus.Grace);
        grace.DaysLeft.Should().Be(11);
        grace.Features.Contains("frontdesk").Should().BeTrue();
        var gone = LicenceMath.Evaluate(l, Today.AddDays(-100), Today.AddDays(15));
        gone.Status.Should().Be(LicenceStatus.Expired);
        gone.Features.Contains("frontdesk").Should().BeFalse();
    }

    [Fact]
    public void Limits_stop_only_the_next_one_and_zero_means_no_limit()
    {
        var s = LicenceMath.Evaluate(Lic(Today.AddDays(30)), Today, Today);
        LicenceMath.CanAdd(s, "branches", 1).Should().BeNull();
        LicenceMath.CanAdd(s, "branches", 2).Should().NotBeNull();
        LicenceMath.CanAdd(s, "terminals", 4).Should().BeNull();
        var unlimited = s with { Limits = new LicenceLimits(0, 0, 0) };
        LicenceMath.CanAdd(unlimited, "users", 10_000).Should().BeNull();
    }

    [Fact]
    public void Features_gate_writes_but_never_selling_reads_or_guests_leaving()
    {
        LicenceMath.FeatureFor("/api/frontdesk/reservations", "POST").Should().Be("frontdesk");
        LicenceMath.FeatureFor("/api/frontdesk/reservations", "GET").Should().BeNull();
        LicenceMath.FeatureFor("/api/frontdesk/stays/1/check-out", "POST").Should().BeNull();
        LicenceMath.FeatureFor("/api/frontdesk/folios/1/payments", "POST").Should().BeNull();
        LicenceMath.FeatureFor("/api/sales/orders", "POST").Should().BeNull();
        LicenceMath.FeatureFor("/api/inventory/transfers", "POST").Should().BeNull();
        LicenceMath.FeatureFor("/api/v1/me", "GET").Should().Be("publicApi");
        LicenceMath.FeatureFor("/api/cloud/overview", "GET").Should().Be("cloudHub");
        LicenceMath.FeatureFor("/api/cloud/link", "PUT").Should().BeNull();
        LicenceMath.FeatureFor("/api/hrx/thing", "POST").Should().BeNull();
        LicenceMath.FeatureFor("/api/memberships/plans", "POST").Should().Be("memberships");
    }

    [Fact]
    public void Turning_the_clock_back_does_not_extend_a_licence()
    {
        LicenceMath.EffectiveToday(Today, Today.AddDays(20).DayNumber).Should().Be(Today.AddDays(20));
        LicenceMath.EffectiveToday(Today, Today.AddDays(-3).DayNumber).Should().Be(Today);
        LicenceMath.EffectiveToday(Today, 0).Should().Be(Today);
        var l = Lic(Today.AddDays(10), "frontdesk");
        LicenceMath.Evaluate(l, Today, LicenceMath.EffectiveToday(Today, Today.AddDays(40).DayNumber)).Status.Should().Be(LicenceStatus.Expired);
    }

    [Fact]
    public void Plans_add_up()
    {
        LicenceMath.Plan("starter")!.Value.Features.Length.Should().Be(0);
        LicenceMath.Plan("enterprise")!.Value.Features.Length.Should().Be(LicenceMath.AllFeatures.Length);
        LicenceMath.Plan("group")!.Value.Features.Contains("publicApi").Should().BeTrue();
        LicenceMath.Plan("nonsense").Should().BeNull();
    }

    [Fact]
    public void Api_keys_are_long_random_and_only_their_hash_is_kept()
    {
        var k = ApiMath.NewKey();
        ApiMath.LooksLikeKey(k).Should().BeTrue();
        ApiMath.LooksLikeKey("osp_short").Should().BeFalse();
        (ApiMath.NewKey() == k).Should().BeFalse();
        ApiMath.Hash(k).Length.Should().Be(64);
        ApiMath.Prefix(k).Length.Should().Be(16);
        ApiMath.NewSecret().StartsWith("whsec_").Should().BeTrue();
    }

    [Fact]
    public void Webhook_signatures_can_be_checked_by_the_receiver()
    {
        const string body = "{\"event\":\"ping\"}";
        var sig = ApiMath.Signature("whsec_test", 1_765_000_000, body);
        var expected = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes("whsec_test"), Encoding.UTF8.GetBytes("1765000000." + body))).ToLowerInvariant();
        sig.Should().Be("t=1765000000,v1=" + expected);
        (ApiMath.Signature("other", 1_765_000_000, body) == sig).Should().BeFalse();
    }

    [Fact]
    public void Failed_deliveries_back_off_then_stop()
    {
        ApiMath.Backoff(1).Should().Be(TimeSpan.FromMinutes(1));
        ApiMath.Backoff(5).Should().Be(TimeSpan.FromHours(6));
        ApiMath.Backoff(6).Should().BeNull();
    }

    [Fact]
    public void Webhooks_go_only_to_public_https_addresses()
    {
        ApiMath.CheckUrl("https://hooks.example.com/x", false).Should().BeNull();
        ApiMath.CheckUrl("http://hooks.example.com/x", false).Should().NotBeNull();
        ApiMath.CheckUrl("https://localhost/x", false).Should().NotBeNull();
        ApiMath.CheckUrl("https://192.168.1.10/x", false).Should().NotBeNull();
        ApiMath.CheckUrl("https://10.0.0.1/x", false).Should().NotBeNull();
        ApiMath.CheckUrl("https://user:pw@example.com/", false).Should().NotBeNull();
        ApiMath.CheckUrl("http://127.0.0.1:9000/hook", true).Should().BeNull();
        ApiMath.IsPrivate(IPAddress.Parse("172.20.1.1")).Should().BeTrue();
        ApiMath.IsPrivate(IPAddress.Parse("172.32.1.1")).Should().BeFalse();
        ApiMath.IsPrivate(IPAddress.Parse("::1")).Should().BeTrue();
        ApiMath.IsPrivate(IPAddress.Parse("8.8.8.8")).Should().BeFalse();
    }

    [Fact]
    public void Logos_must_be_real_pictures()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0 };
        BrandingService.ReadLogo("data:image/png;base64," + Convert.ToBase64String(png)).Type.Should().Be("image/png");
        BrandingService.ReadLogo("data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes("<svg onload=alert(1)>"))).Error.Should().NotBeNull();
        BrandingService.ReadLogo("data:image/png;base64,!!!").Error.Should().NotBeNull();
        BrandingService.ReadLogo("data:image/png;base64," + Convert.ToBase64String(new byte[300 * 1024])).Error.Should().NotBeNull();
    }

    [Fact]
    public void Stock_moved_between_branches_passes_through_transit()
    {
        AccountingMath.StockCounterKey("BranchOut").Should().Be("stock_in_transit");
        AccountingMath.StockCounterKey("BranchIn").Should().Be("stock_in_transit");
    }
}

/// <summary>Sprint 5.1 — guest memberships.</summary>
public class MembershipTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);
    private static readonly Osampim.Modules.Memberships.Domain.MemberStatus Active = Osampim.Modules.Memberships.Domain.MemberStatus.Active;

    [Fact]
    public void Periods_end_the_day_before_the_same_date_next_period()
    {
        Osampim.Modules.Memberships.Services.MembershipMath.PeriodEnd(new DateOnly(2026, 1, 15), 1).Should().Be(new DateOnly(2026, 2, 14));
        Osampim.Modules.Memberships.Services.MembershipMath.PeriodEnd(new DateOnly(2026, 1, 31), 1).Should().Be(new DateOnly(2026, 2, 27));
        Osampim.Modules.Memberships.Services.MembershipMath.PeriodEnd(new DateOnly(2026, 1, 1), 12).Should().Be(new DateOnly(2026, 12, 31));
    }

    [Fact]
    public void Standing_moves_from_active_to_past_due_to_lapsed()
    {
        Osampim.Modules.Memberships.Services.MembershipMath.StatusOn(null, Today, 7).Should().Be(Osampim.Modules.Memberships.Domain.MemberStatus.Pending);
        Osampim.Modules.Memberships.Services.MembershipMath.StatusOn(Today, Today, 7).Should().Be(Active);
        Osampim.Modules.Memberships.Services.MembershipMath.StatusOn(Today.AddDays(-7), Today, 7).Should().Be(Osampim.Modules.Memberships.Domain.MemberStatus.PastDue);
        Osampim.Modules.Memberships.Services.MembershipMath.StatusOn(Today.AddDays(-8), Today, 7).Should().Be(Osampim.Modules.Memberships.Domain.MemberStatus.Lapsed);
    }

    [Fact]
    public void Renewals_follow_on_unless_the_membership_lapsed()
    {
        Osampim.Modules.Memberships.Services.MembershipMath.NextPeriodStart(Today.AddDays(3), Today, 7).Should().Be(Today.AddDays(4));
        Osampim.Modules.Memberships.Services.MembershipMath.NextPeriodStart(Today.AddDays(-5), Today, 7).Should().Be(Today.AddDays(-4));
        Osampim.Modules.Memberships.Services.MembershipMath.NextPeriodStart(Today.AddDays(-30), Today, 7).Should().Be(Today);
        Osampim.Modules.Memberships.Services.MembershipMath.NextPeriodStart(null, Today, 7).Should().Be(Today);
    }

    [Fact]
    public void The_door_lets_in_members_in_good_standing_with_visits_left()
    {
        Osampim.Modules.Memberships.Services.MembershipMath.VisitsLeft(0, 50).Should().BeNull();
        Osampim.Modules.Memberships.Services.MembershipMath.VisitsLeft(8, 3).Should().Be(5);
        Osampim.Modules.Memberships.Services.MembershipMath.VisitsLeft(8, 9).Should().Be(0);
        Osampim.Modules.Memberships.Services.MembershipMath.MayEnter(Active, null).Should().BeNull();
        Osampim.Modules.Memberships.Services.MembershipMath.MayEnter(Osampim.Modules.Memberships.Domain.MemberStatus.PastDue, 2).Should().BeNull();
        (Osampim.Modules.Memberships.Services.MembershipMath.MayEnter(Active, 0) is not null).Should().BeTrue();
        (Osampim.Modules.Memberships.Services.MembershipMath.MayEnter(Osampim.Modules.Memberships.Domain.MemberStatus.Lapsed, null) is not null).Should().BeTrue();
        (Osampim.Modules.Memberships.Services.MembershipMath.MayEnter(Osampim.Modules.Memberships.Domain.MemberStatus.Pending, null) is not null).Should().BeTrue();
    }

    [Fact]
    public void Card_codes_avoid_look_alike_characters()
    {
        for (var n = 0; n < 200; n++)
        {
            var c = Osampim.Modules.Memberships.Services.MembershipMath.NewCode();
            c.Length.Should().Be(8);
            c.Any(ch => ch is '0' or 'O' or '1' or 'I').Should().BeFalse();
        }
        Osampim.Modules.Memberships.Services.MembershipMath.CleanCode(" ab-cd 23 ").Should().Be("ABCD23");
    }
}
