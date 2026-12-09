using System.Globalization;

namespace Osampim.Modules.Hr.Services;

/// <summary>The pure rules of HR and payroll: Ghana PAYE bands, SSNIT, proration, working days, lateness and overtime, loan deductions.</summary>
public static class HrMath
{
    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public sealed record Band(decimal Width, decimal Rate);

    /// <summary>
    /// Parses monthly PAYE bands "490:0,110:5,130:10,3166.67:17.5,16000:25,30520:30,*:35" (width of each band in cedis : rate %; "*" = everything above).
    /// The default is the GRA monthly table in force from January 2024.
    /// </summary>
    public static IReadOnlyList<Band> ParseBands(string? text)
    {
        var src = string.IsNullOrWhiteSpace(text) ? DefaultBands : text;
        var bands = new List<Band>();
        foreach (var part in src.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split(':', StringSplitOptions.TrimEntries);
            if (kv.Length != 2 || !decimal.TryParse(kv[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var rate)) throw new FormatException($"Bad PAYE band \"{part}\".");
            var width = kv[0] == "*" ? decimal.MaxValue : decimal.Parse(kv[0], NumberStyles.Number, CultureInfo.InvariantCulture);
            bands.Add(new Band(width, rate));
        }
        return bands;
    }

    public const string DefaultBands = "490:0,110:5,130:10,3166.67:17.5,16000:25,30520:30,*:35";

    /// <summary>Monthly PAYE on chargeable income through the graduated bands.</summary>
    public static decimal Paye(decimal chargeable, IReadOnlyList<Band> bands)
    {
        if (chargeable <= 0) return 0;
        decimal tax = 0, left = chargeable;
        foreach (var b in bands)
        {
            var slice = Math.Min(left, b.Width);
            tax += slice * b.Rate / 100m;
            left -= slice;
            if (left <= 0) break;
        }
        return R2(tax);
    }

    /// <summary>Working days between two dates inclusive, skipping non-working weekdays and public holidays.</summary>
    public static int WorkingDays(DateOnly from, DateOnly to, ISet<DayOfWeek> workDays, ISet<DateOnly> holidays)
    {
        var n = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
            if (workDays.Contains(d.DayOfWeek) && !holidays.Contains(d)) n++;
        return n;
    }

    public static ISet<DayOfWeek> ParseWorkDays(string? text)
    {
        var set = new HashSet<DayOfWeek>();
        foreach (var p in (string.IsNullOrWhiteSpace(text) ? "Mon,Tue,Wed,Thu,Fri" : text).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            foreach (var d in Enum.GetValues<DayOfWeek>())
                if (d.ToString().StartsWith(p, StringComparison.OrdinalIgnoreCase)) set.Add(d);
        return set.Count == 0 ? new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday } : set;
    }

    /// <summary>Share of the month an employee was employed (by calendar days), for joiners and leavers.</summary>
    public static decimal EmployedFraction(int year, int month, DateOnly hire, DateOnly? end)
    {
        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var from = hire > first ? hire : first;
        var to = end is { } e && e < last ? e : last;
        if (to < from) return 0;
        return (decimal)(to.DayNumber - from.DayNumber + 1) / (last.DayNumber - first.DayNumber + 1);
    }

    /// <summary>Minutes late against the rostered start (0 within the grace period).</summary>
    public static int LateMinutes(DateTime clockInLocal, TimeOnly shiftStart, int graceMinutes)
    {
        var start = clockInLocal.Date + shiftStart.ToTimeSpan();
        var late = (int)Math.Floor((clockInLocal - start).TotalMinutes);
        return late > graceMinutes ? late : 0;
    }

    /// <summary>Minutes late against a rostered start date-time (0 within the grace period; early arrivals are not late).</summary>
    public static int LateMinutesFrom(DateTime clockInLocal, DateTime shiftStartLocal, int graceMinutes)
    {
        var late = (int)Math.Floor((clockInLocal - shiftStartLocal).TotalMinutes);
        return late > graceMinutes ? late : 0;
    }

    /// <summary>Scheduled end of a shift starting on a date (overnight shifts end the next day).</summary>
    public static DateTime ShiftEnd(DateOnly date, TimeOnly start, TimeOnly end) =>
        date.ToDateTime(end).AddDays(end <= start ? 1 : 0);

    /// <summary>Worked minutes less break, and overtime beyond the shift end (whole minutes beyond the grace).</summary>
    public static (int Worked, int Overtime) Worked(DateTime inLocal, DateTime outLocal, int breakMinutes, DateTime? shiftEndLocal, int graceMinutes)
    {
        var worked = Math.Max(0, (int)Math.Floor((outLocal - inLocal).TotalMinutes) - breakMinutes);
        var over = 0;
        if (shiftEndLocal is { } se)
        {
            var beyond = (int)Math.Floor((outLocal - se).TotalMinutes);
            over = beyond > graceMinutes ? beyond : 0;
        }
        return (worked, over);
    }

    public sealed record PayItem(string Code, string Name, bool Earning, bool Taxable, decimal Amount, decimal Percent);
    public sealed record LoanDue(Guid LoanId, string Name, decimal Instalment, decimal Balance);
    public sealed record PayInput(decimal MonthlyBasic, decimal HourlyRate, bool Casual, decimal EmployedFraction, int WorkingDaysInMonth, decimal UnpaidLeaveDays,
        decimal HoursWorked, decimal ApprovedOvertimeHours, IReadOnlyList<PayItem> Items, IReadOnlyList<LoanDue> Loans, decimal MealCharges, bool SsnitExempt, bool NonResident);
    public sealed record PayRules(decimal SsnitEmployeePercent, decimal SsnitEmployerPercent, IReadOnlyList<Band> Bands, decimal NonResidentPercent, decimal MonthlyHours, decimal OvertimeMultiplier);
    public sealed record PayLine(string Kind, string Code, string Name, decimal Amount, Guid? LoanId = null);
    public sealed record PayResult(decimal Basic, decimal Allowances, decimal Overtime, decimal Gross, decimal SsnitBase, decimal SsnitEmployee, decimal SsnitEmployer, decimal Taxable,
        decimal Paye, decimal Loans, decimal Other, decimal Net, IReadOnlyList<PayLine> Lines);

    /// <summary>
    /// One employee's month. Basic is prorated for days employed and reduced for unpaid leave (by working days); casual staff are paid hours × rate.
    /// SSNIT is on basic; chargeable income is taxable earnings less employee SSNIT; PAYE through the bands (flat for non-residents).
    /// Loan instalments never take more than the balance, and deductions never take net pay below zero (loans are cut first).
    /// </summary>
    public static PayResult Calculate(PayInput i, PayRules r)
    {
        var lines = new List<PayLine>();
        decimal basic;
        if (i.Casual) basic = R2(i.HoursWorked * i.HourlyRate);
        else
        {
            basic = R2(i.MonthlyBasic * i.EmployedFraction);
            if (i.UnpaidLeaveDays > 0 && i.WorkingDaysInMonth > 0) basic = Math.Max(0, R2(basic - i.MonthlyBasic / i.WorkingDaysInMonth * i.UnpaidLeaveDays));
        }
        lines.Add(new PayLine("Earning", "BASIC", i.Casual ? $"Hours worked ({i.HoursWorked:0.##} h)" : "Basic salary", basic));
        decimal allowances = 0, taxableAllowances = 0;
        foreach (var it in i.Items.Where(x => x.Earning))
        {
            var amt = R2((it.Amount + (i.Casual ? 0 : i.MonthlyBasic * it.Percent / 100m)) * (i.Casual ? 1 : i.EmployedFraction));
            if (amt == 0) continue;
            allowances += amt; if (it.Taxable) taxableAllowances += amt;
            lines.Add(new PayLine("Earning", it.Code, it.Name, amt));
        }
        var hourly = i.Casual ? i.HourlyRate : (r.MonthlyHours > 0 ? i.MonthlyBasic / r.MonthlyHours : 0);
        var overtime = R2(i.ApprovedOvertimeHours * hourly * r.OvertimeMultiplier);
        if (overtime > 0) lines.Add(new PayLine("Earning", "OT", $"Overtime ({i.ApprovedOvertimeHours:0.##} h × {r.OvertimeMultiplier:0.##})", overtime));
        var gross = basic + allowances + overtime;

        var ssnitBase = i.SsnitExempt ? 0 : basic;
        var ssnitEe = R2(ssnitBase * r.SsnitEmployeePercent / 100m);
        var ssnitEr = R2(ssnitBase * r.SsnitEmployerPercent / 100m);
        if (ssnitEe > 0) lines.Add(new PayLine("Statutory", "SSNIT", $"SSNIT employee {r.SsnitEmployeePercent:0.##}%", ssnitEe));
        var taxable = Math.Max(0, basic + taxableAllowances + overtime - ssnitEe);
        var paye = i.NonResident ? R2(taxable * r.NonResidentPercent / 100m) : Paye(taxable, r.Bands);
        if (paye > 0) lines.Add(new PayLine("Statutory", "PAYE", "Income tax (PAYE)", paye));

        var room = gross - ssnitEe - paye;
        decimal other = 0;
        foreach (var it in i.Items.Where(x => !x.Earning))
        {
            var amt = Math.Min(Math.Max(0, room), R2(it.Amount + i.MonthlyBasic * it.Percent / 100m));
            if (amt <= 0) continue;
            other += amt; room -= amt;
            lines.Add(new PayLine("Deduction", it.Code, it.Name, amt));
        }
        if (i.MealCharges > 0)
        {
            var amt = Math.Min(Math.Max(0, room), R2(i.MealCharges));
            if (amt > 0) { other += amt; room -= amt; lines.Add(new PayLine("Deduction", "MEALS", "Staff meals beyond allowance", amt)); }
        }
        decimal loans = 0;
        foreach (var l in i.Loans)
        {
            var amt = Math.Min(Math.Max(0, room), Math.Min(l.Instalment, l.Balance));
            amt = R2(amt);
            if (amt <= 0) continue;
            loans += amt; room -= amt;
            lines.Add(new PayLine("Deduction", "LOAN", l.Name, amt, l.LoanId));
        }
        if (ssnitEr > 0) lines.Add(new PayLine("Employer", "SSNIT-ER", $"SSNIT employer {r.SsnitEmployerPercent:0.##}%", ssnitEr));
        var net = R2(gross - ssnitEe - paye - other - loans);
        return new PayResult(basic, allowances, overtime, gross, ssnitBase, ssnitEe, ssnitEr, taxable, paye, loans, other, net, lines);
    }

    /// <summary>Pairs biometric punches per employee and day: first punch is in, last is out (a lone punch is an open clock-in).</summary>
    public static IReadOnlyList<(string Employee, DateTime In, DateTime? Out)> PairPunches(IEnumerable<(string Employee, DateTime At)> punches) =>
        punches.GroupBy(p => (p.Employee, p.At.Date)).Select(g =>
        {
            var times = g.Select(x => x.At).OrderBy(x => x).ToList();
            return (g.Key.Employee, times[0], times.Count > 1 && (times[^1] - times[0]).TotalMinutes >= 1 ? times[^1] : (DateTime?)null);
        }).OrderBy(x => x.Employee).ThenBy(x => x.Item2).ToList();

    // ================= Sprint 4.4: staff portal =================

    /// <summary>Why a swap or cover cannot be asked for, given both people's shifts that day (null = off), or null when it can.</summary>
    public static string? SwapProblem(Domain.SwapKind kind, Guid? mine, Guid? theirs) => kind switch
    {
        Domain.SwapKind.Swap when mine is null => "You are off that day; ask a colleague to cover instead.",
        Domain.SwapKind.Swap when theirs is null => "Your colleague is off that day; ask them to cover instead.",
        Domain.SwapKind.Swap when mine == theirs => "You are both on the same shift that day.",
        Domain.SwapKind.Cover when mine is null => "You are not rostered that day.",
        Domain.SwapKind.Cover when theirs is not null => "Your colleague is already working that day; ask for a swap instead.",
        _ => null
    };

    /// <summary>The shifts each person has after the swap: exchanged, or for a cover the colleague takes the shift and the requester is off.</summary>
    public static (Guid? Requester, Guid? Colleague) SwapResult(Domain.SwapKind kind, Guid? mine, Guid? theirs) =>
        kind == Domain.SwapKind.Swap ? (theirs, mine) : (null, mine);

    /// <summary>What a details change would change, in words (fields left blank, or equal to what is on file, change nothing).</summary>
    public static IReadOnlyList<string> ProfileChanges(Domain.Employee e, Domain.ProfileChange c)
    {
        var list = new List<string>();
        void Check(string label, string? now, string? asked) { if (asked is not null && !string.Equals(now?.Trim(), asked.Trim(), StringComparison.Ordinal)) list.Add($"{label}: {(string.IsNullOrWhiteSpace(now) ? "—" : now)} → {asked}"); }
        Check("Phone", e.Phone, c.Phone); Check("E-mail", e.Email, c.Email); Check("Address", e.Address, c.Address); Check("Emergency contact", e.EmergencyContact, c.EmergencyContact);
        Check("Bank", e.BankName, c.BankName); Check("Account number", e.BankAccount, c.BankAccount); Check("Mobile money number", e.MomoNumber, c.MomoNumber);
        Check("Paid by", e.PayMethod.ToString(), c.PayMethod);
        return list;
    }
}
