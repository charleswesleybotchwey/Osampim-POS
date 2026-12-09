using FluentAssertions;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Services;
using Osampim.Modules.Hr.Domain;
using Osampim.Modules.Hr.Services;
using Osampim.Modules.Maintenance.Services;
using Osampim.Modules.Portal.Dtos;
using Osampim.Modules.Portal.Services;

namespace Osampim.Tests;

/// <summary>Sprint 4.4 — guest stay pages and the staff portal.</summary>
public class PortalsTests
{
    private static readonly TimeZoneInfo Accra = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Departure = new(2026, 12, 12);

    [Fact]
    public void Stay_links_are_long_url_safe_and_different_each_time()
    {
        var a = GuestStayMath.Token();
        var b = GuestStayMath.Token();
        a.Length.Should().Be(22);
        (a == b).Should().BeFalse();
        GuestStayMath.LooksLikeToken(a).Should().BeTrue();
        GuestStayMath.LooksLikeToken("short").Should().BeFalse();
        GuestStayMath.LooksLikeToken("abc/def+ghi=jklmnopqrstu").Should().BeFalse();
        GuestStayMath.LooksLikeToken(null).Should().BeFalse();
    }

    [Fact]
    public void Housekeeping_requests_open_the_right_task_and_the_rest_go_to_the_desk()
    {
        GuestStayMath.TaskFor(StayRequestKind.Cleaning).Should().Be(HkTaskKind.Touchup);
        GuestStayMath.TaskFor(StayRequestKind.Towels).Should().Be(HkTaskKind.Touchup);
        GuestStayMath.TaskFor(StayRequestKind.Amenities).Should().Be(HkTaskKind.Touchup);
        GuestStayMath.TaskFor(StayRequestKind.Turndown).Should().Be(HkTaskKind.Turndown);
        GuestStayMath.TaskFor(StayRequestKind.Maintenance).Should().BeNull();
        GuestStayMath.TaskFor(StayRequestKind.WakeUp).Should().BeNull();
        GuestStayMath.TaskFor(StayRequestKind.Concierge).Should().BeNull();
    }

    [Fact]
    public void Guest_requests_are_checked_before_they_reach_staff()
    {
        GuestStayMath.Check(StayRequestKind.Cleaning, null, null, Now, Departure, Accra).Should().BeNull();
        GuestStayMath.Check(StayRequestKind.Maintenance, "  ", null, Now, Departure, Accra).Should().Contain("more");
        GuestStayMath.Check(StayRequestKind.Maintenance, "The AC drips", null, Now, Departure, Accra).Should().BeNull();
        GuestStayMath.Check(StayRequestKind.WakeUp, null, null, Now, Departure, Accra).Should().Contain("time");
        GuestStayMath.Check(StayRequestKind.WakeUp, null, Now.AddHours(-1), Now, Departure, Accra).Should().Contain("later");
        GuestStayMath.Check(StayRequestKind.WakeUp, null, Now.AddDays(20), Now, Departure, Accra).Should().Contain("within");
        GuestStayMath.Check(StayRequestKind.WakeUp, null, Now.AddHours(20), Now, Departure, Accra).Should().BeNull();
        GuestStayMath.Check(StayRequestKind.LateCheckout, null, new DateTimeOffset(2026, 12, 11, 14, 0, 0, TimeSpan.Zero), Now, Departure, Accra).Should().Contain("departure day");
        GuestStayMath.Check(StayRequestKind.LateCheckout, null, new DateTimeOffset(2026, 12, 12, 14, 0, 0, TimeSpan.Zero), Now, Departure, Accra).Should().BeNull();
        GuestStayMath.Check(StayRequestKind.Concierge, new string('x', 600), null, Now, Departure, Accra).Should().Contain("512");
    }

    [Fact]
    public void A_guest_fault_report_becomes_a_short_ticket_title()
    {
        GuestIssueHandler.Title("The shower is cold\nsince this morning").Should().Be("The shower is cold");
        var t = GuestIssueHandler.Title(new string('a', 120));
        t.Length.Should().Be(78);
        t.EndsWith("…").Should().BeTrue();
    }

    [Fact]
    public void Hotel_guide_entries_need_a_section_title_text_and_a_safe_link()
    {
        SaveGuideEntryRequest R(string cat = "Dining", string title = "Riverside grill", string body = "Grilled tilapia", string? url = null) => new(null, cat, title, body, null, null, url, 0, true);
        StayPortalService.CheckGuide(R()).Should().BeNull();
        StayPortalService.CheckGuide(R(cat: "Nightlife")).Should().Contain("section");
        StayPortalService.CheckGuide(R(title: " ")).Should().Contain("title");
        StayPortalService.CheckGuide(R(body: "")).Should().Contain("text");
        StayPortalService.CheckGuide(R(url: "javascript:alert(1)")).Should().Contain("https");
        StayPortalService.CheckGuide(R(url: "https://example.com/menu")).Should().BeNull();
    }

    [Fact]
    public void Shift_swaps_need_both_people_on_shift_and_covers_need_the_colleague_off()
    {
        Guid morning = Guid.NewGuid(), evening = Guid.NewGuid();
        HrMath.SwapProblem(SwapKind.Swap, morning, evening).Should().BeNull();
        HrMath.SwapProblem(SwapKind.Swap, null, evening).Should().Contain("off");
        HrMath.SwapProblem(SwapKind.Swap, morning, null).Should().Contain("off");
        HrMath.SwapProblem(SwapKind.Swap, morning, morning).Should().Contain("same shift");
        HrMath.SwapProblem(SwapKind.Cover, morning, null).Should().BeNull();
        HrMath.SwapProblem(SwapKind.Cover, null, null).Should().Contain("not rostered");
        HrMath.SwapProblem(SwapKind.Cover, morning, evening).Should().Contain("already working");

        var swapped = HrMath.SwapResult(SwapKind.Swap, morning, evening);
        (swapped.Requester == evening && swapped.Colleague == morning).Should().BeTrue();
        var covered = HrMath.SwapResult(SwapKind.Cover, morning, null);
        (covered.Requester is null && covered.Colleague == morning).Should().BeTrue();
    }

    [Fact]
    public void A_details_change_lists_only_what_differs()
    {
        var e = new Employee { Phone = "0244000000", Email = "ama@example.com", PayMethod = PayMethod.Bank, BankName = "GCB", BankAccount = "1234" };
        var c = new ProfileChange { Phone = "0244000000", Email = "ama.mensah@example.com", PayMethod = "MobileMoney", MomoNumber = "0551112222" };
        var list = HrMath.ProfileChanges(e, c);
        list.Should().HaveCount(3);
        list.Contains("E-mail: ama@example.com → ama.mensah@example.com").Should().BeTrue();
        list.Contains("Mobile money number: — → 0551112222").Should().BeTrue();
        list.Contains("Paid by: Bank → MobileMoney").Should().BeTrue();
    }
}
