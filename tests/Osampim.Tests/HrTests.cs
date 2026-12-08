using FluentAssertions;
using Osampim.Modules.Hr;
using Osampim.Modules.Hr.Services;

namespace Osampim.Tests;

public class HrTests
{
    private static readonly HrMath.PayRules Rules = new(5.5m, 13m, HrMath.ParseBands(null), 25m, 176m, 1.5m);
    private static HrMath.PayInput Input(decimal basic, decimal fraction = 1m, decimal unpaid = 0, decimal otHours = 0, bool casual = false, decimal hours = 0, decimal rate = 0,
        HrMath.PayItem[]? items = null, HrMath.LoanDue[]? loans = null, decimal meals = 0, bool exempt = false, bool nonResident = false) =>
        new(basic, rate, casual, fraction, 22, unpaid, hours, otHours, items ?? Array.Empty<HrMath.PayItem>(), loans ?? Array.Empty<HrMath.LoanDue>(), meals, exempt, nonResident);

    [Fact]
    public void Paye_follows_the_GRA_monthly_bands()
    {
        var b = HrMath.ParseBands(null);
        HrMath.Paye(490m, b).Should().Be(0m);
        HrMath.Paye(600m, b).Should().Be(5.5m);
        HrMath.Paye(3000m, b).Should().Be(415.75m);
        HrMath.Paye(10000m, b).Should().Be(2098.50m);
        HrMath.Paye(60000m, b).Should().Be(HrMath.R2(5.5m + 13m + 3166.67m * 0.175m + 16000m * 0.25m + 30520m * 0.30m + (60000m - 50416.67m) * 0.35m));
        HrMath.Paye(1000m, HrMath.ParseBands("1000:0,*:10")).Should().Be(0m);
    }

    [Fact]
    public void Payslip_takes_ssnit_on_basic_then_paye_on_taxable_pay()
    {
        var r = HrMath.Calculate(Input(4000m, items: new[] { new HrMath.PayItem("TRANS", "Transport", true, true, 300m, 0), new HrMath.PayItem("WELF", "Welfare", false, false, 50m, 0) }), Rules);
        r.Gross.Should().Be(4300m);
        r.SsnitEmployee.Should().Be(220m);
        r.SsnitEmployer.Should().Be(520m);
        r.Taxable.Should().Be(4080m);
        r.Paye.Should().Be(618.50m);                                           // 5.5 + 13 + 554.17 + 183.33 × 25%
        r.Other.Should().Be(50m);
        r.Net.Should().Be(3411.50m);
    }

    [Fact]
    public void Joiners_unpaid_leave_overtime_and_casual_staff()
    {
        HrMath.EmployedFraction(2026, 11, new DateOnly(2026, 11, 16), null).Should().Be(0.5m);
        HrMath.EmployedFraction(2026, 11, new DateOnly(2020, 1, 1), new DateOnly(2026, 11, 10)).Should().Be(10m / 30m);
        HrMath.EmployedFraction(2026, 11, new DateOnly(2026, 12, 1), null).Should().Be(0m);
        HrMath.Calculate(Input(2200m, unpaid: 2), Rules).Basic.Should().Be(2000m);              // 2200 / 22 working days × 2
        HrMath.Calculate(Input(1760m, otHours: 4), Rules).Overtime.Should().Be(60m);            // 1760/176 = 10/h × 1.5 × 4
        var c = HrMath.Calculate(Input(0, casual: true, hours: 80, rate: 15m), Rules);
        c.Basic.Should().Be(1200m);
        c.SsnitEmployee.Should().Be(66m);
        HrMath.Calculate(Input(3000m, exempt: true), Rules).SsnitEmployee.Should().Be(0m);
        HrMath.Calculate(Input(3000m, nonResident: true), Rules).Paye.Should().Be(HrMath.R2((3000m - 165m) * 0.25m));
    }

    [Fact]
    public void Loans_and_meals_never_take_net_pay_below_zero()
    {
        var loan = Guid.NewGuid();
        var r = HrMath.Calculate(Input(1000m, loans: new[] { new HrMath.LoanDue(loan, "Loan LN-1", 5000m, 5000m) }, meals: 50m), Rules);
        r.Net.Should().Be(0m);
        r.Loans.Should().Be(1000m - 55m - r.Paye - 50m);
        var small = HrMath.Calculate(Input(3000m, loans: new[] { new HrMath.LoanDue(loan, "Loan LN-1", 500m, 120m) }), Rules);
        small.Loans.Should().Be(120m);
        small.Lines.Single(l => l.Code == "LOAN").LoanId.Should().Be(loan);
    }

    [Fact]
    public void Working_days_skip_weekends_and_holidays()
    {
        var wd = HrMath.ParseWorkDays("Mon,Tue,Wed,Thu,Fri");
        var hol = new HashSet<DateOnly> { new(2026, 12, 25) };
        HrMath.WorkingDays(new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 27), wd, hol).Should().Be(4);
        HrMath.WorkingDays(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), HrMath.ParseWorkDays("Mon,Tue,Wed,Thu,Fri,Sat"), new HashSet<DateOnly>()).Should().Be(27);
    }

    [Fact]
    public void Lateness_and_overtime_against_the_shift_with_grace()
    {
        var day = new DateTime(2026, 12, 8);
        HrMath.LateMinutesFrom(day.AddHours(6).AddMinutes(8), day.AddHours(6), 10).Should().Be(0);
        HrMath.LateMinutesFrom(day.AddHours(6).AddMinutes(25), day.AddHours(6), 10).Should().Be(25);
        HrMath.ShiftEnd(new DateOnly(2026, 12, 8), new TimeOnly(22, 0), new TimeOnly(6, 0)).Should().Be(new DateTime(2026, 12, 9, 6, 0, 0));
        var (worked, over) = HrMath.Worked(day.AddHours(6), day.AddHours(15), 30, day.AddHours(14), 10);
        worked.Should().Be(510);
        over.Should().Be(60);
        HrMath.Worked(day.AddHours(6), day.AddHours(14).AddMinutes(5), 30, day.AddHours(14), 10).Overtime.Should().Be(0);
    }

    [Fact]
    public void Biometric_punches_pair_first_and_last_of_the_day()
    {
        var d = new DateTime(2026, 12, 8);
        var pairs = HrMath.PairPunches(new[] { ("EMP-1", d.AddHours(6)), ("EMP-1", d.AddHours(10)), ("EMP-1", d.AddHours(14)), ("EMP-2", d.AddHours(7)) });
        pairs.Count.Should().Be(2);
        pairs[0].Out.Should().Be(d.AddHours(14));
        pairs[1].Out.Should().BeNull();
    }

    [Fact]
    public void Ghana_fixed_holidays_include_farmers_day_and_observed_days()
    {
        var h = HrSeeder.Fixed(2026).ToList();
        h.Contains((new DateOnly(2026, 12, 4), "Farmers' Day")).Should().BeTrue();          // first Friday of December
        h.Contains((new DateOnly(2026, 3, 6), "Independence Day")).Should().BeTrue();
        var y27 = HrSeeder.Fixed(2027).ToList();                                // 25 Dec 2027 is a Saturday, 26 a Sunday
        y27.Contains((new DateOnly(2027, 12, 27), "Christmas Day (observed)")).Should().BeTrue();
        y27.Contains((new DateOnly(2027, 12, 28), "Boxing Day (observed)")).Should().BeTrue();
    }
}
