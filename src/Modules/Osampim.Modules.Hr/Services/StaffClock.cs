using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Hr.Domain;
using Osampim.Modules.Hr.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Hr.Services;

/// <summary>Sprint 5.3 — punches from biometric time clocks become clock-ins and clock-outs, with the same lateness and overtime rules as the clock-in screen.</summary>
public sealed class StaffClock : IStaffClock
{
    private readonly HrDbContext _db;
    private readonly AttendanceService _attendance;
    private readonly HrContext _ctx;
    public StaffClock(HrDbContext db, AttendanceService attendance, HrContext ctx) { _db = db; _attendance = attendance; _ctx = ctx; }

    public async Task<PunchOutcome> RecordAsync(Guid companyId, IReadOnlyList<DevicePunch> punches, CancellationToken ct)
    {
        var numbers = punches.Select(p => p.EmployeeNumber.Trim().ToUpperInvariant()).Distinct().ToList();
        var staff = await _db.Employees.Where(e => e.CompanyId == companyId && numbers.Contains(e.Number)).ToDictionaryAsync(e => e.Number, ct);
        var unknown = new SortedSet<string>();
        int recorded = 0, repeats = 0;
        foreach (var p in punches.OrderBy(p => p.LocalTime))
        {
            var num = p.EmployeeNumber.Trim().ToUpperInvariant();
            if (!staff.TryGetValue(num, out var e) || e.Status != EmployeeStatus.Active) { unknown.Add(num); continue; }
            if (await _attendance.PunchAsync(e, _ctx.FromLocal(p.LocalTime).ToUniversalTime(), ct) == "repeat") repeats++; else recorded++;
        }
        await _db.SaveChangesAsync(ct);
        return new PunchOutcome(recorded, repeats, unknown.ToList());
    }

    public async Task<IReadOnlyList<ClockStaff>> ActiveStaffAsync(Guid companyId, CancellationToken ct) =>
        (await _db.Employees.AsNoTracking().Where(e => e.CompanyId == companyId && e.Status == EmployeeStatus.Active)
            .Select(e => new { e.Number, e.FirstName, e.LastName, e.BranchId }).ToListAsync(ct))
        .Select(e => new ClockStaff(e.Number, $"{e.FirstName} {e.LastName}".Trim(), e.BranchId)).OrderBy(e => e.Number).ToList();
}
