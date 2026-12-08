using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Hr.Domain;
using Osampim.Modules.Hr.Dtos;
using Osampim.Modules.Hr.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Hr.Services;

/// <summary>Monthly payroll (prepare → approve by someone else → pay), staff loans and advances, and staff meals.</summary>
public sealed class PayrollService
{
    private readonly HrDbContext _db;
    private readonly HrContext _ctx;
    private readonly IJournalPoster _journals;
    private readonly IPayablesGateway _accounts;

    public PayrollService(HrDbContext db, HrContext ctx, IJournalPoster journals, IPayablesGateway accounts) { _db = db; _ctx = ctx; _journals = journals; _accounts = accounts; }

    private async Task<Error?> MoneyAccountAsync(Guid id, CancellationToken ct) =>
        (await _accounts.AccountsAsync(ct)).Any(a => a.Id == id && a.SubType is "Cash" or "Bank" or "MobileMoney" or "PettyCash") ? null : Error.Validation("Pay from a cash, bank or mobile money account.");

    private static int Period(int year, int month) => year * 100 + month;

    // ================= loans =================

    public async Task<IReadOnlyList<LoanDto>> LoansAsync(LoanStatus? status, Guid? employeeId, CancellationToken ct)
    {
        var q = _db.Loans.AsNoTracking().Where(l => l.CompanyId == _ctx.CompanyId);
        if (status is not null) q = q.Where(l => l.Status == status);
        if (employeeId is not null) q = q.Where(l => l.EmployeeId == employeeId);
        return await LoanDtosAsync(await q.OrderByDescending(l => l.RequestedAt).Take(500).ToListAsync(ct), ct);
    }

    public async Task<IReadOnlyList<LoanDto>> LoanDtosAsync(IReadOnlyList<EmployeeLoan> list, CancellationToken ct)
    {
        var ids = list.Select(l => l.EmployeeId).Distinct().ToList();
        var emps = await _db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        return list.Select(l => new LoanDto(l.Id, l.Number, l.EmployeeId, emps.TryGetValue(l.EmployeeId, out var e) ? EmployeeService.Name(e) : "?", l.Kind, l.Amount, l.Instalment, l.Balance,
            l.StartPeriod, l.Reason, l.Status, l.RequestedAt, l.DecidedByName, l.DecidedAt, l.DecisionNote)).ToList();
    }

    /// <summary>An advance is recovered in one go; a loan in monthly instalments. Starts with the next unpaid payroll month unless given.</summary>
    public async Task<Result<LoanDto>> RequestLoanAsync(CreateLoanRequest r, Guid employeeId, CancellationToken ct)
    {
        if (await _db.Loans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == r.Id, ct) is { } done) return (await LoanDtosAsync(new[] { done }, ct))[0];
        var e = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == employeeId && x.CompanyId == _ctx.CompanyId, ct);
        if (e is null) return Error.NotFound("Employee");
        if (e.Status != EmployeeStatus.Active) return Error.Conflict($"{EmployeeService.Name(e)} is not an active employee.");
        if (r.Amount <= 0) return Error.Validation("Enter the amount.");
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Give a reason.");
        var instalment = r.Kind == LoanKind.Advance ? r.Amount : r.Instalment;
        if (instalment <= 0 || instalment > r.Amount) return Error.Validation("The monthly instalment must be more than zero and no more than the loan.");
        if (await _db.Loans.AnyAsync(l => l.EmployeeId == e.Id && l.Status == LoanStatus.Pending, ct)) return Error.Conflict($"{EmployeeService.Name(e)} already has a request waiting.");
        var today = _ctx.Today;
        var start = r.StartPeriod ?? Period(today.Year, today.Month);
        if (start / 100 < 2000 || start % 100 is < 1 or > 12) return Error.Validation("The first deduction month is not valid.");
        var branch = e.BranchId;
        var loan = new EmployeeLoan(r.Id)
        {
            CompanyId = e.CompanyId, BranchId = branch, Number = await _ctx.Numbers.NextAsync(branch, "LOAN", r.Kind == LoanKind.Advance ? "ADV" : "LN", ct), EmployeeId = e.Id, Kind = r.Kind,
            Amount = HrMath.R2(r.Amount), Instalment = HrMath.R2(instalment), Balance = 0, StartPeriod = start, Reason = r.Reason.Trim(), RequestedAt = _ctx.Now, RequestedBy = _ctx.UserId
        };
        _db.Loans.Add(loan);
        await _db.SaveChangesAsync(ct);
        return (await LoanDtosAsync(new[] { loan }, ct))[0];
    }

    /// <summary>Approval pays the money out (Dr staff loans with the employee as party / Cr cash, bank or MoMo); payroll then recovers it.</summary>
    public async Task<Result<LoanDto>> DecideLoanAsync(Guid id, DecideLoanRequest d, CancellationToken ct)
    {
        var l = await _db.Loans.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (l is null) return Error.NotFound("Loan");
        if (l.Status != LoanStatus.Pending) return Error.Conflict($"{l.Number} is {l.Status.ToString().ToLowerInvariant()}.");
        var e = await _db.Employees.AsNoTracking().FirstAsync(x => x.Id == l.EmployeeId, ct);
        if (l.RequestedBy == _ctx.UserId || (e.UserId is not null && e.UserId == _ctx.UserId)) return Error.Forbidden("Someone else must approve it.");
        if (!d.Approve)
        {
            if (string.IsNullOrWhiteSpace(d.Note)) return Error.Validation("Say why it is refused.");
            l.Status = LoanStatus.Rejected;
        }
        else
        {
            if (d.PaidFromAccountId is not { } from) return Error.Validation("Choose the account the money is paid from.");
            if (await MoneyAccountAsync(from, ct) is { } err) return err;
            l.JournalId = await _journals.PostAsync(new JournalPostRequest(l.CompanyId, l.BranchId, _ctx.Today, "StaffLoan", l.Id.ToString(), $"{(l.Kind == LoanKind.Advance ? "Salary advance" : "Staff loan")} {l.Number} · {EmployeeService.Name(e)}",
                new[]
                {
                    new JournalPostLine("staff_loans", null, l.Amount, 0, l.Reason, null, "Employee", e.Id, EmployeeService.Name(e)),
                    new JournalPostLine(null, from, 0, l.Amount, $"{l.Number} {EmployeeService.Name(e)}"),
                }, l.Number), ct);
            l.Status = LoanStatus.Active; l.Balance = l.Amount; l.PaidFromAccountId = from;
        }
        l.DecidedBy = _ctx.UserId; l.DecidedByName = await _ctx.UserNameAsync(ct); l.DecidedAt = _ctx.Now; l.DecisionNote = d.Note?.Trim();
        await _db.SaveChangesAsync(ct);
        return (await LoanDtosAsync(new[] { l }, ct))[0];
    }

    // ================= staff meals =================

    public async Task<IReadOnlyList<MealDto>> MealsAsync(DateOnly from, DateOnly to, Guid? employeeId, CancellationToken ct)
    {
        var q = _db.Meals.AsNoTracking().Where(m => m.CompanyId == _ctx.CompanyId && m.Date >= from && m.Date <= to);
        if (employeeId is not null) q = q.Where(m => m.EmployeeId == employeeId);
        var list = await q.OrderByDescending(m => m.RecordedAt).Take(2000).ToListAsync(ct);
        var ids = list.Select(m => m.EmployeeId).Distinct().ToList();
        var emps = await _db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        return list.Select(m => new MealDto(m.Id, m.EmployeeId, emps.TryGetValue(m.EmployeeId, out var e) ? EmployeeService.Name(e) : "?", m.Date, m.Meal, m.Value, m.Charged, m.Note, m.RecordedAt)).ToList();
    }

    /// <summary>Records a staff meal (by staff number or badge). Within the daily allowance it is free; beyond it, it is charged and recovered at payroll.</summary>
    public async Task<Result<MealDto>> RecordMealAsync(RecordMealRequest r, CancellationToken ct)
    {
        if (await _db.Meals.AsNoTracking().AnyAsync(m => m.Id == r.Id, ct)) return (await MealsAsync(DateOnly.MinValue, DateOnly.MaxValue, null, ct)).First(m => m.Id == r.Id);
        Employee? e = null;
        if (r.EmployeeId is { } id) e = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        else if (!string.IsNullOrWhiteSpace(r.QrToken)) { var t = r.QrToken.Trim().ToLowerInvariant(); e = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == _ctx.CompanyId && x.QrToken == t, ct); }
        else if (!string.IsNullOrWhiteSpace(r.EmployeeNumber)) { var n = r.EmployeeNumber.Trim().ToUpperInvariant(); e = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == _ctx.CompanyId && x.Number == n, ct); }
        if (e is null) return Error.NotFound("Employee");
        if (e.Status != EmployeeStatus.Active) return Error.Conflict($"{EmployeeService.Name(e)} is not an active employee.");
        var today = _ctx.Today;
        if (await _db.Meals.AnyAsync(m => m.EmployeeId == e.Id && m.Date == today && m.Meal == r.Meal, ct)) return Error.Conflict($"{EmployeeService.Name(e)} has already had {r.Meal.ToString().ToLowerInvariant()} today.");
        var allowance = (int)await _ctx.NumberAsync("hr.staff_meals_per_day", 1m, ct);
        var had = await _db.Meals.CountAsync(m => m.EmployeeId == e.Id && m.Date == today, ct);
        var meal = new StaffMeal(r.Id) { CompanyId = e.CompanyId, EmployeeId = e.Id, Date = today, Meal = r.Meal, Value = await _ctx.NumberAsync("hr.staff_meal_value", 25m, ct),
            Charged = had >= allowance, Note = r.Note?.Trim(), RecordedAt = _ctx.Now, RecordedBy = _ctx.UserId };
        _db.Meals.Add(meal);
        await _db.SaveChangesAsync(ct);
        return new MealDto(meal.Id, e.Id, EmployeeService.Name(e), meal.Date, meal.Meal, meal.Value, meal.Charged, meal.Note, meal.RecordedAt);
    }

    // ================= payroll =================

    public async Task<IReadOnlyList<PayrollRunDto>> RunsAsync(int? year, CancellationToken ct)
    {
        var q = _db.Runs.AsNoTracking().Where(r => r.CompanyId == _ctx.CompanyId);
        if (year is not null) q = q.Where(r => r.Year == year);
        return (await q.OrderByDescending(r => r.Year).ThenByDescending(r => r.Month).ToListAsync(ct)).Select(r => RunDto(r, Array.Empty<PayslipDto>())).ToList();
    }

    public async Task<Result<PayrollRunDto>> RunAsync(Guid id, CancellationToken ct)
    {
        var r = await _db.Runs.AsNoTracking().Include(x => x.Payslips).ThenInclude(p => p.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        return r is null ? Error.NotFound("Payroll") : RunDto(r, r.Payslips.OrderBy(p => p.Department).ThenBy(p => p.EmployeeName).Select(p => SlipDto(p, r)).ToList());
    }

    private static PayrollRunDto RunDto(PayrollRun r, IReadOnlyList<PayslipDto> slips) => new(r.Id, r.Year, r.Month, r.Status, r.Headcount, r.Gross, r.SsnitEmployee, r.SsnitEmployer, r.Paye,
        r.LoanDeductions, r.OtherDeductions, r.Net, r.PreparedAt, r.PreparedBy, r.PreparedByName, r.ApprovedByName, r.ApprovedAt, r.PaidAt, r.PaidByName, r.JournalId, slips);

    public static PayslipDto SlipDto(Payslip p, PayrollRun r) => new(p.Id, r.Id, r.Year, r.Month, r.Status, p.EmployeeId, p.EmployeeNumber, p.EmployeeName, p.Department, p.Position,
        p.SsnitNumber, p.GhanaCard, p.PayMethod, p.PayTo, p.Basic, p.Allowances, p.Overtime, p.Gross, p.SsnitBase, p.SsnitEmployee, p.SsnitEmployer, p.TaxableIncome, p.Paye,
        p.LoanDeductions, p.OtherDeductions, p.Net, p.DaysPaid, p.UnpaidLeaveDays, p.OvertimeHours, p.HoursWorked,
        p.Lines.OrderBy(l => l.SortOrder).Select(l => new PayslipLineDto(l.Kind, l.Code, l.Name, l.Amount)).ToList());

    /// <summary>
    /// Prepares (or recalculates) the month's draft for the branch from employees, pay items, unpaid leave, clocked hours and approved overtime, charged meals and loans.
    /// Nothing outside the draft changes until it is approved.
    /// </summary>
    public async Task<Result<PayrollRunDto>> PrepareAsync(PrepareRunRequest req, CancellationToken ct)
    {
        if (req.Year is < 2000 or > 2100 || req.Month is < 1 or > 12) return Error.Validation("Choose the month.");
        var branch = await _ctx.BranchAsync(ct);
        var first = new DateOnly(req.Year, req.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        if (first > _ctx.Today.AddDays(31)) return Error.Validation("That month is too far ahead.");
        var run = await _db.Runs.Include(x => x.Payslips).ThenInclude(p => p.Lines).FirstOrDefaultAsync(x => x.BranchId == branch && x.Year == req.Year && x.Month == req.Month, ct);
        if (run is not null && run.Status != PayrollStatus.Draft) return Error.Conflict($"Payroll for {first:MMMM yyyy} is already {run.Status.ToString().ToLowerInvariant()}.");
        if (run is null) { run = new PayrollRun(Guid.NewGuid()) { CompanyId = _ctx.CompanyId, BranchId = branch, Year = req.Year, Month = req.Month }; _db.Runs.Add(run); }
        else { _db.Payslips.RemoveRange(run.Payslips); run.Payslips.Clear(); }

        var rules = await _ctx.PayRulesAsync(ct);
        var workDays = await _ctx.WorkDaysAsync(ct);
        var holidays = (await _db.Holidays.AsNoTracking().Where(h => h.CompanyId == _ctx.CompanyId && h.Date >= first && h.Date <= last).Select(h => h.Date).ToListAsync(ct)).ToHashSet();
        var workingDays = HrMath.WorkingDays(first, last, workDays, holidays);
        var emps = await _db.Employees.AsNoTracking().Include(e => e.PayItems)
            .Where(e => e.CompanyId == _ctx.CompanyId && e.BranchId == branch && e.Status != EmployeeStatus.Suspended && e.HireDate <= last && (e.EndDate == null || e.EndDate >= first))
            .OrderBy(e => e.Department).ThenBy(e => e.FirstName).ToListAsync(ct);
        var ids = emps.Select(e => e.Id).ToList();
        var comps = await _db.Components.AsNoTracking().Where(c => c.CompanyId == _ctx.CompanyId && c.IsActive).ToDictionaryAsync(c => c.Id, ct);
        var unpaidTypes = (await _db.LeaveTypes.AsNoTracking().Where(t => t.CompanyId == _ctx.CompanyId && !t.Paid).Select(t => t.Id).ToListAsync(ct)).ToHashSet();
        var unpaid = await _db.Leave.AsNoTracking().Where(l => ids.Contains(l.EmployeeId) && l.Status == LeaveStatus.Approved && unpaidTypes.Contains(l.LeaveTypeId) && l.From <= last && l.To >= first).ToListAsync(ct);
        var attendance = await _db.Attendance.AsNoTracking().Where(a => ids.Contains(a.EmployeeId) && a.Date >= first && a.Date <= last && a.ClockOut != null).ToListAsync(ct);
        var meals = await _db.Meals.AsNoTracking().Where(m => ids.Contains(m.EmployeeId) && m.Date >= first && m.Date <= last && m.Charged).ToListAsync(ct);
        var period = Period(req.Year, req.Month);
        var loans = await _db.Loans.AsNoTracking().Where(l => ids.Contains(l.EmployeeId) && l.Status == LoanStatus.Active && l.Balance > 0 && l.StartPeriod <= period).OrderBy(l => l.RequestedAt).ToListAsync(ct);

        foreach (var e in emps)
        {
            var unpaidDays = unpaid.Where(l => l.EmployeeId == e.Id).Sum(l => HrMath.WorkingDays(l.From < first ? first : l.From, l.To > last ? last : l.To, workDays, holidays));
            var mine = attendance.Where(a => a.EmployeeId == e.Id).ToList();
            var input = new HrMath.PayInput(e.BasicSalary, e.HourlyRate, e.EmploymentType == EmploymentType.Casual, HrMath.EmployedFraction(req.Year, req.Month, e.HireDate, e.EndDate), workingDays,
                unpaidDays, Math.Round(mine.Sum(a => a.WorkedMinutes) / 60m, 2), Math.Round(mine.Where(a => a.OvertimeApproved).Sum(a => a.OvertimeMinutes) / 60m, 2),
                e.PayItems.Where(i => comps.ContainsKey(i.ComponentId)).Select(i => new HrMath.PayItem(comps[i.ComponentId].Code, comps[i.ComponentId].Name, comps[i.ComponentId].Kind == ComponentKind.Earning,
                    comps[i.ComponentId].Taxable, i.Amount, i.Percent)).ToList(),
                loans.Where(l => l.EmployeeId == e.Id).Select(l => new HrMath.LoanDue(l.Id, $"{(l.Kind == LoanKind.Advance ? "Advance" : "Loan")} {l.Number}", l.Instalment, l.Balance)).ToList(),
                meals.Where(m => m.EmployeeId == e.Id).Sum(m => m.Value), e.SsnitExempt, e.NonResident);
            var res = HrMath.Calculate(input, rules);
            var slip = new Payslip
            {
                Run = run, RunId = run.Id, EmployeeId = e.Id, EmployeeNumber = e.Number, EmployeeName = EmployeeService.Name(e), Department = e.Department, Position = e.Position,
                SsnitNumber = e.SsnitNumber, GhanaCard = e.GhanaCard, PayMethod = e.PayMethod,
                PayTo = e.PayMethod switch { PayMethod.Bank => $"{e.BankName} {e.BankAccount}".Trim(), PayMethod.MobileMoney => e.MomoNumber, _ => "Cash" },
                Basic = res.Basic, Allowances = res.Allowances, Overtime = res.Overtime, Gross = res.Gross, SsnitBase = res.SsnitBase, SsnitEmployee = res.SsnitEmployee, SsnitEmployer = res.SsnitEmployer,
                TaxableIncome = res.Taxable, Paye = res.Paye, LoanDeductions = res.Loans, OtherDeductions = res.Other, Net = res.Net,
                DaysPaid = Math.Round(input.EmployedFraction * workingDays - unpaidDays, 1), UnpaidLeaveDays = unpaidDays, OvertimeHours = input.ApprovedOvertimeHours, HoursWorked = input.HoursWorked
            };
            var i = 0;
            foreach (var l in res.Lines) slip.Lines.Add(new PayslipLine { Payslip = slip, PayslipId = slip.Id, Kind = l.Kind, Code = l.Code, Name = l.Name, Amount = l.Amount, LoanId = l.LoanId, SortOrder = i++ });
            run.Payslips.Add(slip); _db.Payslips.Add(slip);
        }
        run.Headcount = run.Payslips.Count;
        run.Gross = run.Payslips.Sum(p => p.Gross); run.SsnitEmployee = run.Payslips.Sum(p => p.SsnitEmployee); run.SsnitEmployer = run.Payslips.Sum(p => p.SsnitEmployer);
        run.Paye = run.Payslips.Sum(p => p.Paye); run.LoanDeductions = run.Payslips.Sum(p => p.LoanDeductions); run.OtherDeductions = run.Payslips.Sum(p => p.OtherDeductions);
        run.Net = run.Payslips.Sum(p => p.Net);
        run.PreparedAt = _ctx.Now; run.PreparedBy = _ctx.UserId; run.PreparedByName = await _ctx.UserNameAsync(ct);
        await _db.SaveChangesAsync(ct);
        return await RunAsync(run.Id, ct);
    }

    /// <summary>
    /// Approval (not by whoever prepared it) locks the month, recovers loan instalments and posts: Dr salaries (gross) and employer SSNIT;
    /// Cr SSNIT payable (both shares), PAYE payable, staff loans, other deductions, staff meal recoveries and net pay owed.
    /// </summary>
    public async Task<Result<PayrollRunDto>> ApproveAsync(Guid id, CancellationToken ct)
    {
        var run = await _db.Runs.Include(x => x.Payslips).ThenInclude(p => p.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (run is null) return Error.NotFound("Payroll");
        if (run.Status != PayrollStatus.Draft) return Error.Conflict($"Payroll is already {run.Status.ToString().ToLowerInvariant()}.");
        if (run.PreparedBy == _ctx.UserId) return Error.Forbidden("Someone other than whoever prepared the payroll must approve it.");
        if (run.Headcount == 0) return Error.Validation("There is nobody on this payroll.");
        var loanLines = run.Payslips.SelectMany(p => p.Lines).Where(l => l.LoanId is not null).ToList();
        var loanIds = loanLines.Select(l => l.LoanId!.Value).Distinct().ToList();
        var loans = await _db.Loans.Where(l => loanIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        foreach (var l in loanLines)
        {
            var loan = loans[l.LoanId!.Value];
            if (loan.Status != LoanStatus.Active || loan.Balance + 0.004m < l.Amount) return Error.Conflict($"{loan.Number} changed since the payroll was prepared; prepare it again.");
            loan.Balance = HrMath.R2(loan.Balance - l.Amount);
            if (loan.Balance <= 0) { loan.Balance = 0; loan.Status = LoanStatus.Settled; }
        }
        var meals = run.Payslips.SelectMany(p => p.Lines).Where(l => l.Code == "MEALS").Sum(l => l.Amount);
        var other = run.OtherDeductions - meals;
        // Dated at month end, or today when approved before the month is out (so the payment that follows never comes before it).
        var monthEnd = new DateOnly(run.Year, run.Month, 1).AddMonths(1).AddDays(-1);
        if (monthEnd > _ctx.Today) monthEnd = _ctx.Today;
        var label = new DateOnly(run.Year, run.Month, 1).ToString("MMMM yyyy");
        var lines = new List<JournalPostLine>
        {
            new("salaries", null, run.Gross, 0, $"Gross pay {label}"),
            new("ssnit_employer", null, run.SsnitEmployer, 0, "Employer SSNIT"),
            new("ssnit_payable", null, 0, run.SsnitEmployee + run.SsnitEmployer, "SSNIT employee and employer"),
            new("paye_payable", null, 0, run.Paye, "PAYE"),
            new("payroll_deductions", null, 0, other, "Welfare, union and other deductions"),
            new("staff_meals", null, 0, meals, "Staff meals beyond allowance"),
            new("salaries_payable", null, 0, run.Net, $"Net pay {label}"),
        };
        foreach (var g in loanLines.GroupBy(l => l.LoanId!.Value))
        {
            var loan = loans[g.Key];
            var slip = run.Payslips.First(p => p.EmployeeId == loan.EmployeeId);
            lines.Add(new JournalPostLine("staff_loans", null, 0, g.Sum(x => x.Amount), $"{loan.Number} instalment", null, "Employee", slip.EmployeeId, slip.EmployeeName));
        }
        run.JournalId = await _journals.PostAsync(new JournalPostRequest(run.CompanyId, run.BranchId, monthEnd, "Payroll", run.Id.ToString(), $"Payroll {label}",
            lines.Where(l => l.Debit != 0 || l.Credit != 0).ToList()), ct);
        run.Status = PayrollStatus.Approved; run.ApprovedBy = _ctx.UserId; run.ApprovedByName = await _ctx.UserNameAsync(ct); run.ApprovedAt = _ctx.Now;
        await _db.SaveChangesAsync(ct);
        return await RunAsync(run.Id, ct);
    }

    /// <summary>Records the net pay as paid from a money account (Dr net pay owed / Cr cash, bank or MoMo).</summary>
    public async Task<Result<PayrollRunDto>> PayAsync(Guid id, PayRunRequest r, CancellationToken ct)
    {
        var run = await _db.Runs.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (run is null) return Error.NotFound("Payroll");
        if (run.Status == PayrollStatus.Paid) return await RunAsync(run.Id, ct);
        if (run.Status != PayrollStatus.Approved) return Error.Conflict("Approve the payroll before paying it.");
        if (await MoneyAccountAsync(r.PaidFromAccountId, ct) is { } err) return err;
        var label = new DateOnly(run.Year, run.Month, 1).ToString("MMMM yyyy");
        var payDate = r.Date ?? _ctx.Today;
        if (run.ApprovedAt is { } approved && payDate < DateOnly.FromDateTime(approved.UtcDateTime) && payDate < new DateOnly(run.Year, run.Month, 1))
            return Error.Validation("The payment date is before the payroll month.");
        run.PaymentJournalId = await _journals.PostAsync(new JournalPostRequest(run.CompanyId, run.BranchId, payDate, "PayrollPayment", run.Id.ToString(), $"Salaries paid {label}", new[]
        {
            new JournalPostLine("salaries_payable", null, run.Net, 0, $"Net pay {label}"),
            new JournalPostLine(null, r.PaidFromAccountId, 0, run.Net, $"Salaries {label}"),
        }), ct);
        run.Status = PayrollStatus.Paid; run.PaidAt = _ctx.Now; run.PaidByName = await _ctx.UserNameAsync(ct); run.PaidFromAccountId = r.PaidFromAccountId;
        await _db.SaveChangesAsync(ct);
        return await RunAsync(run.Id, ct);
    }

    public async Task<Result> DeleteDraftAsync(Guid id, CancellationToken ct)
    {
        var run = await _db.Runs.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (run is null) return Result.Failure(Error.NotFound("Payroll"));
        if (run.Status != PayrollStatus.Draft) return Result.Failure(Error.Conflict("Only a draft payroll can be deleted."));
        _db.Runs.Remove(run);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
