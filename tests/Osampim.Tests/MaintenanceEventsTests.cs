using FluentAssertions;
using Osampim.Modules.Events.Services;
using Osampim.Modules.Maintenance.Domain;
using Osampim.Modules.Maintenance.Services;
using Osampim.Modules.Organisation.Contracts;

namespace Osampim.Tests;

public class MaintenanceTests
{
    [Fact]
    public void Straight_line_depreciation_spreads_cost_less_salvage_over_the_life()
    {
        // generator GH₵60,000, salvage 6,000, 5 years → 900 a month
        MaintenanceMath.Monthly(60000, 6000, 60).Should().Be(900);
        var (amount, months) = MaintenanceMath.Due(60000, 6000, 60, new DateOnly(2026, 3, 15), 0, null, new DateOnly(2026, 3, 1));
        amount.Should().Be(900); months.Should().Be(1);
    }

    [Fact]
    public void Missed_months_are_caught_up_and_the_last_month_takes_the_remainder()
    {
        var (catchUp, months) = MaintenanceMath.Due(60000, 6000, 60, new DateOnly(2026, 1, 1), 900, new DateOnly(2026, 1, 1), new DateOnly(2026, 4, 1));
        catchUp.Should().Be(2700); months.Should().Be(3);
        // 1,000 over 3 months: 333.33, 333.33, then 333.34
        MaintenanceMath.Due(1000, 0, 3, new DateOnly(2026, 1, 1), 666.66m, new DateOnly(2026, 2, 1), new DateOnly(2026, 3, 1)).Amount.Should().Be(333.34m);
        MaintenanceMath.Due(1000, 0, 3, new DateOnly(2026, 1, 1), 1000, new DateOnly(2026, 3, 1), new DateOnly(2026, 6, 1)).Amount.Should().Be(0);
        MaintenanceMath.Due(1000, 0, 3, new DateOnly(2026, 5, 1), 0, null, new DateOnly(2026, 4, 1)).Amount.Should().Be(0);
        MaintenanceMath.Due(1000, 0, 0, new DateOnly(2026, 1, 1), 0, null, new DateOnly(2026, 4, 1)).Amount.Should().Be(0);
    }

    [Fact]
    public void Disposal_gain_or_loss_is_proceeds_against_book_value()
    {
        MaintenanceMath.DisposalResult(60000, 27000, 40000).Should().Be(7000);
        MaintenanceMath.DisposalResult(60000, 27000, 10000).Should().Be(-23000);
    }

    [Fact]
    public void Response_hours_come_from_the_setting_with_defaults()
    {
        var h = MaintenanceMath.ResponseHours("Urgent:2, High:12,bogus,Low:x");
        h[TicketPriority.Urgent].Should().Be(2);
        h[TicketPriority.High].Should().Be(12);
        h[TicketPriority.Normal].Should().Be(72);
        h[TicketPriority.Low].Should().Be(168);
    }

    [Fact]
    public void Schedules_fall_due_by_date_or_by_meter()
    {
        var today = new DateOnly(2026, 12, 8);
        MaintenanceMath.IsDue(new DateOnly(2026, 12, 10), 3, today, 0, 0, 0).Should().BeTrue();
        MaintenanceMath.IsDue(new DateOnly(2026, 12, 20), 3, today, 0, 0, 0).Should().BeFalse();
        MaintenanceMath.IsDue(new DateOnly(2027, 3, 1), 3, today, 250, 1000, 1260).Should().BeTrue();
        MaintenanceMath.IsDue(new DateOnly(2027, 3, 1), 3, today, 250, 1000, 1200).Should().BeFalse();
        MaintenanceMath.NextDue(today, 90, today).Should().Be(new DateOnly(2027, 3, 8));
    }

    [Fact]
    public void Fuel_consumption_is_litres_over_units_run()
    {
        MaintenanceMath.Consumption(1200, 1250, 200).Should().Be(4m);
        (MaintenanceMath.Consumption(0, 1250, 200) is null).Should().BeTrue();
        MaintenanceMath.Units(9990, 15, 10000).Should().Be(25);
    }
}

public class EventsTests
{
    private static readonly TaxComponentInfo[] Ghana =
    {
        new("NHIL", "NHIL", 0.025m, "Flat", 1, false), new("GETF", "GETFund", 0.025m, "Flat", 1, false), new("VAT", "VAT", 0.15m, "Flat", 2, false),
    };

    [Fact]
    public void Per_guest_items_follow_the_head_count()
    {
        EventsMath.Price(1, 150, true, 200).Should().Be(new PricedLine(200, 30000));
        EventsMath.Price(2, 10, true, 100).Should().Be(new PricedLine(200, 2000));
        EventsMath.Price(3, 500, false, 200).Should().Be(new PricedLine(3, 1500));
    }

    [Fact]
    public void Taxes_go_on_top_of_the_discounted_subtotal()
    {
        var t = EventsMath.Totals(new[] { 30000m, 8000m, 2000m }, 0, Ghana, false);
        t.Subtotal.Should().Be(40000); t.Net.Should().Be(40000); t.TaxTotal.Should().Be(8000); t.Total.Should().Be(48000);
        var d = EventsMath.Totals(new[] { 10000m }, 1000, Ghana, false);
        d.Net.Should().Be(9000); d.Total.Should().Be(10800);
        var inc = EventsMath.Totals(new[] { 12000m }, 0, Ghana, true);
        inc.Total.Should().Be(12000); inc.Net.Should().Be(10000); inc.TaxTotal.Should().Be(2000);
    }

    [Fact]
    public void Deposit_and_balance_plan()
    {
        var plan = EventsMath.Plan(48000, 50, new DateOnly(2026, 12, 8), new DateOnly(2027, 2, 14), 7);
        plan.Count.Should().Be(2);
        plan[0].Amount.Should().Be(24000); plan[0].Due.Should().Be(new DateOnly(2026, 12, 8));
        plan[1].Amount.Should().Be(24000); plan[1].Due.Should().Be(new DateOnly(2027, 2, 7));
        EventsMath.OverdueAmount(plan.Select(p => (p.Due, p.Amount)), 10000, new DateOnly(2026, 12, 9)).Should().Be(14000);
        EventsMath.OverdueAmount(plan.Select(p => (p.Due, p.Amount)), 24000, new DateOnly(2027, 1, 1)).Should().Be(0);
    }

    [Fact]
    public void Venue_charge_takes_the_cheapest_rate()
    {
        EventsMath.VenueCharge(3, 500, 1800, 3000).Should().Be(1500);
        EventsMath.VenueCharge(4.5, 500, 1800, 3000).Should().Be(1800);
        EventsMath.VenueCharge(9, 500, 1800, 3000).Should().Be(3000);
        EventsMath.VenueCharge(30, 500, 1800, 3000).Should().Be(6000);
    }

    [Fact]
    public void Bookings_clash_within_the_set_up_buffer()
    {
        var day = new DateTimeOffset(2027, 2, 14, 0, 0, 0, TimeSpan.Zero);
        EventsMath.Clash(day.AddHours(10), day.AddHours(14), day.AddHours(14.5), day.AddHours(18), 60).Should().BeTrue();
        EventsMath.Clash(day.AddHours(10), day.AddHours(14), day.AddHours(14.5), day.AddHours(18), 30).Should().BeFalse();
        EventsMath.Clash(day.AddHours(16), day.AddHours(20), day.AddHours(10), day.AddHours(14), 60).Should().BeFalse();
    }
}
