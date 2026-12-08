using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Hr.Domain;
using Osampim.Modules.Hr.Dtos;
using Osampim.Modules.Hr.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Hr.Services;

/// <summary>Leave requests counted in working days (or calendar days for maternity), balances per type and year, approval by someone else.</summary>
public sealed class LeaveService
{
    private readonly HrDbContext _db;
    private readonly HrContext _ctx;

    public LeaveService(HrDbContext db, HrContext ctx) { _db = db; _ctx = ctx; }

    public async Task<IReadOnlyList<LeaveRequestDto>> ListAsync(LeaveStatus? status, Guid? employeeId, int? year, CancellationToken ct)
    {
        var q = _db.Leave.AsNoTracking().Where(l => l.CompanyId == _ctx.CompanyId);
        if (status is not null) q = q.Where(l => l.Status == status);
        if (employeeId is not null) q = q.Where(l => l.EmployeeId == employeeId);
        if (year is { } y) q = q.Where(l => l.From.Year == y || l.To.Year == y);
        return await DtosAsync(await q.OrderByDescending(l => l.From).Take(500).ToListAsync(ct), ct);
    }

    public async Task<IReadOnlyList<LeaveRequestDto>> DtosAsync(IReadOnlyList<LeaveRequest> list, CancellationToken ct)
    {
        var ids = list.Select(l => l.EmployeeId).Distinct().ToList();
        var emps = await _db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var types = await _db.LeaveTypes.AsNoTracking().Where(t => t.CompanyId == _ctx.CompanyId).ToDictionaryAsync(t => t.Id, ct);
        return list.Select(l => new LeaveRequestDto(l.Id, l.EmployeeId, emps.TryGetValue(l.EmployeeId, out var e) ? EmployeeService.Name(e) : "?", e?.Department ?? "", l.LeaveTypeId,
            types.GetValueOrDefault(l.LeaveTypeId)?.Name ?? "?", types.GetValueOrDefault(l.LeaveTypeId)?.Paid ?? true, l.From, l.To, l.Days, l.Reason, l.Status, l.RequestedAt,
            l.DecidedByName, l.DecidedAt, l.DecisionNote)).ToList();
    }

    public async Task<decimal> DaysAsync(LeaveType type, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (type.CalendarDays) return to.DayNumber - from.DayNumber + 1;
        var holidays = (await _db.Holidays.AsNoTracking().Where(h => h.CompanyId == _ctx.CompanyId && h.Date >= from && h.Date <= to).Select(h => h.Date).ToListAsync(ct)).ToHashSet();
        return HrMath.WorkingDays(from, to, await _ctx.WorkDaysAsync(ct), holidays);
    }

    public async Task<IReadOnlyList<LeaveBalanceDto>> BalancesAsync(Guid employeeId, int year, CancellationToken ct)
    {
        var e = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == employeeId && x.CompanyId == _ctx.CompanyId, ct);
        if (e is null) return Array.Empty<LeaveBalanceDto>();
        var types = await _db.LeaveTypes.AsNoTracking().Where(t => t.CompanyId == _ctx.CompanyId && t.IsActive).OrderBy(t => t.Name).ToListAsync(ct);
        var reqs = await _db.Leave.AsNoTracking().Where(l => l.EmployeeId == employeeId && l.From.Year == year && (l.Status == LeaveStatus.Approved || l.Status == LeaveStatus.Pending)).ToListAsync(ct);
        return types.Select(t =>
        {
            decimal entitlement = t.UsesEmployeeEntitlement ? e.AnnualLeaveDays : t.DaysPerYear;
            // A joiner during the year earns annual leave pro rata.
            if (t.UsesEmployeeEntitlement && e.HireDate.Year == year) entitlement = Math.Round(entitlement * (12 - e.HireDate.Month + 1) / 12m, 1);
            var taken = reqs.Where(r => r.LeaveTypeId == t.Id && r.Status == LeaveStatus.Approved).Sum(r => r.Days);
            var pending = reqs.Where(r => r.LeaveTypeId == t.Id && r.Status == LeaveStatus.Pending).Sum(r => r.Days);
            return new LeaveBalanceDto(t.Id, t.Code, t.Name, t.Paid, entitlement, taken, pending, t.DaysPerYear == 0 && !t.UsesEmployeeEntitlement ? 0 : entitlement - taken - pending);
        }).ToList();
    }

    /// <summary>Requests leave for an employee (or the signed-in one). Paid types cannot go beyond the year's balance; overlapping requests are refused.</summary>
    public async Task<Result<LeaveRequestDto>> RequestAsync(CreateLeaveRequest r, Guid employeeId, CancellationToken ct)
    {
        if (await _db.Leave.AsNoTracking().FirstOrDefaultAsync(l => l.Id == r.Id, ct) is { } done) return (await DtosAsync(new[] { done }, ct))[0];
        if (r.To < r.From) return Error.Validation("Leave ends before it starts.");
        if (r.From.Year != r.To.Year) return Error.Validation("Split leave that runs into the next year into two requests.");
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Give a reason.");
        var e = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == employeeId && x.CompanyId == _ctx.CompanyId, ct);
        if (e is null) return Error.NotFound("Employee");
        if (e.Status != EmployeeStatus.Active) return Error.Conflict($"{EmployeeService.Name(e)} is not an active employee.");
        var type = await _db.LeaveTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == r.LeaveTypeId && t.CompanyId == _ctx.CompanyId && t.IsActive, ct);
        if (type is null) return Error.NotFound("Leave type");
        if (await _db.Leave.AnyAsync(l => l.EmployeeId == e.Id && (l.Status == LeaveStatus.Pending || l.Status == LeaveStatus.Approved) && l.From <= r.To && l.To >= r.From, ct))
            return Error.Conflict("There is already leave for some of those days.");
        var days = await DaysAsync(type, r.From, r.To, ct);
        if (days <= 0) return Error.Validation("Those dates are all days off or public holidays.");
        if (type.DaysPerYear > 0 || type.UsesEmployeeEntitlement)
        {
            var bal = (await BalancesAsync(e.Id, r.From.Year, ct)).First(b => b.LeaveTypeId == type.Id);
            if (days > bal.Remaining) return Error.Validation($"{type.Name}: {days:0.#} days asked, {bal.Remaining:0.#} left for {r.From.Year}.");
        }
        var l = new LeaveRequest(r.Id) { CompanyId = e.CompanyId, EmployeeId = e.Id, LeaveTypeId = type.Id, From = r.From, To = r.To, Days = days, Reason = r.Reason.Trim(),
            RequestedAt = _ctx.Now, RequestedBy = _ctx.UserId };
        _db.Leave.Add(l);
        await _db.SaveChangesAsync(ct);
        return (await DtosAsync(new[] { l }, ct))[0];
    }

    public async Task<Result<LeaveRequestDto>> DecideAsync(Guid id, DecisionRequest d, CancellationToken ct)
    {
        var l = await _db.Leave.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (l is null) return Error.NotFound("Leave request");
        if (l.Status != LeaveStatus.Pending) return Error.Conflict($"The request is already {l.Status.ToString().ToLowerInvariant()}.");
        var emp = await _db.Employees.AsNoTracking().FirstAsync(e => e.Id == l.EmployeeId, ct);
        if (l.RequestedBy == _ctx.UserId || (emp.UserId is not null && emp.UserId == _ctx.UserId)) return Error.Forbidden("Someone else must approve your leave.");
        if (!d.Approve && string.IsNullOrWhiteSpace(d.Note)) return Error.Validation("Say why the leave is refused.");
        if (d.Approve && await _db.Runs.AnyAsync(r => r.BranchId == emp.BranchId && r.Status != PayrollStatus.Draft && ((r.Year == l.From.Year && r.Month == l.From.Month) || (r.Year == l.To.Year && r.Month == l.To.Month)), ct))
        {
            var type = await _db.LeaveTypes.AsNoTracking().FirstAsync(t => t.Id == l.LeaveTypeId, ct);
            if (!type.Paid) return Error.Conflict("Payroll for that month is already approved; unpaid leave can no longer be added to it.");
        }
        l.Status = d.Approve ? LeaveStatus.Approved : LeaveStatus.Rejected;
        l.DecidedBy = _ctx.UserId; l.DecidedByName = await _ctx.UserNameAsync(ct); l.DecidedAt = _ctx.Now; l.DecisionNote = d.Note?.Trim();
        await _db.SaveChangesAsync(ct);
        return (await DtosAsync(new[] { l }, ct))[0];
    }

    public async Task<Result<LeaveRequestDto>> CancelAsync(Guid id, Guid? asEmployee, CancellationToken ct)
    {
        var l = await _db.Leave.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (l is null || (asEmployee is not null && l.EmployeeId != asEmployee)) return Error.NotFound("Leave request");
        if (l.Status is LeaveStatus.Cancelled or LeaveStatus.Rejected) return Error.Conflict($"The request is already {l.Status.ToString().ToLowerInvariant()}.");
        if (l.Status == LeaveStatus.Approved && l.From <= _ctx.Today) return Error.Conflict("Leave that has started cannot be cancelled; ask HR to adjust it.");
        l.Status = LeaveStatus.Cancelled;
        await _db.SaveChangesAsync(ct);
        return (await DtosAsync(new[] { l }, ct))[0];
    }
}
