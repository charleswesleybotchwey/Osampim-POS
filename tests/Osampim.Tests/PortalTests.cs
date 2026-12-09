using FluentAssertions;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Services;
using Osampim.Modules.Portal.Domain;
using Osampim.Modules.Portal.Dtos;
using Osampim.Modules.Portal.Services;

namespace Osampim.Tests;

public class PortalTests
{
    private static readonly TimeZoneInfo Accra = TimeZoneInfo.Utc;   // Africa/Accra is UTC+0 all year

    [Fact]
    public void An_online_stay_must_be_bookable_dates_and_a_sensible_party()
    {
        var today = new DateOnly(2026, 12, 10);
        OnlineMath.CheckStay(today, today.AddDays(2), today, 2, 0).Should().BeNull();
        OnlineMath.CheckStay(today.AddDays(-1), today.AddDays(2), today, 2, 0).Should().Be("Arrival cannot be in the past.");
        OnlineMath.CheckStay(today, today, today, 2, 0).Should().Be("Departure must be after arrival.");
        OnlineMath.CheckStay(today, today.AddDays(31), today, 2, 0).Should().Contain("at most 30 nights");
        OnlineMath.CheckStay(today.AddDays(600), today.AddDays(601), today, 2, 0).Should().Contain("too far ahead");
        OnlineMath.CheckStay(today, today.AddDays(1), today, 0, 0).Should().Contain("adults");
    }

    [Fact]
    public void A_guest_must_leave_a_name_and_a_way_to_reach_them()
    {
        OnlineMath.CheckGuest("Ama Mensah", "024 411 1222", null).Should().BeNull();
        OnlineMath.CheckGuest("Ama Mensah", null, "ama@example.com").Should().BeNull();
        OnlineMath.CheckGuest("A", "0244111222", null).Should().Contain("full name");
        OnlineMath.CheckGuest("Ama Mensah", null, null).Should().Contain("phone number or an e-mail");
        OnlineMath.CheckGuest("Ama Mensah", null, "ama@example").Should().Contain("e-mail");
        OnlineMath.CheckGuest("Ama Mensah", "12345", null).Should().Contain("phone number does not look right");
    }

    [Fact]
    public void An_online_booking_joins_a_guest_record_only_on_name_plus_phone_or_email()
    {
        OnlineMath.SameGuest("Ama  Mensah", null, "+233 24 411 1222", "ama mensah", null, "0244111222").Should().BeTrue();
        OnlineMath.SameGuest("Ama Mensah", "AMA@example.com", null, "Ama Mensah", "ama@example.com", null).Should().BeTrue();
        OnlineMath.SameGuest("Ama Mensah", null, "0244111222", "Kofi Mensah", null, "0244111222").Should().BeFalse();   // shared family phone
        OnlineMath.SameGuest("Ama Mensah", null, null, "Ama Mensah", null, null).Should().BeFalse();                    // a name alone is not enough
    }

    [Fact]
    public void A_channel_amount_is_spread_over_the_nights_to_the_pesewa()
    {
        OnlineMath.SplitAmount(1000m, 3).Should().Equal(333.33m, 333.33m, 333.34m);
        OnlineMath.SplitAmount(450m, 2).Should().Equal(225m, 225m);
        OnlineMath.SplitAmount(100m, 0).Should().BeEmpty();
        OnlineMath.SplitAmount(1000m, 3).Sum().Should().Be(1000m);
    }

    [Fact]
    public void Only_channel_sources_can_book_through_the_channel_api()
    {
        OnlineMath.ParseChannelSource("BookingCom").Should().Be(BookingSource.BookingCom);
        OnlineMath.ParseChannelSource("expedia").Should().Be(BookingSource.Expedia);
        ((object?)OnlineMath.ParseChannelSource("WalkIn")).Should().BeNull();
        ((object?)OnlineMath.ParseChannelSource("Nonsense")).Should().BeNull();
        ((object?)OnlineMath.ParseChannelSource("6")).Should().Be(BookingSource.BookingCom);
        ((object?)OnlineMath.ParseChannelSource("42")).Should().BeNull();
    }

    [Fact]
    public void An_unpaid_booking_is_held_for_the_site_hours_but_never_past_the_eve_of_arrival()
    {
        var now = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        PortalMath.HoldUntil(now, 24, new DateOnly(2026, 12, 20), Accra).Should().Be(now.AddHours(24));
        // Arriving tomorrow: held until 18:00 today.
        PortalMath.HoldUntil(now, 24, new DateOnly(2026, 12, 11), Accra).Should().Be(new DateTimeOffset(2026, 12, 10, 18, 0, 0, TimeSpan.Zero));
        // Arriving today: the guest still gets two hours to pay.
        PortalMath.HoldUntil(now, 24, new DateOnly(2026, 12, 10), Accra).Should().Be(now.AddHours(2));
    }

    [Fact]
    public void Api_keys_are_kept_as_hashes_and_checked_in_constant_time()
    {
        var (key, prefix, hash) = PortalMath.NewApiKey();
        key.Should().MatchRegex("^osk_[A-Za-z0-9_-]{43}$");
        prefix.Should().Be(key[..12]);
        PortalMath.KeyMatches(key, hash).Should().BeTrue();
        PortalMath.KeyMatches(key + "x", hash).Should().BeFalse();
        hash.Should().MatchRegex("^[0-9a-f]{64}$");
        PortalMath.Token().Should().MatchRegex("^[A-Za-z0-9_-]{22}$");
    }

    [Fact]
    public void Webhooks_are_signed_over_the_timestamp_and_body()
    {
        // HMAC-SHA256("secret", "1700000000.{}") — receivers recompute this.
        PortalMath.Signature("secret", 1700000000, "{}").Should().Be("t=1700000000,v1=" + Hex("secret", "1700000000.{}"));
        PortalMath.Signature("secret", 1700000001, "{}").Should().MatchRegex("^t=1700000001,v1=[0-9a-f]{64}$");
        PortalMath.CheckWebhookUrl("https://cm.example.com/hooks/osampim").Should().BeNull();
        PortalMath.CheckWebhookUrl("ftp://cm.example.com").Should().Contain("http(s)");
        PortalMath.CheckWebhookUrl("https://user:pw@cm.example.com").Should().Contain("credentials");
    }

    private static string Hex(string secret, string text)
    {
        using var h = new System.Security.Cryptography.HMACSHA256(System.Text.Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    private static PublicMenu Menu()
    {
        var size = new MenuOptionGroup(G(10), "Size", 1, 1, new[] { new MenuOption(G(11), "Regular", 0m), new MenuOption(G(12), "Large", 15m) });
        var extras = new MenuOptionGroup(G(20), "Extras", 0, 2, new[] { new MenuOption(G(21), "Egg", 5m), new MenuOption(G(22), "Shito", 2m), new MenuOption(G(23), "Cheese", 6m) });
        return new PublicMenu(new[] { new MenuCategory(G(100), "Mains", null, 0) }, new[]
        {
            new MenuItem(G(1), G(100), "Jollof with chicken", null, null, 85m, false, new[] { size, extras }),
            new MenuItem(G(2), G(100), "Club beer", null, null, 25m, false, Array.Empty<MenuOptionGroup>()),
            new MenuItem(G(3), G(100), "Banku and tilapia", null, null, 120m, true, Array.Empty<MenuOptionGroup>()),
        });
    }

    private static Guid G(int n) => new($"00000000-0000-0000-0000-{n:D12}");

    [Fact]
    public void A_qr_cart_is_priced_from_the_menu_with_its_options()
    {
        var (items, error) = PortalMath.PriceCart(Menu(), new List<RequestItemInput>
        {
            new(G(1), 2, new List<Guid> { G(12), G(21) }, " no pepper "),
            new(G(2), 3, null, null)
        });
        error.Should().BeNull();
        (items is null).Should().BeFalse();
        var lines = items!;
        lines.Should().HaveCount(2);
        lines[0].UnitPrice.Should().Be(105m);            // 85 + large 15 + egg 5
        lines[0].LineTotal.Should().Be(210m);
        lines[0].Notes.Should().Be("no pepper");
        lines[0].Modifiers.Should().Equal("Large", "Egg");
        PortalMath.Estimate(lines).Should().Be(285m);
    }

    [Fact]
    public void A_qr_cart_is_refused_when_an_item_or_option_does_not_fit()
    {
        PortalMath.PriceCart(Menu(), new List<RequestItemInput> { new(G(1), 1, null, null) }).Error.Should().Contain("Choose an option for Size");
        PortalMath.PriceCart(Menu(), new List<RequestItemInput> { new(G(1), 1, new List<Guid> { G(11), G(21), G(22), G(23) }, null) }).Error.Should().Contain("at most 2 for Extras");
        PortalMath.PriceCart(Menu(), new List<RequestItemInput> { new(G(3), 1, null, null) }).Error.Should().Contain("sold out");
        PortalMath.PriceCart(Menu(), new List<RequestItemInput> { new(G(9), 1, null, null) }).Error.Should().Contain("no longer on the menu");
        PortalMath.PriceCart(Menu(), new List<RequestItemInput> { new(G(2), 21, null, null) }).Error.Should().Contain("between 1 and 20");
        PortalMath.PriceCart(Menu(), new List<RequestItemInput> { new(G(2), 1, new List<Guid> { G(21) }, null) }).Error.Should().Contain("no longer available");
        PortalMath.PriceCart(Menu(), new List<RequestItemInput>()).Error.Should().Contain("empty");
    }

    [Fact]
    public void Channel_pushes_cover_today_to_the_horizon_and_merge_while_waiting()
    {
        var today = new DateOnly(2026, 12, 10);
        var r = PortalMath.Clamp(today.AddDays(-5), today.AddDays(10), today, 365)!.Value;
        r.From.Should().Be(today); r.To.Should().Be(today.AddDays(10));
        PortalMath.Clamp(today.AddDays(-5), today.AddDays(-1), today, 365).Should().BeNull();
        PortalMath.Clamp(today, today.AddDays(900), today, 365)!.Value.To.Should().Be(today.AddDays(365));
        var m = PortalMath.Merge(today.AddDays(3), today.AddDays(5), today.AddDays(1), today.AddDays(4));
        m.From.Should().Be(today.AddDays(1)); m.To.Should().Be(today.AddDays(5));
        PortalMath.Backoff(1).Should().Be(TimeSpan.FromMinutes(1));
        PortalMath.Backoff(4).Should().Be(TimeSpan.FromMinutes(8));
        PortalMath.Backoff(12).Should().Be(TimeSpan.FromMinutes(60));
    }

    [Fact]
    public void Channel_codes_resolve_through_mappings_then_our_own_codes()
    {
        var deluxe = G(1); var standard = G(2);
        var mapped = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase) { ["DLX-KING"] = deluxe };
        var ours = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase) { ["STD"] = standard, ["DLX"] = deluxe };
        PortalMath.Resolve("dlx-king", mapped, ours).Should().Be(deluxe);
        PortalMath.Resolve("std", mapped, ours).Should().Be(standard);
        PortalMath.Resolve("SUITE", mapped, ours).Should().BeNull();
        PortalMath.Resolve(" ", mapped, ours).Should().BeNull();
    }

    [Fact]
    public void Ari_uses_the_channels_codes_and_leaves_out_what_is_not_mapped()
    {
        var from = new DateOnly(2026, 12, 10);
        var bar = new OnlineRatePlan(G(50), "BAR", "Best available", null, true, true, 1, 0, 24, 100);
        var snap = new AriSnapshot(from, from.AddDays(2), new[]
        {
            new AriRoomType(G(1), "DLX", "Deluxe", 4, new[] { 3, 0 }, new[] { new AriRate(G(50), new[] { 900m, 950m }) }),
            new AriRoomType(G(2), "STD", "Standard", 10, new[] { 8, 7 }, new[] { new AriRate(G(50), new[] { 600m, 600m }) }),
        }, new[] { bar });
        var plain = PortalMath.BuildAri(snap, "ACC", "GHS", Array.Empty<(MappingKind, string, Guid)>());
        plain.RoomTypes.Should().HaveCount(2);
        plain.RoomTypes[0].RoomCode.Should().Be("DLX");
        plain.RoomTypes[0].Rates[0].RateCode.Should().Be("BAR");
        var mapped = PortalMath.BuildAri(snap, "ACC", "GHS", new[] { (MappingKind.Room, "BDC-DLX", G(1)), (MappingKind.Rate, "BDC-RO", G(50)) });
        mapped.RoomTypes.Should().HaveCount(1);
        mapped.RoomTypes[0].RoomCode.Should().Be("BDC-DLX");
        mapped.RoomTypes[0].Available.Should().Equal(3, 0);
        mapped.RoomTypes[0].Rates[0].RateCode.Should().Be("BDC-RO");
        mapped.RoomTypes[0].Rates[0].Amounts.Should().Equal(900m, 950m);
    }

    [Fact]
    public void Pictures_are_recognised_by_their_bytes_not_their_names()
    {
        PortalMath.SniffImage(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }).Should().Be("image/jpeg");
        PortalMath.SniffImage(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }).Should().Be("image/png");
        PortalMath.SniffImage("RIFF\0\0\0\0WEBPVP8 "u8.ToArray()).Should().Be("image/webp");
        PortalMath.SniffImage("<svg onload=alert(1)>"u8.ToArray()).Should().BeNull();
        PortalMath.IsPictureAddress("/api/public/images/abc").Should().BeTrue();
        PortalMath.IsPictureAddress("http://insecure.example/pic.jpg").Should().BeFalse();
        PortalMath.CheckColor("#1F6F5C").Should().BeNull();
        PortalMath.CheckColor("red").Should().NotBeNull();
    }

    [Fact]
    public void An_online_booking_follows_its_reservation()
    {
        var now = DateTimeOffset.UtcNow;
        var b = new OnlineBooking { State = BookingState.Held, HoldUntil = now.AddHours(5) };
        BookingService.Apply(b, "Tentative", now);
        b.State.Should().Be(BookingState.Held);
        BookingService.Apply(b, "Confirmed", now);
        b.State.Should().Be(BookingState.Confirmed);
        ((object?)b.HoldUntil).Should().BeNull();
        BookingService.Apply(b, "CheckedIn", now);
        b.State.Should().Be(BookingState.Completed);
        var c = new OnlineBooking { State = BookingState.Expired };
        BookingService.Apply(c, "Cancelled", now);
        c.State.Should().Be(BookingState.Expired);   // a released hold stays released
    }

    [Fact]
    public void The_guest_is_told_the_deposit_reference_and_the_hold()
    {
        var b = new OnlineBooking { Number = "RES-00042", GuestName = "Ama Mensah", Arrival = new DateOnly(2026, 12, 20), Departure = new DateOnly(2026, 12, 22),
            GrandTotal = 1800m, DepositRequired = 900m, HoldUntil = new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero) };
        var (subject, body, sms) = BookingService.BookingText("received", b, "Osampim Lodge", "GHS", "MoMo 024 000 0000 (Osampim Lodge)", "https://book.example/book/b/tok", Accra);
        subject.Should().Be("Booking RES-00042 received – Osampim Lodge");
        body.Should().Contain("GHS 900.00");
        body.Should().Contain("Use RES-00042 as the payment reference");
        body.Should().Contain("Fri 11 Dec, 09:00");
        body.Should().Contain("Sun 20 Dec 2026 to Tue 22 Dec 2026 (2 nights)");
        body.Should().Contain("MoMo 024 000 0000");
        body.Should().Contain("https://book.example/book/b/tok");
        (sms.Length <= 160 + 40).Should().BeTrue();
        BookingService.BookingText("confirmed", b, "Osampim Lodge", "GHS", null, null, Accra).Body.Should().Contain("is confirmed");
    }
}
