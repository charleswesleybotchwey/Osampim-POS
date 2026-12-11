using System.Net;
using System.Text;
using FluentAssertions;
using Osampim.Infrastructure.Onboarding;
using Osampim.Modules.Organisation.Endpoints;

namespace Osampim.Tests;

/// <summary>Sprint 5.4 — the first-run wizard's guard and rules, devices asking to join, finding the server, and update checks.</summary>
public class OnboardingTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Setup_is_open_on_the_server_itself_and_needs_the_code_elsewhere()
    {
        var gate = new SetupGate();
        gate.Code.Length.Should().Be(8);
        gate.Code.All(c => "ABCDEFGHJKMNPQRSTUVWXYZ23456789".Contains(c)).Should().BeTrue();
        gate.Allows(IPAddress.Loopback, null).Should().BeTrue();
        gate.Allows(IPAddress.IPv6Loopback, null).Should().BeTrue();
        gate.Allows(IPAddress.Parse("::ffff:127.0.0.1"), null).Should().BeTrue();
        var lan = IPAddress.Parse("192.168.1.23");
        gate.Allows(lan, null).Should().BeFalse();
        gate.Allows(lan, "WRONGCOD").Should().BeFalse();
        gate.Allows(lan, gate.Code.ToLowerInvariant()).Should().BeTrue();
        gate.Allows(lan, gate.Code[..4] + "-" + gate.Code[4..]).Should().BeTrue();
        gate.Allows(null, gate.Code).Should().BeTrue();
    }

    [Fact]
    public void The_owner_account_needs_a_real_password_and_a_clean_username()
    {
        SetupRequest Ok() => new("Akwaaba Lodge", "Main Property", "Ama Mensah", "ama", "Lodge2027", "4321", null);
        SetupRules.Check(Ok()).Should().BeNull();
        SetupRules.Check(Ok() with { BusinessName = " " }).Should().Contain("business name");
        SetupRules.Check(Ok() with { Username = "Ama Mensah" }).Should().Contain("username");
        SetupRules.Check(Ok() with { Password = "short1" }).Should().Contain("8 characters");
        SetupRules.Check(Ok() with { Password = "onlyletters" }).Should().Contain("letter and one digit");
        SetupRules.Check(Ok() with { Password = "ama12345" }).Should().Contain("username");
        SetupRules.Check(Ok() with { Pin = "12" }).Should().Contain("PIN");
        SetupRules.Check(Ok() with { Pin = null }).Should().BeNull();
    }

    [Fact]
    public void A_device_asks_once_gets_a_short_code_and_only_it_can_read_the_answer()
    {
        var store = new JoinRequestStore();
        var (r, error) = store.Create("Bar till", "windows", "192.168.1.40", "HASH-A", T0);
        error.Should().BeNull();
        r!.Code.Length.Should().Be(4);
        store.Create("Bar till", "windows", "192.168.1.40", "HASH-A", T0.AddSeconds(5)).Request!.Id.Should().Be(r.Id); // asking again is the same request
        store.Find(r.Id, "HASH-B", T0).Should().BeNull();
        store.Find(r.Id, "HASH-A", T0)!.Status.Should().Be(JoinStatus.Pending);
        store.Pending(T0).Count.Should().Be(1);

        store.Decide(r.Id, true, "ama", "T03 · Bar till", T0.AddMinutes(1))!.Status.Should().Be(JoinStatus.Approved);
        store.Decide(r.Id, false, "kofi", null, T0.AddMinutes(1)).Should().BeNull(); // already answered
        store.Pending(T0.AddMinutes(1)).Should().BeEmpty();
        store.Find(r.Id, "HASH-A", T0.AddMinutes(2))!.TerminalLabel.Should().Be("T03 · Bar till");
        store.Find(r.Id, "HASH-A", T0.AddMinutes(30)).Should().BeNull(); // gone some minutes after the answer
    }

    [Fact]
    public void Join_requests_expire_and_cannot_flood_the_list()
    {
        var store = new JoinRequestStore();
        store.Create("x", "web", null, "H", T0).Error.Should().Contain("name");
        var old = store.Create("Old phone", "web", "10.0.0.9", "OLD", T0).Request!;
        store.Pending(T0.Add(JoinRequestStore.PendingFor).AddSeconds(1)).Any(x => x.Id == old.Id).Should().BeFalse();
        for (var i = 0; i < JoinRequestStore.MaxPendingPerAddress; i++) store.Create($"Phone {i}", "web", "10.0.0.5", $"K{i}", T0).Error.Should().BeNull();
        store.Create("One more", "web", "10.0.0.5", "K99", T0).Error.Should().Contain("already has requests");
        var reopened = store.Create("Kitchen screen", "web", "10.0.0.6", "KS", T0).Request!;
        store.Decide(reopened.Id, true, "ama", "T01", T0);
        store.Reopen(reopened.Id);
        store.Pending(T0).Any(x => x.Id == reopened.Id).Should().BeTrue();
    }

    [Fact]
    public void New_tills_get_the_next_free_number()
    {
        JoinEndpoints.NextCode(Array.Empty<string>()).Should().Be("T01");
        JoinEndpoints.NextCode(new[] { "T01", "T02", "BAR-1", "T09" }).Should().Be("T10");
        JoinEndpoints.NextCode(new[] { "POS" }).Should().Be("T01");
    }

    [Fact]
    public void The_server_answers_only_its_own_probe_with_who_it_is()
    {
        Discovery.IsProbe(Encoding.ASCII.GetBytes("OSAMPIM-DISCOVER-1")).Should().BeTrue();
        Discovery.IsProbe(Encoding.ASCII.GetBytes("OSAMPIM-DISCOVER-1\n")).Should().BeTrue();
        Discovery.IsProbe(Encoding.ASCII.GetBytes("hello")).Should().BeFalse();
        var id = Guid.NewGuid();
        var json = Encoding.UTF8.GetString(Discovery.Reply("Akwaaba Lodge · Main", id, 5000, "0.23.0"));
        json.Should().Contain("\"app\":\"osampim\"");
        json.Should().Contain(id.ToString());
        json.Should().Contain("\"port\":5000");
        Discovery.PortFrom("http://0.0.0.0:5000").Should().Be(5000);
        Discovery.PortFrom("http://[::]:8080").Should().Be(8080);
        Discovery.PortFrom("http://*:5050/").Should().Be(5050);
        Discovery.PortFrom(null).Should().Be(5000);
    }

    [Fact]
    public void Updates_compare_versions_and_accept_only_checked_downloads_from_allowed_hosts()
    {
        UpdateMath.IsNewer("0.24.0", "0.23.0").Should().BeTrue();
        UpdateMath.IsNewer("v0.23.10", "0.23.9").Should().BeTrue();
        UpdateMath.IsNewer("0.23.0", "0.23.0").Should().BeFalse();
        UpdateMath.IsNewer("0.22.5", "0.23.0").Should().BeFalse();
        UpdateMath.IsNewer("1.0", "0.99.9").Should().BeTrue();
        UpdateMath.IsNewer("garbage", "0.1.0").Should().BeFalse();

        var hosts = UpdateMath.DefaultHosts;
        var sha = new string('a', 64);
        var (m, e) = UpdateMath.Read($$"""{"version":"0.24.0","url":"https://github.com/o/r/releases/download/v0.24.0/Osampim-Setup.exe","sha256":"{{sha.ToUpperInvariant()}}","notes":"Faster tills"}""", hosts);
        e.Should().BeNull();
        m!.Sha256.Should().Be(sha);
        UpdateMath.Read($$"""{"version":"0.24.0","url":"http://github.com/x.exe","sha256":"{{sha}}"}""", hosts).Error.Should().Contain("not allowed");
        UpdateMath.Read($$"""{"version":"0.24.0","url":"https://evil.example/x.exe","sha256":"{{sha}}"}""", hosts).Error.Should().Contain("not allowed");
        UpdateMath.Read("""{"version":"0.24.0","url":"https://github.com/x.exe","sha256":"abc"}""", hosts).Error.Should().Contain("checksum");
        UpdateMath.Read("""{"version":"soon","url":"https://github.com/x.exe"}""", hosts).Error.Should().Contain("version");
        UpdateMath.Read("not json", hosts).Error.Should().NotBeNull();
    }

    [Fact]
    public void A_code_chosen_by_the_install_script_is_used_only_when_it_is_strong_enough()
    {
        var set = new SetupGate("k7pq-2m9x-rt4w");
        set.Code.Should().Be("K7PQ2M9XRT4W");
        set.Allows(null, "k7pq 2m9x rt4w").Should().BeTrue();
        set.Allows(null, "K7PQ2M9X").Should().BeFalse();
        new SetupGate("1234").Code.Length.Should().Be(8);
        new SetupGate("abc!defgh").Code.Length.Should().Be(8);
        new SetupGate("").Code.Length.Should().Be(8);
    }
}
