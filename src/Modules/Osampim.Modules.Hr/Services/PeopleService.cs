using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Hr.Domain;
using Osampim.Modules.Hr.Dtos;
using Osampim.Modules.Hr.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Hr.Services;

/// <summary>Appraisals and the employee self-service portal (the signed-in user's own employee record).</summary>
public sealed class PeopleService
{
    private readonly HrDbContext _db;
    private readonly HrContext _ctx;
    private readonly EmployeeService _employees;
    private readonly AttendanceService _attendance;
    private readonly LeaveService _leave;
    private readonly PayrollService _payroll;

    public PeopleService(HrDbContext db, HrContext ctx, EmployeeService employees, AttendanceService attendance, LeaveService leave, PayrollService payroll)
    {
        _db = db; _ctx = ctx; _employees = employees; _attendance = attendance; _leave = leave; _payroll = payroll;
    }

    // ================= appraisals =================

    private static AppraisalDto Dto(Appraisal a, string employee) => new(a.Id, a.EmployeeId, employee, a.Period, a.Date, a.ReviewerName, a.OverallScore, a.Strengths, a.Improvements, a.Goals,
        a.Status, a.EmployeeComment, a.AcknowledgedAt, a.Scores.OrderBy(s => s.SortOrder).Select(s => new AppraisalScoreDto(s.Criterion, s.Score, s.Comment)).ToList());

    public async Task<IReadOnlyList<AppraisalDto>> AppraisalsAsync(Guid? employeeId, bool sharedOnly, CancellationToken ct)
    {
        var q = _db.Appraisals.AsNoTracking().Include(a => a.Scores).Where(a => a.CompanyId == _ctx.CompanyId);
        if (employeeId is not null) q = q.Where(a => a.EmployeeId == employeeId);
        if (sharedOnly) q = q.Where(a => a.Status != AppraisalStatus.Draft);
        var list = await q.OrderByDescending(a => a.Date).Take(500).ToListAsync(ct);
        var ids = list.Select(a => a.EmployeeId).Distinct().ToList();
        var emps = await _db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        return list.Select(a => Dto(a, emps.TryGetValue(a.EmployeeId, out var e) ? EmployeeService.Name(e) : "?")).ToList();
    }

    public async Task<Result<AppraisalDto>> SaveAppraisalAsync(Guid? id, SaveAppraisalRequest r, CancellationToken ct)
    {
        var e = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.EmployeeId && x.CompanyId == _ctx.CompanyId, ct);
        if (e is null) return Error.NotFound("Employee");
        if (e.UserId is not null && e.UserId == _ctx.UserId) return Error.Forbidden("You cannot appraise yourself.");
        if (string.IsNullOrWhiteSpace(r.Period)) return Error.Validation("Say which period it covers (e.g. 2026 mid-year).");
        var scores = (r.Scores ?? new()).Where(s => !string.IsNullOrWhiteSpace(s.Criterion)).ToList();
        if (scores.Count == 0 || scores.Any(s => s.Score is < 1 or > 5)) return Error.Validation("Score each criterion from 1 to 5.");
        Appraisal? a = id is { } aid ? await _db.Appraisals.Include(x => x.Scores).FirstOrDefaultAsync(x => x.Id == aid && x.CompanyId == _ctx.CompanyId, ct) : null;
        if (id is not null && a is null) return Error.NotFound("Appraisal");
        if (a is not null && a.Status != AppraisalStatus.Draft) return Error.Conflict("The appraisal has been shared with the employee; it can no longer change.");
        if (a is null) { a = new Appraisal { CompanyId = _ctx.CompanyId }; _db.Appraisals.Add(a); }
        else { _db.AppraisalScores.RemoveRange(a.Scores); a.Scores.Clear(); }
        a.EmployeeId = e.Id; a.Period = r.Period.Trim(); a.Date = r.Date ?? _ctx.Today; a.ReviewerId = _ctx.UserId; a.ReviewerName = await _ctx.UserNameAsync(ct);
        a.Strengths = r.Strengths?.Trim(); a.Improvements = r.Improvements?.Trim(); a.Goals = r.Goals?.Trim();
        var i = 0;
        foreach (var s in scores)
        {
            var row = new AppraisalScore { Appraisal = a, AppraisalId = a.Id, Criterion = s.Criterion.Trim(), Score = s.Score, Comment = s.Comment?.Trim(), SortOrder = i++ };
            a.Scores.Add(row); _db.AppraisalScores.Add(row);
        }
        a.OverallScore = Math.Round((decimal)scores.Average(s => s.Score), 2);
        await _db.SaveChangesAsync(ct);
        return Dto(a, EmployeeService.Name(e));
    }

    public async Task<Result<AppraisalDto>> ShareAppraisalAsync(Guid id, CancellationToken ct)
    {
        var a = await _db.Appraisals.Include(x => x.Scores).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (a is null) return Error.NotFound("Appraisal");
        if (a.Status == AppraisalStatus.Draft) a.Status = AppraisalStatus.Shared;
        await _db.SaveChangesAsync(ct);
        var e = await _db.Employees.AsNoTracking().FirstAsync(x => x.Id == a.EmployeeId, ct);
        return Dto(a, EmployeeService.Name(e));
    }

    // ================= self service =================

    internal async Task<Employee?> MeAsync(CancellationToken ct) =>
        _ctx.UserId is { } uid ? await _db.Employees.Include(e => e.PayItems).FirstOrDefaultAsync(e => e.UserId == uid && e.CompanyId == _ctx.CompanyId, ct) : null;

    internal static Error NotLinked => Error.NotFound("Your employee record (ask HR to link your login)");

    public async Task<Result<MeDto>> MeDtoAsync(CancellationToken ct)
    {
        var e = await MeAsync(ct);
        if (e is null) return NotLinked;
        var today = _ctx.Today;
        var leave = await _db.Leave.AsNoTracking().Where(l => l.EmployeeId == e.Id && l.From.Year >= today.Year - 1).OrderByDescending(l => l.From).Take(50).ToListAsync(ct);
        var att = await _db.Attendance.AsNoTracking().Where(a => a.EmployeeId == e.Id && a.Date >= today.AddDays(-31)).OrderByDescending(a => a.ClockIn).ToListAsync(ct);
        var roster = await _db.Roster.AsNoTracking().Where(r => r.EmployeeId == e.Id && r.Date >= today && r.Date <= today.AddDays(13)).OrderBy(r => r.Date).ToListAsync(ct);
        var runs = await _db.Runs.AsNoTracking().Where(r => r.CompanyId == e.CompanyId && r.Status != PayrollStatus.Draft).ToDictionaryAsync(r => r.Id, ct);
        var runIds = runs.Keys.ToList();
        var slips = await _db.Payslips.AsNoTracking().Include(p => p.Lines).Where(p => p.EmployeeId == e.Id && runIds.Contains(p.RunId)).ToListAsync(ct);
        var loans = await _db.Loans.AsNoTracking().Where(l => l.EmployeeId == e.Id).OrderByDescending(l => l.RequestedAt).ToListAsync(ct);
        var shifts = await _db.Shifts.AsNoTracking().Where(s => s.CompanyId == e.CompanyId).ToListAsync(ct);
        return new MeDto(await _employees.ToDtoAsync(e, ct), await _leave.BalancesAsync(e.Id, today.Year, ct), await _leave.DtosAsync(leave, ct), await _attendance.DtosAsync(att, ct),
            roster.Select(r => new RosterCellDto(r.EmployeeId, r.Date, r.ShiftTypeId, r.Note)).ToList(), shifts.Select(EmployeeService.ShiftDto).ToList(),
            slips.OrderByDescending(p => runs[p.RunId].Year * 100 + runs[p.RunId].Month).Select(p => PayrollService.SlipDto(p, runs[p.RunId])).ToList(),
            await _payroll.LoanDtosAsync(loans, ct), await AppraisalsAsync(e.Id, true, ct), att.Any(a => a.ClockOut == null && (_ctx.Now - a.ClockIn).TotalHours < 20));
    }

    public async Task<Result<ClockResultDto>> ClockAsync(CancellationToken ct)
    {
        var e = await MeAsync(ct);
        return e is null ? NotLinked : await _attendance.ToggleAsync(e, ClockMethod.Pin, ct);
    }

    public async Task<Result<LeaveRequestDto>> RequestLeaveAsync(CreateLeaveRequest r, CancellationToken ct)
    {
        var e = await MeAsync(ct);
        return e is null ? NotLinked : await _leave.RequestAsync(r, e.Id, ct);
    }

    public async Task<Result<LeaveRequestDto>> CancelLeaveAsync(Guid id, CancellationToken ct)
    {
        var e = await MeAsync(ct);
        return e is null ? NotLinked : await _leave.CancelAsync(id, e.Id, ct);
    }

    public async Task<Result<LoanDto>> RequestLoanAsync(CreateLoanRequest r, CancellationToken ct)
    {
        var e = await MeAsync(ct);
        return e is null ? NotLinked : await _payroll.RequestLoanAsync(r, e.Id, ct);
    }

    public async Task<Result<AppraisalDto>> AcknowledgeAsync(Guid id, AcknowledgeRequest r, CancellationToken ct)
    {
        var e = await MeAsync(ct);
        if (e is null) return NotLinked;
        var a = await _db.Appraisals.Include(x => x.Scores).FirstOrDefaultAsync(x => x.Id == id && x.EmployeeId == e.Id, ct);
        if (a is null || a.Status == AppraisalStatus.Draft) return Error.NotFound("Appraisal");
        if (a.Status == AppraisalStatus.Shared) { a.Status = AppraisalStatus.Acknowledged; a.AcknowledgedAt = _ctx.Now; a.EmployeeComment = r.Comment?.Trim(); }
        await _db.SaveChangesAsync(ct);
        return Dto(a, EmployeeService.Name(e));
    }
}
