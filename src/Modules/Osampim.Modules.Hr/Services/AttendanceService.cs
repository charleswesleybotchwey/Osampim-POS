using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Hr.Domain;
using Osampim.Modules.Hr.Dtos;
using Osampim.Modules.Hr.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Hr.Services;

/// <summary>Clocking in and out (PIN, QR badge, biometric import, manager edits), rosters by shift, lateness and overtime against the roster.</summary>
public sealed class AttendanceService
{
    private readonly HrDbContext _db;
    private readonly HrContext _ctx;

    public AttendanceService(HrDbContext db, HrContext ctx) { _db = db; _ctx = ctx; }

    // ================= clocking =================

    /// <summary>At a terminal: employee number + PIN, or a scanned badge. Clocks in, or out when a shift is open.</summary>
    public async Task<Result<ClockResultDto>> ClockAsync(ClockRequest r, CancellationToken ct)
    {
        Employee? e;
        ClockMethod method;
        if (!string.IsNullOrWhiteSpace(r.QrToken))
        {
            var token = r.QrToken.Trim().ToLowerInvariant();
            e = await _db.Employees.FirstOrDefaultAsync(x => x.CompanyId == _ctx.CompanyId && x.QrToken == token, ct);
            method = ClockMethod.Qr;
            if (e is null) return Error.NotFound("Badge");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(r.EmployeeNumber) || string.IsNullOrWhiteSpace(r.Pin)) return Error.Validation("Enter your staff number and PIN, or scan your badge.");
            var number = r.EmployeeNumber.Trim().ToUpperInvariant();
            e = await _db.Employees.FirstOrDefaultAsync(x => x.CompanyId == _ctx.CompanyId && x.Number == number, ct);
            method = ClockMethod.Pin;
            if (e is null || !EmployeeService.PinMatches(e, r.Pin.Trim())) return Error.Validation("Staff number or PIN is wrong.");
        }
        return await ToggleAsync(e, method, ct);
    }

    public async Task<Result<ClockResultDto>> ToggleAsync(Employee e, ClockMethod method, CancellationToken ct)
    {
        if (e.Status != EmployeeStatus.Active) return Error.Conflict($"{EmployeeService.Name(e)} is not an active employee.");
        var now = _ctx.Now;
        var open = await _db.Attendance.Where(a => a.EmployeeId == e.Id && a.ClockOut == null).OrderByDescending(a => a.ClockIn).FirstOrDefaultAsync(ct);
        if (open is not null && (now - open.ClockIn).TotalHours < 20)
        {
            if ((now - open.ClockIn).TotalMinutes < 1) return Error.Conflict($"{EmployeeService.Name(e)} has just clocked in.");
            var shift = open.ShiftTypeId is { } sid ? await _db.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid, ct) : null;
            await CloseAsync(open, now, shift, ct);
            await _db.SaveChangesAsync(ct);
            return new ClockResultDto(e.Id, EmployeeService.Name(e), "out", now, open.LateMinutes, open.WorkedMinutes, open.OvertimeMinutes, shift?.Name);
        }
        if (open is not null) open.Note = (open.Note + " No clock-out recorded.").Trim();   // forgotten clock-out; left open for a manager to fix
        var rec = await OpenAsync(e, now, method, ct);
        await _db.SaveChangesAsync(ct);
        var name = rec.ShiftTypeId is { } s2 ? (await _db.Shifts.AsNoTracking().FirstAsync(s => s.Id == s2, ct)).Name : null;
        return new ClockResultDto(e.Id, EmployeeService.Name(e), "in", now, rec.LateMinutes, 0, 0, name);
    }

    /// <summary>
    /// Sprint 5.3 — a punch from a time clock at its own time (it may arrive late from a clock that was offline). Within 20 hours of an open clock-in it
    /// clocks out; a punch inside a recorded shift, or within a minute of the last punch, is a repeat. Returns "in", "out" or "repeat"; not saved here.
    /// </summary>
    internal async Task<string> PunchAsync(Employee e, DateTimeOffset at, CancellationToken ct)
    {
        // The batch may hold earlier punches not saved yet: take whichever record is latest.
        var stored = await _db.Attendance.Where(a => a.EmployeeId == e.Id && a.ClockIn <= at.AddMinutes(1)).OrderByDescending(a => a.ClockIn).FirstOrDefaultAsync(ct);
        var pending = _db.Attendance.Local.Where(a => a.EmployeeId == e.Id && a.ClockIn <= at.AddMinutes(1)).OrderByDescending(a => a.ClockIn).FirstOrDefault();
        var last = pending is not null && (stored is null || pending.ClockIn >= stored.ClockIn) ? pending : stored;
        if (last is not null)
        {
            if (Math.Abs((at - last.ClockIn).TotalMinutes) < 1) return "repeat";
            if (last.ClockOut is null && (at - last.ClockIn).TotalHours < 20)
            {
                var shift = last.ShiftTypeId is { } sid ? await _db.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid, ct) : null;
                await CloseAsync(last, at, shift, ct);
                return "out";
            }
            if (last.ClockOut is { } o && at <= o.AddMinutes(1)) return "repeat";
            if (last.ClockOut is null) last.Note = (last.Note + " No clock-out recorded.").Trim();
        }
        await OpenAsync(e, at, ClockMethod.Biometric, ct);
        return "in";
    }

    private async Task<AttendanceRecord> OpenAsync(Employee e, DateTimeOffset at, ClockMethod method, CancellationToken ct, Guid? id = null)
    {
        var local = _ctx.Local(at);
        var date = DateOnly.FromDateTime(local);
        // An early arrival for tomorrow's shift or a night shift that started yesterday: take the rostered shift nearest the clock-in.
        var entries = await _db.Roster.AsNoTracking().Where(x => x.EmployeeId == e.Id && x.Date >= date.AddDays(-1) && x.Date <= date && x.ShiftTypeId != null).ToListAsync(ct);
        var shiftIds = entries.Select(x => x.ShiftTypeId!.Value).ToList();
        var shifts = await _db.Shifts.AsNoTracking().Where(s => shiftIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var best = entries.Select(x => (Entry: x, Shift: shifts[x.ShiftTypeId!.Value], Start: x.Date.ToDateTime(shifts[x.ShiftTypeId!.Value].Start)))
            .Where(x => local >= x.Start.AddHours(-3) && local <= HrMath.ShiftEnd(x.Entry.Date, x.Shift.Start, x.Shift.End))
            .OrderBy(x => Math.Abs((local - x.Start).TotalMinutes)).FirstOrDefault();
        var grace = (int)await _ctx.NumberAsync("hr.late_grace_minutes", 10m, ct);
        var rec = new AttendanceRecord(id ?? Guid.NewGuid())
        {
            CompanyId = e.CompanyId, BranchId = e.BranchId, EmployeeId = e.Id, Date = best.Entry?.Date ?? date, ClockIn = at, Method = method, ShiftTypeId = best.Shift?.Id,
            LateMinutes = best.Shift is null ? 0 : HrMath.LateMinutesFrom(local, best.Start, grace)
        };
        _db.Attendance.Add(rec);
        return rec;
    }

    private async Task CloseAsync(AttendanceRecord rec, DateTimeOffset at, ShiftType? shift, CancellationToken ct)
    {
        var grace = (int)await _ctx.NumberAsync("hr.late_grace_minutes", 10m, ct);
        rec.ClockOut = at;
        var end = shift is null ? (DateTime?)null : HrMath.ShiftEnd(rec.Date, shift.Start, shift.End);
        var (worked, over) = HrMath.Worked(_ctx.Local(rec.ClockIn), _ctx.Local(at), shift?.BreakMinutes ?? 0, end, grace);
        rec.WorkedMinutes = worked; rec.OvertimeMinutes = over;
    }

    /// <summary>Biometric device export: punches by staff number; pairs each day's first and last punch; days already recorded are skipped.</summary>
    public async Task<ImportResultDto> ImportAsync(ImportPunchesRequest r, CancellationToken ct)
    {
        var numbers = r.Punches.Select(p => p.EmployeeNumber.Trim().ToUpperInvariant()).Distinct().ToList();
        var employees = await _db.Employees.Where(e => e.CompanyId == _ctx.CompanyId && numbers.Contains(e.Number)).ToDictionaryAsync(e => e.Number, ct);
        var unknown = numbers.Where(n => !employees.ContainsKey(n)).ToList();
        var pairs = HrMath.PairPunches(r.Punches.Where(p => employees.ContainsKey(p.EmployeeNumber.Trim().ToUpperInvariant())).Select(p => (p.EmployeeNumber.Trim().ToUpperInvariant(), p.At)));
        int added = 0, skipped = 0;
        var shifts = await _db.Shifts.AsNoTracking().Where(s => s.CompanyId == _ctx.CompanyId).ToDictionaryAsync(s => s.Id, ct);
        foreach (var (num, inAt, outAt) in pairs)
        {
            var e = employees[num];
            var date = DateOnly.FromDateTime(inAt);
            if (await _db.Attendance.AnyAsync(a => a.EmployeeId == e.Id && a.Date == date, ct)) { skipped++; continue; }
            var rec = await OpenAsync(e, _ctx.FromLocal(inAt), ClockMethod.Biometric, ct);
            if (outAt is { } o) await CloseAsync(rec, _ctx.FromLocal(o), rec.ShiftTypeId is { } sid ? shifts.GetValueOrDefault(sid) : null, ct);
            added++;
        }
        await _db.SaveChangesAsync(ct);
        return new ImportResultDto(added, skipped, unknown);
    }

    // ================= records =================

    public async Task<IReadOnlyList<AttendanceDto>> ListAsync(DateOnly from, DateOnly to, Guid? employeeId, CancellationToken ct)
    {
        var q = _db.Attendance.AsNoTracking().Where(a => a.CompanyId == _ctx.CompanyId && a.Date >= from && a.Date <= to);
        if (employeeId is not null) q = q.Where(a => a.EmployeeId == employeeId);
        return await DtosAsync(await q.OrderByDescending(a => a.ClockIn).Take(2000).ToListAsync(ct), ct);
    }

    public async Task<IReadOnlyList<AttendanceDto>> DtosAsync(IReadOnlyList<AttendanceRecord> list, CancellationToken ct)
    {
        var ids = list.Select(a => a.EmployeeId).Distinct().ToList();
        var emps = await _db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var shifts = await _db.Shifts.AsNoTracking().Where(s => s.CompanyId == _ctx.CompanyId).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return list.Select(a => new AttendanceDto(a.Id, a.EmployeeId, emps.GetValueOrDefault(a.EmployeeId)?.Number ?? "?", emps.TryGetValue(a.EmployeeId, out var e) ? EmployeeService.Name(e) : "?",
            e?.Department ?? "", a.Date, a.ClockIn, a.ClockOut, a.Method, a.ShiftTypeId is { } s ? shifts.GetValueOrDefault(s) : null, a.LateMinutes, a.WorkedMinutes, a.OvertimeMinutes,
            a.OvertimeApproved, a.Note, a.EditReason)).ToList();
    }

    /// <summary>A manager adds a missed record or corrects one (with a reason); lateness and overtime are worked out again.</summary>
    public async Task<Result<AttendanceDto>> SaveAsync(SaveAttendanceRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why the record is entered or changed.");
        if (r.ClockOut is { } o && o <= r.ClockIn) return Error.Validation("Clock-out must be after clock-in.");
        if (r.ClockOut is { } o2 && (o2 - r.ClockIn).TotalHours > 24) return Error.Validation("A shift cannot be longer than 24 hours.");
        if (r.ClockIn > _ctx.Now.AddMinutes(5)) return Error.Validation("Clock-in is in the future.");
        var e = await _db.Employees.FirstOrDefaultAsync(x => x.Id == r.EmployeeId && x.CompanyId == _ctx.CompanyId, ct);
        if (e is null) return Error.NotFound("Employee");
        var rec = await _db.Attendance.FirstOrDefaultAsync(a => a.Id == r.Id, ct);
        if (rec is not null && rec.CompanyId != _ctx.CompanyId) return Error.NotFound("Attendance record");
        if (rec is not null && await LockedAsync(rec.Date, rec.BranchId, ct)) return Error.Conflict("That month's payroll is approved; attendance can no longer change.");
        if (rec is null)
        {
            rec = await OpenAsync(e, r.ClockIn, ClockMethod.Manual, ct, r.Id);
        }
        else
        {
            rec.ClockIn = r.ClockIn; rec.ClockOut = null; rec.Method = ClockMethod.Manual;
            var shift0 = rec.ShiftTypeId is { } s0 ? await _db.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == s0, ct) : null;
            rec.LateMinutes = shift0 is null ? 0 : HrMath.LateMinutesFrom(_ctx.Local(r.ClockIn), rec.Date.ToDateTime(shift0.Start), (int)await _ctx.NumberAsync("hr.late_grace_minutes", 10m, ct));
            rec.WorkedMinutes = 0; rec.OvertimeMinutes = 0; rec.OvertimeApproved = false;
        }
        if (await LockedAsync(rec.Date, e.BranchId, ct)) return Error.Conflict("That month's payroll is approved; attendance can no longer change.");
        if (r.ClockOut is { } outAt)
        {
            var shift = rec.ShiftTypeId is { } sid ? await _db.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid, ct) : null;
            await CloseAsync(rec, outAt, shift, ct);
        }
        rec.EditedBy = _ctx.UserId; rec.EditReason = r.Reason.Trim();
        await _db.SaveChangesAsync(ct);
        return (await DtosAsync(new[] { rec }, ct))[0];
    }

    public async Task<Result<AttendanceDto>> ApproveOvertimeAsync(Guid id, bool approve, CancellationToken ct)
    {
        var rec = await _db.Attendance.FirstOrDefaultAsync(a => a.Id == id && a.CompanyId == _ctx.CompanyId, ct);
        if (rec is null) return Error.NotFound("Attendance record");
        if (rec.OvertimeMinutes <= 0) return Error.Conflict("There is no overtime on this record.");
        if (await LockedAsync(rec.Date, rec.BranchId, ct)) return Error.Conflict("That month's payroll is approved.");
        rec.OvertimeApproved = approve;
        await _db.SaveChangesAsync(ct);
        return (await DtosAsync(new[] { rec }, ct))[0];
    }

    private Task<bool> LockedAsync(DateOnly date, Guid branchId, CancellationToken ct) =>
        _db.Runs.AnyAsync(r => r.BranchId == branchId && r.Year == date.Year && r.Month == date.Month && r.Status != PayrollStatus.Draft, ct);

    public async Task<IReadOnlyList<AttendanceSummaryDto>> SummaryAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var emps = await _db.Employees.AsNoTracking().Where(e => e.CompanyId == _ctx.CompanyId && e.Status != EmployeeStatus.Terminated).OrderBy(e => e.FirstName).ToListAsync(ct);
        var recs = await _db.Attendance.AsNoTracking().Where(a => a.CompanyId == _ctx.CompanyId && a.Date >= from && a.Date <= to).ToListAsync(ct);
        var roster = await _db.Roster.AsNoTracking().Where(r => r.CompanyId == _ctx.CompanyId && r.Date >= from && r.Date <= to && r.ShiftTypeId != null).ToListAsync(ct);
        var leave = await _db.Leave.AsNoTracking().Where(l => l.CompanyId == _ctx.CompanyId && l.Status == LeaveStatus.Approved && l.From <= to && l.To >= from).ToListAsync(ct);
        var today = _ctx.Today;
        return emps.Select(e =>
        {
            var mine = recs.Where(a => a.EmployeeId == e.Id).ToList();
            var days = mine.Select(a => a.Date).ToHashSet();
            var rostered = roster.Where(r => r.EmployeeId == e.Id).ToList();
            var absences = rostered.Count(r => r.Date < today && !days.Contains(r.Date) && !leave.Any(l => l.EmployeeId == e.Id && l.From <= r.Date && l.To >= r.Date));
            return new AttendanceSummaryDto(e.Id, e.Number, EmployeeService.Name(e), e.Department, days.Count, mine.Count(a => a.LateMinutes > 0), mine.Sum(a => a.LateMinutes),
                Math.Round(mine.Sum(a => a.WorkedMinutes) / 60m, 2), Math.Round(mine.Sum(a => a.OvertimeMinutes) / 60m, 2),
                Math.Round(mine.Where(a => a.OvertimeApproved).Sum(a => a.OvertimeMinutes) / 60m, 2), rostered.Count, absences);
        }).ToList();
    }

    // ================= roster =================

    public async Task<RosterDto> RosterAsync(DateOnly from, DateOnly to, string? department, CancellationToken ct)
    {
        if (to < from || to.DayNumber - from.DayNumber > 62) to = from.AddDays(6);
        var q = _db.Employees.AsNoTracking().Where(e => e.CompanyId == _ctx.CompanyId && e.Status == EmployeeStatus.Active);
        if (!string.IsNullOrWhiteSpace(department)) q = q.Where(e => e.Department == department);
        var emps = await q.OrderBy(e => e.Department).ThenBy(e => e.FirstName).ToListAsync(ct);
        var ids = emps.Select(e => e.Id).ToList();
        var cells = await _db.Roster.AsNoTracking().Where(r => ids.Contains(r.EmployeeId) && r.Date >= from && r.Date <= to).ToListAsync(ct);
        var leave = await _db.Leave.AsNoTracking().Where(l => ids.Contains(l.EmployeeId) && l.Status == LeaveStatus.Approved && l.From <= to && l.To >= from).ToListAsync(ct);
        var leaveCells = new List<RosterCellDto>();
        foreach (var l in leave)
            for (var d = l.From < from ? from : l.From; d <= (l.To > to ? to : l.To); d = d.AddDays(1)) leaveCells.Add(new RosterCellDto(l.EmployeeId, d, null, "Leave"));
        var holidays = await _db.Holidays.AsNoTracking().Where(h => h.CompanyId == _ctx.CompanyId && h.Date >= from && h.Date <= to).ToListAsync(ct);
        return new RosterDto(from, to, emps.Select(e => EmployeeService.Summary(e, false, false)).ToList(),
            cells.Select(c => new RosterCellDto(c.EmployeeId, c.Date, c.ShiftTypeId, c.Note)).ToList(), await ShiftsAsync(ct),
            holidays.Select(h => new HolidayDto(h.Id, h.Date, h.Name)).ToList(), leaveCells);
    }

    private async Task<IReadOnlyList<ShiftDto>> ShiftsAsync(CancellationToken ct) =>
        (await _db.Shifts.AsNoTracking().Where(s => s.CompanyId == _ctx.CompanyId && s.IsActive).OrderBy(s => s.Start).ToListAsync(ct)).Select(EmployeeService.ShiftDto).ToList();

    /// <summary>Sets cells (a shift, or off when ShiftTypeId is null; Clear removes the cell instead).</summary>
    public async Task<Result<int>> SaveRosterAsync(SaveRosterRequest r, CancellationToken ct)
    {
        var cells = r.Cells ?? new();
        var empIds = cells.Select(c => c.EmployeeId).Distinct().ToList();
        if (await _db.Employees.CountAsync(e => e.CompanyId == _ctx.CompanyId && empIds.Contains(e.Id), ct) != empIds.Count) return Error.Validation("An employee was not found.");
        var shiftIds = cells.Where(c => c.ShiftTypeId is not null).Select(c => c.ShiftTypeId!.Value).Distinct().ToList();
        if (await _db.Shifts.CountAsync(s => s.CompanyId == _ctx.CompanyId && shiftIds.Contains(s.Id), ct) != shiftIds.Count) return Error.Validation("A shift was not found.");
        var dates = cells.Select(c => c.Date).Distinct().ToList();
        var existing = await _db.Roster.Where(x => empIds.Contains(x.EmployeeId) && dates.Contains(x.Date)).ToListAsync(ct);
        foreach (var c in cells)
        {
            var cur = existing.FirstOrDefault(x => x.EmployeeId == c.EmployeeId && x.Date == c.Date);
            if (r.Clear) { if (cur is not null) _db.Roster.Remove(cur); continue; }
            if (cur is null) { cur = new RosterEntry { CompanyId = _ctx.CompanyId, EmployeeId = c.EmployeeId, Date = c.Date }; _db.Roster.Add(cur); existing.Add(cur); }
            cur.ShiftTypeId = c.ShiftTypeId; cur.Note = c.Note?.Trim();
        }
        await _db.SaveChangesAsync(ct);
        return cells.Count;
    }

    /// <summary>Copies one week's roster onto another week (overwriting it).</summary>
    public async Task<Result<int>> CopyWeekAsync(CopyRosterRequest r, CancellationToken ct)
    {
        var shift = r.ToWeek.DayNumber - r.FromWeek.DayNumber;
        if (shift == 0 || shift % 7 != 0) return Error.Validation("Copy whole weeks onto a different week.");
        var src = await _db.Roster.AsNoTracking().Where(x => x.CompanyId == _ctx.CompanyId && x.Date >= r.FromWeek && x.Date < r.FromWeek.AddDays(7)).ToListAsync(ct);
        var cells = src.Select(x => new RosterCellDto(x.EmployeeId, x.Date.AddDays(shift), x.ShiftTypeId, x.Note)).ToList();
        if (cells.Count == 0) return Error.Validation("The week to copy is empty.");
        return await SaveRosterAsync(new SaveRosterRequest(cells, false), ct);
    }
}
