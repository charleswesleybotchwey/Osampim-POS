using FluentAssertions;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Accounting.Services;
using Osampim.Modules.Vendors.Domain;
using Osampim.Modules.Vendors.Services;
using Osampim.Shared.Abstractions;

namespace Osampim.Tests;

public class VendorsTests
{
    [Fact]
    public void Ten_percent_of_fifteen_thousand_leaves_the_vendor_thirteen_thousand_five_hundred()
    {
        // SRS example: a salon sells GH₵15,000 in the month; the hotel keeps 10%.
        var f = VendorMath.Compute(15000m, 0, 0, 0, 10m, 0, true, 0, 1m, 0, 0);
        f.Commission.Should().Be(1500m);
        f.Net.Should().Be(13500m);
    }

    [Fact]
    public void Commission_on_net_sales_leaves_out_tax_and_refunds()
    {
        var f = VendorMath.Compute(11800m, 1800m, 1180m, 180m, 10m, 0, true, 0, 1m, 0, 0);
        f.CollectedSales.Should().Be(10620m);
        f.CommissionBase.Should().Be(9000m);
        f.Commission.Should().Be(900m);
        f.Net.Should().Be(9720m);
        VendorMath.Compute(11800m, 1800m, 0, 0, 10m, 0, false, 0, 1m, 0, 0).Commission.Should().Be(1180m);
    }

    [Fact]
    public void Minimum_commission_rent_and_utilities_can_leave_the_vendor_owing()
    {
        // Quiet month: 10% of 2,000 is below the 500 minimum; rent 1,200, power 350, a 100 levy.
        var f = VendorMath.Compute(2000m, 0, 0, 0, 10m, 500m, true, 1200m, 1m, 350m, 100m);
        f.Commission.Should().Be(500m);
        f.Rent.Should().Be(1200m);
        f.Net.Should().Be(-150m);
    }

    [Fact]
    public void Rent_is_spread_by_period_and_prorated_by_days()
    {
        VendorMath.MonthlyRent(3600m, RentPeriod.Quarterly).Should().Be(1200m);
        VendorMath.MonthlyRent(24000m, RentPeriod.Annual).Should().Be(2000m);
        VendorMath.CoveredMonths(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 1, 1), null).Should().Be(1m);
        VendorMath.CoveredMonths(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 11, 16), null).Should().Be(0.5m);
        VendorMath.CoveredMonths(new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31), new DateOnly(2026, 1, 1), null).Should().Be(3m);
        VendorMath.CoveredMonths(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 1), null).Should().Be(0m);
        var f = VendorMath.Compute(0, 0, 0, 0, 0, 0, true, 1200m, 0.5m, 0, 0);
        f.Rent.Should().Be(600m);
        f.Net.Should().Be(-600m);
    }

    [Fact]
    public void Meter_units_handle_rollover()
    {
        VendorMath.Units(1200m, 1450m).Should().Be(250m);
        VendorMath.Units(99950m, 30m, 100000m).Should().Be(80m);
        var threw = false;
        try { VendorMath.Units(500m, 400m); } catch (ArgumentException) { threw = true; }
        threw.Should().BeTrue();
    }

    [Fact]
    public void Sales_in_a_vendor_outlet_are_held_for_the_vendor()
    {
        var lines = new List<JournalPostLine>
        {
            new("pay.Cash", null, 1180m, 0, null),
            new("revenue.sales", null, 0, 1000m, null),
            new("tax.VAT", null, 0, 150m, null),
            new("service_charge", null, 0, 30m, null),
        };
        var vendor = new VendorRef(Guid.NewGuid(), "Glow Salon");
        var moved = AccountingMath.ForVendor(lines, vendor);
        moved.Count.Should().Be(2);
        var held = moved.Single(l => l.AccountKey == "vendor_sales");
        held.Credit.Should().Be(1180m);
        held.PartyId.Should().Be(vendor.Id);
        moved.Sum(l => l.Debit).Should().Be(moved.Sum(l => l.Credit));
        AccountingMath.ForVendor(lines, null).Count.Should().Be(4);
    }
}
