using FluentAssertions;
using Osampim.Modules.Accounting.Dtos;
using Osampim.Modules.Accounting.Services;
using Osampim.Modules.FrontDesk.Services;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Services;

namespace Osampim.Tests;

/// <summary>Sprint 5.6: day use, returnable crates and the monthly tax worksheet.</summary>
public class ShortStayTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Day_use_state_and_time_left()
    {
        DayUseMath.State(Noon.AddHours(1), null, null, Noon).Should().Be("InUse");
        DayUseMath.State(Noon.AddMinutes(-1), null, null, Noon).Should().Be("Overdue");
        DayUseMath.State(Noon.AddHours(1), Noon, null, Noon).Should().Be("Ended");
        DayUseMath.State(Noon.AddHours(1), Noon, Noon, Noon).Should().Be("Voided");
        DayUseMath.MinutesLeft(Noon.AddMinutes(90), Noon).Should().Be(90);
        DayUseMath.MinutesLeft(Noon.AddSeconds(30), Noon).Should().Be(1);
        DayUseMath.MinutesLeft(Noon.AddSeconds(-30), Noon).Should().Be(-1);
        DayUseMath.MinutesLeft(Noon.AddMinutes(-45), Noon).Should().Be(-45);
    }

    [Fact]
    public void An_extension_runs_from_the_end_of_paid_time_or_from_now()
    {
        DayUseMath.Extend(Noon.AddHours(1), Noon, 3).Should().Be(Noon.AddHours(4));   // still inside the time paid for
        DayUseMath.Extend(Noon.AddHours(-2), Noon, 3).Should().Be(Noon.AddHours(3));  // overdue: no free catch-up
    }

    [Fact]
    public void Day_use_packages_are_checked()
    {
        (DayUseMath.PackageProblem("Short rest", 3, 150m) is null).Should().BeTrue();
        (DayUseMath.PackageProblem(" ", 3, 150m) is null).Should().BeFalse();
        (DayUseMath.PackageProblem("All day", 24, 150m) is null).Should().BeFalse();
        (DayUseMath.PackageProblem("Free", 3, 0m) is null).Should().BeFalse();
    }

    [Fact]
    public void Crate_balances_follow_what_came_went_and_broke()
    {
        var crate = Guid.NewGuid();
        var moves = new List<ContainerMath.Move>
        {
            new("Guinness Ghana", crate, ContainerKinds.Received, 10, 200m),
            new("guinness ghana ", crate, ContainerKinds.Returned, 4, 80m),     // same supplier, typed differently
            new("Guinness Ghana", crate, ContainerKinds.Lost, 1, 0m),
            new("Accra Brewery", crate, ContainerKinds.Received, 3, 0m),        // no deposit paid yet
        };
        var map = new Dictionary<Guid, (string Name, decimal Deposit)> { [crate] = ("Crate of 24", 20m) };
        var b = ContainerMath.Balances(moves, map);
        b.Count.Should().Be(2);
        var g = b.First(x => x.Supplier.StartsWith("Guinness"));
        g.Holding.Should().Be(5);
        g.DepositWithSupplier.Should().Be(120m);
        g.DepositForHolding.Should().Be(100m);
        g.LostValue.Should().Be(20m);
        g.Difference.Should().Be(20m);                                           // the lost crate's deposit stays with the supplier
        var a = b.First(x => x.Supplier.StartsWith("Accra"));
        a.Holding.Should().Be(3);
        a.Difference.Should().Be(-60m);                                          // crates here with no deposit paid
        ContainerMath.Holding(moves, "GUINNESS GHANA", crate).Should().Be(5);
    }

    [Fact]
    public void Crates_cannot_go_back_or_break_beyond_what_is_here()
    {
        (ContainerMath.Problem(ContainerKinds.Received, 10, 200m, 0, "Crate", "ABL") is null).Should().BeTrue();
        (ContainerMath.Problem(ContainerKinds.Returned, 5, 100m, 5, "Crate", "ABL") is null).Should().BeTrue();
        ContainerMath.Problem(ContainerKinds.Returned, 6, 0m, 5, "Crate", "ABL")!.Should().Contain("Only 5");
        ContainerMath.Problem(ContainerKinds.Lost, 1, 0m, 0, "Crate", "ABL")!.Should().Contain("no Crate");
        (ContainerMath.Problem(ContainerKinds.Lost, 1, 20m, 5, "Crate", "ABL") is null).Should().BeFalse();
        (ContainerMath.Problem("Borrowed", 1, 0m, 5, "Crate", "ABL") is null).Should().BeFalse();
        (ContainerMath.Problem(ContainerKinds.Received, 0, 0m, 5, "Crate", "ABL") is null).Should().BeFalse();
    }

    [Fact]
    public void A_tax_account_month_is_opening_plus_charged_less_cleared()
    {
        var vat = Guid.NewGuid(); var input = Guid.NewGuid();
        var lines = new List<TaxMovement>
        {
            new(vat, false, 100m, 400m),     // before the month: 300 owed
            new(vat, true, 300m, 1250m),     // in the month: 1,250 charged, last month's 300 paid over
            new(input, false, 50m, 0m),
            new(input, true, 220m, 20m),
        };
        var owed = AccountingMath.TaxLine(vat, "2100", "VAT payable", false, lines);
        owed.Opening.Should().Be(300m); owed.Charged.Should().Be(1250m); owed.Cleared.Should().Be(300m); owed.Closing.Should().Be(1250m);
        var claim = AccountingMath.TaxLine(input, "1300", "Input VAT", true, lines);
        claim.Opening.Should().Be(50m); claim.Charged.Should().Be(220m); claim.Cleared.Should().Be(20m); claim.Closing.Should().Be(250m);
    }

    [Fact]
    public void The_gra_receipt_gets_its_extra_fields_from_what_gra_answered_and_what_was_sent()
    {
        var answer = """{"response":{"status":"SUCCESS","message":{"ysdcid":"E000034001","ysdcrecnum":"34001-62C2-NS36","ysdcintdata":"LXWO-ZAF2-EIZS","ysdcregsig":"X3KO-4FFS","ysdcmrc":"00:0C:29:0D:90:D0","ysdctime":"2026/05/25 14:46:32"},"qr_code":"https://gra/x"}}""";
        var sent = """{"invoiceNumber":"ORD-1","items":[{"itemCode":"A"},{"itemCode":"B"},{"itemCode":"C"}]}""";
        var x = Osampim.Modules.Payments.Services.PaymentsMath.Extras(answer, sent);
        x.InternalData.Should().Be("LXWO-ZAF2-EIZS");
        x.Mrc.Should().Be("00:0C:29:0D:90:D0");
        x.Time.Should().Be("2026/05/25 14:46:32");
        x.Items.Should().Be(3);
        var none = Osampim.Modules.Payments.Services.PaymentsMath.Extras("not json", null);
        (none.InternalData is null && none.Mrc is null && none.Items is null).Should().BeTrue();

        // The training stamp is kept in the same shape, so a simulated receipt prints every line of the block.
        var stamp = Osampim.Modules.Payments.Services.PaymentsMath.SimulatedStamp("ORD-1", 100m, sent);
        var sim = Osampim.Modules.Payments.Services.PaymentsMath.Extras(Osampim.Modules.Payments.Services.PaymentsMath.SimulatedResponse(stamp, sent, Noon), sent);
        sim.Mrc.Should().Be("SIMULATED");
        sim.Time.Should().Be("2026/12/22 12:00:00");
        sim.InternalData!.Length.Should().Be(29);
        sim.Items.Should().Be(3);
    }
}
