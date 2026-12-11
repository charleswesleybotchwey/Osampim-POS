using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Hr.Domain;
using Osampim.Modules.Hr.Dtos;
using Osampim.Modules.Hr.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Hr.Services;

/// <summary>Employee records, their recurring pay items and clock-in credentials, plus HR setup (pay components, salary structures, shifts, holidays, leave types).</summary>
public sealed class EmployeeService
{
    private readonly HrDbContext _db;
    private readonly HrContext _ctx;
    private static readonly PasswordHasher<Employee> Hasher = new();

    public EmployeeService(HrDbContext db, HrContext ctx) { _db = db; _ctx = ctx; }

    public static string Name(Employee e) => $"{e.FirstName} {e.LastName}".Trim();
    public static bool PinMatches(Employee e, string pin) => e.PinHash is not null && Hasher.VerifyHashedPassword(e, e.PinHash, pin) != PasswordVerificationResult.Failed;
    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

    public async Task<HrSettingsDto> SettingsAsync(CancellationToken ct) => new(
        ((await _ctx.SettingAsync("procurement.departments", ct)) ?? "Kitchen,Bar,Housekeeping,Front Office,Maintenance,Administration")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        await _ctx.NumberAsync("hr.ssnit_employee_percent", 5.5m, ct), await _ctx.NumberAsync("hr.ssnit_employer_percent", 13m, ct),
        await _ctx.SettingAsync("hr.paye_bands", ct) ?? HrMath.DefaultBands, await _ctx.NumberAsync("hr.nonresident_paye_percent", 25m, ct),
        await _ctx.NumberAsync("hr.monthly_hours", 176m, ct), await _ctx.NumberAsync("hr.overtime_multiplier", 1.5m, ct), (int)await _ctx.NumberAsync("hr.late_grace_minutes", 10m, ct),
        await _ctx.SettingAsync("hr.work_days", ct) ?? "Mon,Tue,Wed,Thu,Fri", (int)await _ctx.NumberAsync("hr.staff_meals_per_day", 1m, ct),
        await _ctx.NumberAsync("hr.staff_meal_value", 25m, ct), (int)await _ctx.NumberAsync("hr.annual_leave_days", 15m, ct));

    // ================= employees =================

    public async Task<IReadOnlyList<EmployeeSummaryDto>> ListAsync(string? search, string? department, EmployeeStatus? status, CancellationToken ct)
    {
        var q = _db.Employees.AsNoTracking().Where(e => e.CompanyId == _ctx.CompanyId);
        if (status is not null) q = q.Where(e => e.Status == status);
        if (!string.IsNullOrWhiteSpace(department)) q = q.Where(e => e.Department == department);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = $"%{search.Trim()}%";
            q = q.Where(e => EF.Functions.ILike(e.FirstName, s) || EF.Functions.ILike(e.LastName, s) || EF.Functions.ILike(e.Number, s) || EF.Functions.ILike(e.Position, s));
        }
        var list = await q.OrderBy(e => e.FirstName).ThenBy(e => e.LastName).Take(1000).ToListAsync(ct);
        var ids = list.Select(e => e.Id).ToList();
        var today = _ctx.Today;
        var onLeave = (await _db.Leave.AsNoTracking().Where(l => ids.Contains(l.EmployeeId) && l.Status == LeaveStatus.Approved && l.From <= today && l.To >= today)
            .Select(l => l.EmployeeId).ToListAsync(ct)).ToHashSet();
        var inNow = (await _db.Attendance.AsNoTracking().Where(a => ids.Contains(a.EmployeeId) && a.ClockOut == null && a.Date >= today.AddDays(-1))
            .Select(a => a.EmployeeId).ToListAsync(ct)).ToHashSet();
        return list.Select(e => Summary(e, onLeave.Contains(e.Id), inNow.Contains(e.Id))).ToList();
    }

    public static EmployeeSummaryDto Summary(Employee e, bool onLeave, bool clockedIn) =>
        new(e.Id, e.Number, Name(e), e.Department, e.Position, e.EmploymentType, e.Status, e.Phone, e.HireDate, e.PinHash is not null, e.UserId, onLeave, clockedIn);

    public async Task<Result<EmployeeDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var e = await _db.Employees.AsNoTracking().Include(x => x.PayItems).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        return e is null ? Error.NotFound("Employee") : await ToDtoAsync(e, ct);
    }

    public async Task<EmployeeDto> ToDtoAsync(Employee e, CancellationToken ct)
    {
        var comps = await _db.Components.AsNoTracking().Where(c => c.CompanyId == e.CompanyId).ToDictionaryAsync(c => c.Id, ct);
        var user = e.UserId is { } uid ? (await _ctx.NamesAsync(new[] { uid }, ct)).GetValueOrDefault(uid) : null;
        return new EmployeeDto(e.Id, e.Number, e.FirstName, e.LastName, e.OtherNames, e.Gender, e.DateOfBirth, e.Phone, e.Email, e.Address, e.EmergencyContact, e.GhanaCard, e.SsnitNumber,
            e.Department, e.Position, e.EmploymentType, e.Status, e.HireDate, e.EndDate, e.EndReason, e.BasicSalary, e.HourlyRate, e.PayMethod, e.BankName, e.BankAccount, e.MomoNumber,
            e.SsnitExempt, e.NonResident, e.AnnualLeaveDays, e.UserId, user, e.PinHash is not null, e.QrToken,
            e.PayItems.Where(i => comps.ContainsKey(i.ComponentId)).Select(i => new PayItemDto(i.ComponentId, comps[i.ComponentId].Code, comps[i.ComponentId].Name, comps[i.ComponentId].Kind, i.Amount, i.Percent)).ToList());
    }

    public async Task<Result<EmployeeDto>> SaveAsync(Guid? id, SaveEmployeeRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.FirstName) || string.IsNullOrWhiteSpace(r.LastName)) return Error.Validation("Enter the first and last name.");
        if (string.IsNullOrWhiteSpace(r.Department) || string.IsNullOrWhiteSpace(r.Position)) return Error.Validation("Enter the department and position.");
        if (r.BasicSalary < 0 || r.HourlyRate < 0) return Error.Validation("Pay cannot be negative.");
        if (r.EmploymentType == EmploymentType.Casual ? r.HourlyRate <= 0 : r.BasicSalary <= 0)
            return Error.Validation(r.EmploymentType == EmploymentType.Casual ? "Casual staff need an hourly rate." : "Enter the monthly basic salary.");
        if (r.PayMethod == PayMethod.Bank && (string.IsNullOrWhiteSpace(r.BankName) || string.IsNullOrWhiteSpace(r.BankAccount))) return Error.Validation("Enter the bank and account number.");
        if (r.PayMethod == PayMethod.MobileMoney && string.IsNullOrWhiteSpace(r.MomoNumber)) return Error.Validation("Enter the mobile money number.");
        var items = r.PayItems ?? new();
        var compIds = items.Select(i => i.ComponentId).Distinct().ToList();
        if (compIds.Count != items.Count) return Error.Validation("Each allowance or deduction once.");
        if (await _db.Components.CountAsync(c => c.CompanyId == _ctx.CompanyId && compIds.Contains(c.Id), ct) != compIds.Count) return Error.Validation("An allowance or deduction was not found.");
        if (items.Any(i => i.Amount < 0 || i.Percent < 0 || (i.Amount == 0 && i.Percent == 0))) return Error.Validation("Give each item an amount or a percentage of basic.");
        if (r.UserId is { } uid && await _db.Employees.AnyAsync(e => e.UserId == uid && e.Id != (id ?? Guid.Empty), ct)) return Error.Conflict("That login is already linked to another employee.");
        if (!string.IsNullOrWhiteSpace(r.GhanaCard) && await _db.Employees.AnyAsync(e => e.CompanyId == _ctx.CompanyId && e.GhanaCard == r.GhanaCard.Trim() && e.Id != (id ?? Guid.Empty), ct))
            return Error.Conflict("Another employee has that Ghana Card number.");

        Employee? e;
        if (id is null)
        {
            var branch = await _ctx.BranchAsync(ct);
            e = new Employee { CompanyId = _ctx.CompanyId, BranchId = branch, Number = await _ctx.Numbers.NextAsync(branch, "EMP", "EMP", ct), QrToken = NewToken(),
                AnnualLeaveDays = r.AnnualLeaveDays ?? (int)await _ctx.NumberAsync("hr.annual_leave_days", 15m, ct) };
            _db.Employees.Add(e);
        }
        else
        {
            e = await _db.Employees.Include(x => x.PayItems).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
            if (e is null) return Error.NotFound("Employee");
            _db.PayItems.RemoveRange(e.PayItems); e.PayItems.Clear();
            if (r.AnnualLeaveDays is { } d) e.AnnualLeaveDays = d;
        }
        e.FirstName = r.FirstName.Trim(); e.LastName = r.LastName.Trim(); e.OtherNames = r.OtherNames?.Trim(); e.Gender = r.Gender?.Trim(); e.DateOfBirth = r.DateOfBirth;
        e.Phone = r.Phone?.Trim(); e.Email = r.Email?.Trim(); e.Address = r.Address?.Trim(); e.EmergencyContact = r.EmergencyContact?.Trim();
        e.GhanaCard = string.IsNullOrWhiteSpace(r.GhanaCard) ? null : r.GhanaCard.Trim().ToUpperInvariant(); e.SsnitNumber = r.SsnitNumber?.Trim();
        e.Department = r.Department.Trim(); e.Position = r.Position.Trim(); e.EmploymentType = r.EmploymentType; e.HireDate = r.HireDate;
        e.BasicSalary = r.EmploymentType == EmploymentType.Casual ? 0 : r.BasicSalary; e.HourlyRate = r.HourlyRate; e.PayMethod = r.PayMethod;
        e.BankName = r.BankName?.Trim(); e.BankAccount = r.BankAccount?.Trim(); e.MomoNumber = r.MomoNumber?.Trim(); e.SsnitExempt = r.SsnitExempt; e.NonResident = r.NonResident; e.UserId = r.UserId;
        foreach (var i in items)
        {
            var item = new EmployeePayItem { Employee = e, EmployeeId = e.Id, ComponentId = i.ComponentId, Amount = i.Amount, Percent = i.Percent };
            e.PayItems.Add(item); _db.PayItems.Add(item);
        }
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(e, ct);
    }

    public async Task<Result<EmployeeDto>> SetPinAsync(Guid id, SetPinRequest r, CancellationToken ct)
    {
        if (r.Pin is null || r.Pin.Length is < 4 or > 8 || !r.Pin.All(char.IsDigit)) return Error.Validation("The PIN is 4 to 8 digits.");
        var e = await _db.Employees.Include(x => x.PayItems).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (e is null) return Error.NotFound("Employee");
        e.PinHash = Hasher.HashPassword(e, r.Pin);
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(e, ct);
    }

    public async Task<Result<EmployeeDto>> NewBadgeAsync(Guid id, CancellationToken ct)
    {
        var e = await _db.Employees.Include(x => x.PayItems).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (e is null) return Error.NotFound("Employee");
        e.QrToken = NewToken();
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(e, ct);
    }

    public async Task<Result<EmployeeDto>> TerminateAsync(Guid id, TerminateRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why employment ended.");
        var e = await _db.Employees.Include(x => x.PayItems).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (e is null) return Error.NotFound("Employee");
        if (r.EndDate < e.HireDate) return Error.Validation("The end date is before the hire date.");
        e.Status = EmployeeStatus.Terminated; e.EndDate = r.EndDate; e.EndReason = r.Reason.Trim();
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(e, ct);
    }

    public async Task<Result<EmployeeDto>> ReinstateAsync(Guid id, CancellationToken ct)
    {
        var e = await _db.Employees.Include(x => x.PayItems).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (e is null) return Error.NotFound("Employee");
        e.Status = EmployeeStatus.Active; e.EndDate = null; e.EndReason = null;
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(e, ct);
    }

    public async Task<Result<EmployeeDto>> ApplyStructureAsync(Guid id, ApplyStructureRequest r, CancellationToken ct)
    {
        var s = await _db.Structures.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == r.StructureId && x.CompanyId == _ctx.CompanyId, ct);
        if (s is null) return Error.NotFound("Salary structure");
        var e = await _db.Employees.Include(x => x.PayItems).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (e is null) return Error.NotFound("Employee");
        if (e.EmploymentType == EmploymentType.Casual) return Error.Conflict("Casual staff are paid by the hour, not by a salary structure.");
        _db.PayItems.RemoveRange(e.PayItems); e.PayItems.Clear();
        e.BasicSalary = s.BasicSalary;
        foreach (var i in s.Items)
        {
            var item = new EmployeePayItem { Employee = e, EmployeeId = e.Id, ComponentId = i.ComponentId, Amount = i.Amount, Percent = i.Percent };
            e.PayItems.Add(item); _db.PayItems.Add(item);
        }
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(e, ct);
    }

    // ================= setup =================

    public async Task<IReadOnlyList<ComponentDto>> ComponentsAsync(CancellationToken ct) =>
        (await _db.Components.AsNoTracking().Where(c => c.CompanyId == _ctx.CompanyId).OrderBy(c => c.Kind).ThenBy(c => c.Name).ToListAsync(ct))
            .Select(c => new ComponentDto(c.Id, c.Code, c.Name, c.Kind, c.Taxable, c.IsActive)).ToList();

    public async Task<Result<ComponentDto>> SaveComponentAsync(Guid? id, SaveComponentRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the pay item.");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, r.Name, async c => c is "BASIC" or "OT" or "SSNIT" or "PAYE" or "LOAN" or "MEALS" or "SSNIT-ER" || await _db.Components.AnyAsync(x => x.CompanyId == _ctx.CompanyId && x.Code == c && x.Id != (id ?? Guid.Empty), ct));
        if (code is "BASIC" or "OT" or "SSNIT" or "PAYE" or "LOAN" or "MEALS" or "SSNIT-ER") return Error.Validation($"{code} is used by payroll itself.");
        if (await _db.Components.AnyAsync(c => c.CompanyId == _ctx.CompanyId && c.Code == code && c.Id != (id ?? Guid.Empty), ct)) return Error.Conflict($"Code {code} is taken.");
        PayComponent? c = id is { } cid ? await _db.Components.FirstOrDefaultAsync(x => x.Id == cid && x.CompanyId == _ctx.CompanyId, ct) : null;
        if (id is not null && c is null) return Error.NotFound("Pay component");
        if (c is null) { c = new PayComponent { CompanyId = _ctx.CompanyId }; _db.Components.Add(c); }
        else if (c.Kind != r.Kind && await _db.PayItems.AnyAsync(i => i.ComponentId == c.Id, ct)) return Error.Conflict("It is on employees' pay; its kind cannot change.");
        c.Code = code; c.Name = r.Name.Trim(); c.Kind = r.Kind; c.Taxable = r.Kind == ComponentKind.Earning && r.Taxable; c.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        return new ComponentDto(c.Id, c.Code, c.Name, c.Kind, c.Taxable, c.IsActive);
    }

    public async Task<IReadOnlyList<StructureDto>> StructuresAsync(CancellationToken ct)
    {
        var comps = await _db.Components.AsNoTracking().Where(c => c.CompanyId == _ctx.CompanyId).ToDictionaryAsync(c => c.Id, ct);
        var list = await _db.Structures.AsNoTracking().Include(s => s.Items).Where(s => s.CompanyId == _ctx.CompanyId).OrderBy(s => s.BasicSalary).ToListAsync(ct);
        return list.Select(s => new StructureDto(s.Id, s.Name, s.BasicSalary,
            s.Items.Where(i => comps.ContainsKey(i.ComponentId)).Select(i => new PayItemDto(i.ComponentId, comps[i.ComponentId].Code, comps[i.ComponentId].Name, comps[i.ComponentId].Kind, i.Amount, i.Percent)).ToList(), 0)).ToList();
    }

    public async Task<Result<StructureDto>> SaveStructureAsync(Guid? id, SaveStructureRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.BasicSalary <= 0) return Error.Validation("Enter a name and the basic salary.");
        var ids = (r.Items ?? new()).Select(i => i.ComponentId).Distinct().ToList();
        if (await _db.Components.CountAsync(c => c.CompanyId == _ctx.CompanyId && ids.Contains(c.Id), ct) != ids.Count || ids.Count != (r.Items ?? new()).Count)
            return Error.Validation("Each allowance or deduction once, from the list.");
        if (await _db.Structures.AnyAsync(s => s.CompanyId == _ctx.CompanyId && s.Name == r.Name.Trim() && s.Id != (id ?? Guid.Empty), ct)) return Error.Conflict("That name is taken.");
        SalaryStructure? s = id is { } sid ? await _db.Structures.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == sid && x.CompanyId == _ctx.CompanyId, ct) : null;
        if (id is not null && s is null) return Error.NotFound("Salary structure");
        if (s is null) { s = new SalaryStructure { CompanyId = _ctx.CompanyId }; _db.Structures.Add(s); }
        else { _db.StructureItems.RemoveRange(s.Items); s.Items.Clear(); }
        s.Name = r.Name.Trim(); s.BasicSalary = r.BasicSalary;
        foreach (var i in r.Items ?? new())
        {
            var item = new SalaryStructureItem { Structure = s, StructureId = s.Id, ComponentId = i.ComponentId, Amount = i.Amount, Percent = i.Percent };
            s.Items.Add(item); _db.StructureItems.Add(item);
        }
        await _db.SaveChangesAsync(ct);
        return (await StructuresAsync(ct)).First(x => x.Id == s.Id);
    }

    public async Task<IReadOnlyList<ShiftDto>> ShiftsAsync(CancellationToken ct) =>
        (await _db.Shifts.AsNoTracking().Where(s => s.CompanyId == _ctx.CompanyId).OrderBy(s => s.Start).ToListAsync(ct)).Select(ShiftDto).ToList();

    public static ShiftDto ShiftDto(ShiftType s) => new(s.Id, s.Code, s.Name, s.Start, s.End, s.BreakMinutes, s.Color, s.IsActive);

    public async Task<Result<ShiftDto>> SaveShiftAsync(Guid? id, SaveShiftRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the shift.");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, r.Name, c => _db.Shifts.AnyAsync(x => x.CompanyId == _ctx.CompanyId && x.Code == c && x.Id != (id ?? Guid.Empty), ct));
        if (r.Start == r.End) return Error.Validation("The shift must end at a different time from its start.");
        if (r.BreakMinutes < 0 || r.BreakMinutes > 240) return Error.Validation("Break is 0–240 minutes.");
        if (await _db.Shifts.AnyAsync(s => s.CompanyId == _ctx.CompanyId && s.Code == code && s.Id != (id ?? Guid.Empty), ct)) return Error.Conflict($"Code {code} is taken.");
        ShiftType? s = id is { } sid ? await _db.Shifts.FirstOrDefaultAsync(x => x.Id == sid && x.CompanyId == _ctx.CompanyId, ct) : null;
        if (id is not null && s is null) return Error.NotFound("Shift");
        if (s is null) { s = new ShiftType { CompanyId = _ctx.CompanyId }; _db.Shifts.Add(s); }
        s.Code = code; s.Name = r.Name.Trim(); s.Start = r.Start; s.End = r.End; s.BreakMinutes = r.BreakMinutes; s.Color = string.IsNullOrWhiteSpace(r.Color) ? "#64748b" : r.Color.Trim(); s.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        return ShiftDto(s);
    }

    public async Task<IReadOnlyList<HolidayDto>> HolidaysAsync(int year, CancellationToken ct) =>
        (await _db.Holidays.AsNoTracking().Where(h => h.CompanyId == _ctx.CompanyId && h.Date.Year == year).OrderBy(h => h.Date).ToListAsync(ct))
            .Select(h => new HolidayDto(h.Id, h.Date, h.Name)).ToList();

    public async Task<Result<HolidayDto>> AddHolidayAsync(SaveHolidayRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the holiday.");
        if (await _db.Holidays.AnyAsync(h => h.CompanyId == _ctx.CompanyId && h.Date == r.Date, ct)) return Error.Conflict($"{r.Date:d MMM yyyy} is already a holiday.");
        var h = new PublicHoliday { CompanyId = _ctx.CompanyId, Date = r.Date, Name = r.Name.Trim() };
        _db.Holidays.Add(h);
        await _db.SaveChangesAsync(ct);
        return new HolidayDto(h.Id, h.Date, h.Name);
    }

    public async Task<Result> DeleteHolidayAsync(Guid id, CancellationToken ct)
    {
        var h = await _db.Holidays.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (h is null) return Result.Failure(Error.NotFound("Holiday"));
        _db.Holidays.Remove(h);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<LeaveTypeDto>> LeaveTypesAsync(CancellationToken ct) =>
        (await _db.LeaveTypes.AsNoTracking().Where(t => t.CompanyId == _ctx.CompanyId).OrderBy(t => t.Name).ToListAsync(ct))
            .Select(t => new LeaveTypeDto(t.Id, t.Code, t.Name, t.DaysPerYear, t.Paid, t.CalendarDays, t.UsesEmployeeEntitlement, t.IsActive)).ToList();

    public async Task<Result<LeaveTypeDto>> SaveLeaveTypeAsync(Guid? id, SaveLeaveTypeRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.DaysPerYear < 0) return Error.Validation("Enter a name and the days per year.");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, r.Name, c => _db.LeaveTypes.AnyAsync(x => x.CompanyId == _ctx.CompanyId && x.Code == c && x.Id != (id ?? Guid.Empty), ct));
        if (await _db.LeaveTypes.AnyAsync(t => t.CompanyId == _ctx.CompanyId && t.Code == code && t.Id != (id ?? Guid.Empty), ct)) return Error.Conflict($"Code {code} is taken.");
        LeaveType? t = id is { } tid ? await _db.LeaveTypes.FirstOrDefaultAsync(x => x.Id == tid && x.CompanyId == _ctx.CompanyId, ct) : null;
        if (id is not null && t is null) return Error.NotFound("Leave type");
        if (t is null) { t = new LeaveType { CompanyId = _ctx.CompanyId }; _db.LeaveTypes.Add(t); }
        t.Code = code; t.Name = r.Name.Trim(); t.DaysPerYear = r.DaysPerYear; t.Paid = r.Paid; t.CalendarDays = r.CalendarDays; t.UsesEmployeeEntitlement = r.UsesEmployeeEntitlement; t.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        return new LeaveTypeDto(t.Id, t.Code, t.Name, t.DaysPerYear, t.Paid, t.CalendarDays, t.UsesEmployeeEntitlement, t.IsActive);
    }
}
