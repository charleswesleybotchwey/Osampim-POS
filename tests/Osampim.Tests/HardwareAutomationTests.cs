using FluentAssertions;
using Osampim.Modules.Automation.Services;
using Osampim.Modules.Devices.Services;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Organisation.Services;
using Osampim.Modules.Platform.Services;

namespace Osampim.Tests;

/// <summary>Sprint 5.3 — the ZKTeco push protocol, room keys, till hardware settings, rules (conditions, templates, checks) and custom fields.</summary>
public class HardwareAutomationTests
{
    // ---------------- time clocks ----------------

    [Fact]
    public void Clock_punch_lines_are_read_with_tabs_or_spaces()
    {
        var body = "1\t2026-12-17 08:01:22\t0\t1\t0\t0\t0\r\n12  2026-12-17 17:30:05  1  15\nABC\t2026-12-17 09:00:00\t0\t1\n7\tyesterday\t0\n\n";
        var (punches, bad) = ZkMath.ParseAttLog(body);
        punches.Should().HaveCount(2);
        (punches[0].Pin == 1 && punches[0].LocalTime == new DateTime(2026, 12, 17, 8, 1, 22) && punches[0].State == 0 && punches[0].Verify == 1).Should().BeTrue();
        (punches[1].Pin == 12 && punches[1].LocalTime == new DateTime(2026, 12, 17, 17, 30, 5) && punches[1].State == 1 && punches[1].Verify == 15).Should().BeTrue();
        bad.Should().Be(2);
    }

    [Fact]
    public void A_clock_is_told_where_its_logs_stand_and_to_send_them_at_once()
    {
        var o = ZkMath.Options("CQZ7234500123", "9921", null, 0);
        o.Should().Contain("GET OPTION FROM: CQZ7234500123\n");
        o.Should().Contain("ATTLOGStamp=9921\n");
        o.Should().Contain("OPERLOGStamp=None\n");
        o.Should().Contain("Realtime=1\n");
        o.Should().Contain("TimeZone=0\n");
        ZkMath.ValidSerial("CQZ7234500123").Should().BeTrue();
        ZkMath.ValidSerial("../etc").Should().BeFalse();
        ZkMath.ValidSerial(null).Should().BeFalse();
    }

    [Fact]
    public void Staff_go_to_the_clocks_as_commands_and_results_come_back()
    {
        ZkMath.AddUser(12, "Abena\tBoateng-Ofori Mensah Junior").Should().Be("DATA UPDATE USERINFO PIN=12\tName=Abena Boateng-Ofori Mens\tPri=0");
        ZkMath.RemoveUser(7).Should().Be("DATA DELETE USERINFO PIN=7");
        ZkMath.Commands(Array.Empty<(int, string)>()).Should().Be("OK");
        ZkMath.Commands(new[] { (3, "DATA DELETE USERINFO PIN=7"), (4, "DATA DELETE USERINFO PIN=8") }).Should().Be("C:3:DATA DELETE USERINFO PIN=7\nC:4:DATA DELETE USERINFO PIN=8\n");
        var r = ZkMath.ParseResults("ID=3&Return=0&CMD=DATA\r\nID=4&Return=-1002&CMD=DATA\nnonsense");
        r.Should().HaveCount(2);
        (r[0] == (3, 0) && r[1] == (4, -1002)).Should().BeTrue();
    }

    [Fact]
    public void Clock_numbers_follow_staff_numbers_when_free()
    {
        var taken = new HashSet<int> { 1, 2, 3 };
        ZkMath.PickPin("EMP0012", taken).Should().Be(12);
        ZkMath.PickPin("EMP0002", taken).Should().Be(4);      // 2 is taken: next free
        ZkMath.PickPin("KITCHEN", taken).Should().Be(4);
        ZkMath.PickPin("EMP123456789", taken).Should().Be(4); // too long for a clock
    }

    [Fact]
    public void An_offline_clock_is_reported_once_per_outage()
    {
        var now = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        ZkMath.IsOnline(now.AddMinutes(-5), now).Should().BeTrue();
        ZkMath.IsOnline(now.AddMinutes(-31), now).Should().BeFalse();
        ZkMath.IsOnline(null, now).Should().BeFalse();
        ZkMath.ShouldAlert(now.AddMinutes(-31), null, now).Should().BeTrue();
        ZkMath.ShouldAlert(now.AddMinutes(-31), now.AddMinutes(-1), now).Should().BeFalse();    // already told about this outage
        ZkMath.ShouldAlert(now.AddMinutes(-31), now.AddHours(-5), now).Should().BeTrue();      // told about an earlier one; it came back since
        ZkMath.ShouldAlert(now.AddMinutes(-10), null, now).Should().BeFalse();
    }

    // ---------------- room keys ----------------

    [Fact]
    public void Keys_run_until_check_out_and_need_cutting_again_after_an_extension()
    {
        KeyMath.ValidUntilLocal(new DateOnly(2026, 12, 19), new TimeOnly(12, 0)).Should().Be(new DateTime(2026, 12, 19, 12, 0, 0));
        KeyMath.EncoderTime(new DateTime(2026, 12, 19, 12, 5, 30)).Should().Be("2026-12-19T12:05");
        var cut = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        KeyMath.NeedsRecut(cut, cut).Should().BeFalse();
        KeyMath.NeedsRecut(cut, cut.AddDays(2)).Should().BeTrue();
        KeyMath.EncoderGuest("Kwame \"K\" Owusu-Ansah & Sons; del *").Should().Be("Kwame K Owusu-Ansah Sons");
        KeyMath.EncoderGuest("Ọlá Adébáyọ̀").Should().Be("Ola Adebayo");
        KeyMath.CleanCard("  ").Should().BeNull();
        KeyMath.CleanCard(" 04A1B2C3 ").Should().Be("04A1B2C3");
    }

    // ---------------- till hardware ----------------

    [Fact]
    public void Till_hardware_settings_are_checked_and_kept()
    {
        TerminalHardwareRules.Check(null).Should().BeNull();
        TerminalHardwareRules.Check(new TerminalHardware(LabelPrinter: "TCP:10.0.0.9")).Should().Contain("language");
        TerminalHardwareRules.Check(new TerminalHardware(ScalePort: "COM3", ScaleBaud: 9600, ScaleProtocol: "continuous")).Should().BeNull();
        TerminalHardwareRules.Check(new TerminalHardware(ScalePort: "COM3; rm", ScaleBaud: 9600, ScaleProtocol: "continuous")).Should().Contain("port");
        TerminalHardwareRules.Check(new TerminalHardware(ScalePort: "COM3", ScaleBaud: 1234, ScaleProtocol: "continuous")).Should().Contain("speed");
        TerminalHardwareRules.Check(new TerminalHardware(PolePort: "/dev/ttyUSB0", PoleBaud: 9600)).Should().BeNull();
        TerminalHardwareRules.Check(new TerminalHardware(LabelPrinter: "Xprinter", LabelLanguage: "tspl", LabelWidthMm: 200)).Should().Contain("width");
        var stored = TerminalHardwareRules.Store(new TerminalHardware(LabelPrinter: "  ", LabelLanguage: "zpl", ScalePort: " COM3 ", ScaleBaud: 9600, ScaleProtocol: "request-w", CustomerScreen: true));
        var back = TerminalHardwareRules.Read(stored)!;
        (back.LabelPrinter is null && back.LabelLanguage is null && back.ScalePort == "COM3" && back.ScaleProtocol == "request-w" && back.CustomerScreen && !back.LockEncoder).Should().BeTrue();
        TerminalHardwareRules.Read("not json").Should().BeNull();
    }

    // ---------------- rules ----------------

    private static readonly Dictionary<string, object?> Refund = new()
    {
        ["_id"] = Guid.Parse("11111111-1111-1111-1111-111111111111"), ["refund"] = "RF-0031", ["order"] = "B-00981", ["amount"] = 620m, ["restocked"] = false
    };

    [Fact]
    public void Conditions_test_numbers_text_and_yes_no()
    {
        var big = new Condition("amount", "gte", "500");
        var small = new Condition("amount", "lt", "GH₵ 1,000.00");
        AutomationMath.Holds(big, Refund).Should().BeTrue();
        AutomationMath.Holds(small, Refund).Should().BeTrue();
        AutomationMath.Holds(new Condition("amount", "gt", "620"), Refund).Should().BeFalse();
        AutomationMath.Holds(new Condition("order", "contains", "b-009"), Refund).Should().BeTrue();
        AutomationMath.Holds(new Condition("order", "eq", "B-00982"), Refund).Should().BeFalse();
        AutomationMath.Holds(new Condition("restocked", "eq", "no"), Refund).Should().BeTrue();
        AutomationMath.Holds(new Condition("missing", "eq", "x"), Refund).Should().BeFalse();
        AutomationMath.Holds(new Condition("amount", "gte", "lots"), Refund).Should().BeFalse();
        AutomationMath.Matches(true, new[] { big, new Condition("restocked", "eq", "true") }, Refund).Should().BeFalse();
        AutomationMath.Matches(false, new[] { big, new Condition("restocked", "eq", "true") }, Refund).Should().BeTrue();
        AutomationMath.Matches(true, Array.Empty<Condition>(), Refund).Should().BeTrue();
    }

    [Fact]
    public void Messages_are_filled_in_from_the_event()
    {
        AutomationMath.Render("Refund {refund} of {amount} on {order} (restocked: {restocked}) {unknown}", Refund)
            .Should().Be("Refund RF-0031 of GH₵620.00 on B-00981 (restocked: no) {unknown}");
        AutomationMath.Render("{nights} nights, {items} items", new Dictionary<string, object?> { ["nights"] = 3m, ["items"] = 2.5m }).Should().Be("3 nights, 2.5 items");
        AutomationMath.Render("{_id}", Refund).Should().Be("{_id}");     // identifying values are never shown
        AutomationMath.Summary(new EventFacts("order.refunded", Guid.Empty, null, Refund)).Should().Be("Refund RF-0031 on bill B-00981: GH₵620.00");
    }

    [Fact]
    public void The_same_event_gives_the_same_key()
    {
        var company = Guid.NewGuid();
        var a = AutomationMath.EventKey(new EventFacts("order.refunded", company, null, Refund));
        var b = AutomationMath.EventKey(new EventFacts("order.refunded", company, null, new Dictionary<string, object?>(Refund.Reverse())));
        var c = AutomationMath.EventKey(new EventFacts("order.refunded", company, null, new Dictionary<string, object?>(Refund) { ["amount"] = 621m }));
        a.Should().Be(b);
        (a != c && a.Length == 40).Should().BeTrue();
    }

    [Fact]
    public void Rules_are_checked_before_saving()
    {
        var notify = new RuleAction("notify", RoleIds: new() { Guid.NewGuid() }, Title: "Refund {refund}");
        AutomationMath.Check("Big refunds", "order.refunded", new[] { new Condition("amount", "gte", "500") }, new[] { notify }, 0).Should().BeNull();
        AutomationMath.Check("", "order.refunded", Array.Empty<Condition>(), new[] { notify }, 0).Should().Contain("name");
        AutomationMath.Check("x", "order.exploded", Array.Empty<Condition>(), new[] { notify }, 0).Should().Contain("watches");
        AutomationMath.Check("x", "order.refunded", new[] { new Condition("guest", "eq", "a") }, new[] { notify }, 0).Should().Contain("carries");
        AutomationMath.Check("x", "order.refunded", new[] { new Condition("amount", "contains", "5") }, new[] { notify }, 0).Should().Contain("cannot be tested");
        AutomationMath.Check("x", "order.refunded", new[] { new Condition("amount", "gte", "five") }, new[] { notify }, 0).Should().Contain("number");
        AutomationMath.Check("x", "order.refunded", Array.Empty<Condition>(), Array.Empty<RuleAction>(), 0).Should().Contain("1 to 5");
        AutomationMath.Check("x", "order.refunded", Array.Empty<Condition>(), new[] { new RuleAction("notify", Title: "t") }, 0).Should().Contain("who");
        AutomationMath.Check("x", "order.refunded", Array.Empty<Condition>(), new[] { new RuleAction("message", Channel: "Email", To: "0244123456", Subject: "s", Body: "b") }, 0).Should().Contain("e-mail");
        AutomationMath.Check("x", "order.refunded", Array.Empty<Condition>(), new[] { new RuleAction("message", Channel: "Sms", To: "0244, 0200", Body: "b") }, 0).Should().Contain("one phone");
        AutomationMath.Check("x", "order.refunded", Array.Empty<Condition>(), new[] { new RuleAction("message", Channel: "Fax", To: "1", Body: "b") }, 0).Should().Contain("SMS");
        AutomationMath.Check("x", "order.refunded", Array.Empty<Condition>(), new[] { new RuleAction("task", UserIds: new() { Guid.NewGuid() }, Title: "t", DueHours: 0) }, 0).Should().Contain("720");
        AutomationMath.Check("x", "order.refunded", Array.Empty<Condition>(), new[] { new RuleAction("webhook") }, 0).Should().Contain("notice");
        AutomationMath.Check("x", "order.refunded", Array.Empty<Condition>(), new[] { notify }, 5000).Should().Contain("Quiet");
        // Every trigger's example only names its own fields.
        foreach (var t in AutomationMath.Triggers)
            AutomationMath.Render(t.Example, t.Fields.ToDictionary(f => f.Name, f => (object?)"x")).Contains('{').Should().BeFalse();
    }

    [Fact]
    public void Rules_and_their_actions_round_trip_as_json()
    {
        var actions = new List<RuleAction> { new("task", RoleIds: new() { Guid.NewGuid() }, Title: "Call back", DueHours: 4), new("message", Channel: "Sms", To: "0244123456", Body: "Hi") };
        var back = AutomationMath.FromJson<RuleAction>(AutomationMath.ToJson(actions));
        (back.Count == 2 && back[0].DueHours == 4 && back[0].RoleIds!.Count == 1 && back[1].Channel == "Sms").Should().BeTrue();
        AutomationMath.FromJson<Condition>("{broken").Count.Should().Be(0);
        AutomationMath.FromJson<Condition>(null).Count.Should().Be(0);
    }

    // ---------------- custom fields ----------------

    [Fact]
    public void Custom_fields_get_keys_and_typed_values()
    {
        AutomationMath.FieldKey("Passport no.").Should().Be("passport_no");
        AutomationMath.FieldKey("2nd phone").Should().Be("f_2nd_phone");
        AutomationMath.CheckField("Dietary", "choice", new[] { "Halal" }).Should().Contain("2 to 30");
        AutomationMath.CheckField("Dietary", "choice", new[] { "Halal", "halal" }).Should().Contain("differ");
        AutomationMath.CheckField("Shelf", "colour", Array.Empty<string>()).Should().Contain("Type");
        AutomationMath.CheckField("Shelf", "text", Array.Empty<string>()).Should().BeNull();

        AutomationMath.Normalise("number", Array.Empty<string>(), "Deposit", "1,250.50").Value.Should().Be("1250.50");
        AutomationMath.Normalise("number", Array.Empty<string>(), "Deposit", "lots").Error.Should().Contain("number");
        AutomationMath.Normalise("date", Array.Empty<string>(), "Expiry", "2027-03-01").Value.Should().Be("2027-03-01");
        AutomationMath.Normalise("date", Array.Empty<string>(), "Expiry", "01/03/2027").Error.Should().Contain("date");
        AutomationMath.Normalise("choice", new[] { "None", "Halal" }, "Dietary", "halal").Value.Should().Be("Halal");
        AutomationMath.Normalise("choice", new[] { "None", "Halal" }, "Dietary", "Kosher").Error.Should().Contain("one of");
        AutomationMath.Normalise("yesno", Array.Empty<string>(), "VIP", "Yes").Value.Should().Be("true");
        AutomationMath.Normalise("text", Array.Empty<string>(), "Notes", "   ").Value.Should().BeNull();
        AutomationMath.Normalise("text", Array.Empty<string>(), "Notes", "   ").Error.Should().BeNull();
        AutomationMath.Entity("guest")!.Edit.Should().HaveCount(2);
        AutomationMath.Entity("invoice").Should().BeNull();
    }

    [Fact]
    public void Overdue_tasks_are_flagged_once()
    {
        var now = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        AutomationMath.ShouldFlagOverdue(now.AddHours(-1), null, now).Should().BeTrue();
        AutomationMath.ShouldFlagOverdue(now.AddHours(-1), now.AddMinutes(-5), now).Should().BeFalse();
        AutomationMath.ShouldFlagOverdue(now.AddHours(1), null, now).Should().BeFalse();
    }

    // ---------------- licence ----------------

    [Fact]
    public void Time_clocks_come_with_the_hotel_plan_and_rules_with_the_group_plan()
    {
        LicenceMath.Plan("hotel")!.Value.Features.Contains("devices").Should().BeTrue();
        LicenceMath.Plan("hotel")!.Value.Features.Contains("automation").Should().BeFalse();
        LicenceMath.Plan("group")!.Value.Features.Contains("automation").Should().BeTrue();
        LicenceMath.FeatureFor("/api/devices/keys/stay/x", "POST").Should().Be("devices");
        LicenceMath.FeatureFor("/api/devices/clocks", "GET").Should().BeNull();
        LicenceMath.FeatureFor("/api/automation/rules", "POST").Should().Be("automation");
        LicenceMath.FeatureFor("/api/inbox/read-all", "POST").Should().BeNull();       // the inbox works on every plan
        LicenceMath.FeatureName("devices").Should().Be("Time clocks and room keys");
    }
}
