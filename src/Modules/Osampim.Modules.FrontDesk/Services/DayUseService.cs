using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Dtos;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>The sums behind day use (no database).</summary>
public static class DayUseMath
{
    public static string State(DateTimeOffset due, DateTimeOffset? ended, DateTimeOffset? voided, DateTimeOffset now) =>
        voided is not null ? "Voided" : ended is not null ? "Ended" : now > due ? "Overdue" : "InUse";

    /// <summary>Minutes of paid time left (negative once it has run out), rounded away from zero so "0" only shows at the exact minute.</summary>
    public static int MinutesLeft(DateTimeOffset due, DateTimeOffset now)
    {
        var m = (due - now).TotalMinutes;
        return (int)(m >= 0 ? Math.Ceiling(m) : Math.Floor(m));
    }

    /// <summary>An extension starts when the paid time ends, or now if that has already passed (no free catch-up time).</summary>
    public static DateTimeOffset Extend(DateTimeOffset due, DateTimeOffset now, int hours) => (due > now ? due : now).AddHours(hours);

    public static string? PackageProblem(string? name, int hours, decimal price) =>
        string.IsNullOrWhiteSpace(name) || name.Trim().Length > 64 ? "Name the package, e.g. Short rest (3 hours)."
        : hours is < 1 or > 23 ? "A day use is for 1 to 23 hours. Longer stays are ordinary bookings."
        : price is <= 0 or > 1_000_000 ? "Enter the price." : null;
}

/// <summary>
/// Sprint 5.6 — day use: rooms let for a few hours, paid when the guest goes in. The room shows as occupied until the stay is ended,
/// then goes to housekeeping. The money joins the day's front-office ledger (room revenue with its taxes, and the payment) and the cashier report.
/// </summary>
public sealed class DayUseService
{
    private readonly FrontDeskDbContext _db;
    private readonly FrontDeskScope _scope;
    private readonly ReservationService _res;
    private readonly FrontOfficeService _office;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly ITaxDirectory _taxes;
    private readonly ISettingsReader _settings;
    private readonly INumberSequences _numbers;
    private readonly IUserDirectory _users;
    private readonly IGatewayCharges _gateway;

    public DayUseService(FrontDeskDbContext db, FrontDeskScope scope, ReservationService res, FrontOfficeService office, ICurrentUser user, IClock clock, ITaxDirectory taxes,
        ISettingsReader settings, INumberSequences numbers, IUserDirectory users, IGatewayCharges gateway)
    {
        _db = db; _scope = scope; _res = res; _office = office; _user = user; _clock = clock; _taxes = taxes; _settings = settings; _numbers = numbers; _users = users; _gateway = gateway;
    }

    private Guid CompanyId => _scope.CompanyId;
    private DateOnly Today => _res.Today;

    private async Task<bool> SettingAsync(Guid branch, string key, bool fallback, CancellationToken ct) =>
        await _settings.GetAsync(branch, key, ct) is { Length: > 0 } v ? string.Equals(v.Trim(), "true", StringComparison.OrdinalIgnoreCase) : fallback;

    private async Task<string> MyNameAsync(CancellationToken ct) =>
        _user.UserId is { } id ? (await _users.GetNamesAsync(new[] { id }, ct)).GetValueOrDefault(id) ?? _user.Username ?? "Unknown" : "System";

    // ================= packages =================

    public async Task<IReadOnlyList<DayUsePackageDto>> PackagesAsync(CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var types = await _db.RoomTypes.AsNoTracking().Where(t => t.CompanyId == CompanyId).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var list = await _db.DayUsePackages.AsNoTracking().Where(p => p.BranchId == branch).OrderBy(p => p.SortOrder).ThenBy(p => p.Hours).ThenBy(p => p.Name).ToListAsync(ct);
        return list.Select(p => Dto(p, types)).ToList();
    }

    public async Task<Result<DayUsePackageDto>> SavePackageAsync(Guid? id, SaveDayUsePackageRequest r, CancellationToken ct)
    {
        if (DayUseMath.PackageProblem(r.Name, r.Hours, r.Price) is { } problem) return Error.Validation(problem);
        var branch = await _scope.BranchIdAsync(ct);
        var types = await _db.RoomTypes.AsNoTracking().Where(t => t.CompanyId == CompanyId).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        if (r.RoomTypeId is { } rt && !types.ContainsKey(rt)) return Error.Validation("Choose one of this property's room types, or any room.");
        DayUsePackage? p;
        if (id is null) { p = new DayUsePackage { CompanyId = CompanyId, BranchId = branch }; _db.DayUsePackages.Add(p); }
        else if ((p = await _db.DayUsePackages.FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branch, ct)) is null) return Error.NotFound("Package");
        p.Name = r.Name.Trim(); p.Hours = r.Hours; p.Price = StayMath.R2(r.Price); p.RoomTypeId = r.RoomTypeId; p.IsActive = r.IsActive; p.SortOrder = r.SortOrder;
        await _db.SaveChangesAsync(ct);
        return Dto(p, types);
    }

    public async Task<Result> DeletePackageAsync(Guid id, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var p = await _db.DayUsePackages.FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branch, ct);
        if (p is null) return Result.Failure(Error.NotFound("Package"));
        _db.DayUsePackages.Remove(p);   // kept hidden for the audit trail; stays already sold carry the package's name and price
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    // ================= the board =================

    public async Task<DayUseBoardDto> BoardAsync(CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var biz = (await _office.BusinessDayAsync(branch, ct)).Date;
        var now = _clock.UtcNow;
        var open = await _db.DayUseStays.AsNoTracking().Include(s => s.Charges).Where(s => s.BranchId == branch && s.EndedAt == null && s.VoidedAt == null).OrderBy(s => s.DueAt).ToListAsync(ct);
        var todayIds = await _db.DayUseCharges.AsNoTracking().Where(c => c.BranchId == branch && c.BusinessDate == biz).Select(c => c.StayId).Distinct().ToListAsync(ct);
        var today = await _db.DayUseStays.AsNoTracking().Include(s => s.Charges).Where(s => todayIds.Contains(s.Id) && (s.EndedAt != null || s.VoidedAt != null)).OrderByDescending(s => s.StartedAt).ToListAsync(ct);
        var taken = await _db.DayUseCharges.AsNoTracking().Where(c => c.BranchId == branch && c.BusinessDate == biz && c.Stay.VoidedAt == null).SumAsync(c => (decimal?)c.Amount, ct) ?? 0m;
        var sold = await _db.DayUseStays.AsNoTracking().CountAsync(s => todayIds.Contains(s.Id) && s.VoidedAt == null, ct);

        var requireClean = await SettingAsync(branch, "frontdesk.checkin_requires_clean", true, ct);
        var types = await _db.RoomTypes.AsNoTracking().Where(t => t.CompanyId == CompanyId).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var rooms = await _db.Rooms.AsNoTracking().Where(r => r.BranchId == branch && r.IsActive && !r.IsOccupied).OrderBy(r => r.SortOrder).ThenBy(r => r.Number).ToListAsync(ct);
        var tomorrow = Today.AddDays(1);
        var blocked = await _db.RoomBlocks.AsNoTracking().Where(b => b.BranchId == branch && b.From < tomorrow && b.To > Today).Select(b => b.RoomId).ToListAsync(ct);
        var reserved = await _res.AssignedRoomIdsAsync(branch, Today, tomorrow, ct);
        var options = rooms.Select(r => new DayUseRoomDto(r.Id, r.Number, r.RoomTypeId, types.GetValueOrDefault(r.RoomTypeId) ?? "", r.Housekeeping,
            blocked.Contains(r.Id) ? "Out of order" : reserved.Contains(r.Id) ? "Reserved" : requireClean && r.Housekeeping == HousekeepingStatus.Dirty ? "Dirty" : null)).ToList();
        return new DayUseBoardDto(open.Select(s => Dto(s, now)).ToList(), today.Select(s => Dto(s, now)).ToList(), (await PackagesAsync(ct)).Where(p => p.IsActive).ToList(), options,
            StayMath.R2(taken), sold, await SettingAsync(branch, "frontdesk.require_id", true, ct));
    }

    // ================= start, extend, end, void =================

    public async Task<Result<DayUseDto>> StartAsync(StartDayUseRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        if (await _db.DayUseStays.AsNoTracking().Include(s => s.Charges).FirstOrDefaultAsync(s => s.Id == r.Id && s.BranchId == branch, ct) is { } done) return Dto(done, _clock.UtcNow);
        if (string.IsNullOrWhiteSpace(r.GuestName) || r.GuestName.Trim().Length > 128) return Error.Validation("Enter the guest's name.");
        if (!Enum.IsDefined(r.Method)) return Error.Validation("Choose how the guest paid.");
        if (await SettingAsync(branch, "frontdesk.require_id", true, ct) && string.IsNullOrWhiteSpace(r.IdNumber))
            return Error.Validation("Record the guest's ID document (Ghana Card, passport…) first.");
        if (r.Method == DepositMethod.MobileMoney && !await ManualMoMoAllowedAsync(branch, ct))
            return Error.Forbidden("Mobile money is taken with the payment prompt here. Recording it by hand needs a supervisor (payments.manual_verify).");
        var requireClean = await SettingAsync(branch, "frontdesk.checkin_requires_clean", true, ct);
        var taxes = await _taxes.GetActiveAsync(CompanyId, ct);
        var by = await MyNameAsync(ct);

        return await _res.LockedAsync<DayUseDto>(branch, async () =>
        {
            var biz = (await _office.BusinessDayAsync(branch, ct)).Date;
            var p = await _db.DayUsePackages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.PackageId && x.BranchId == branch && x.IsActive, ct);
            if (p is null) return Error.Validation("Choose a day-use package.");
            var room = await _db.Rooms.FirstOrDefaultAsync(x => x.Id == r.RoomId && x.BranchId == branch && x.IsActive, ct);
            if (room is null) return Error.Validation("Choose an active room.");
            if (p.RoomTypeId is { } only && only != room.RoomTypeId) return Error.Validation($"{p.Name} is not sold for room {room.Number}'s type.");
            if (room.IsOccupied) return Error.Conflict($"Room {room.Number} is occupied.");
            if (requireClean && room.Housekeeping == HousekeepingStatus.Dirty) return Error.Conflict($"Room {room.Number} is still dirty. Choose a clean room or ask housekeeping.");
            // Not a room that is out of order, or one already given to a booking arriving today.
            if (await _res.CheckRoomAsync(branch, room.Id, room.RoomTypeId, Today, Today.AddDays(1), null, ct) is { } err) return err;

            var now = _clock.UtcNow;
            var s = new DayUseStay(r.Id)
            {
                CompanyId = CompanyId, BranchId = branch, Number = await _numbers.NextAsync(branch, "DU", "DU", ct), RoomId = room.Id, RoomNumber = room.Number, PackageName = p.Name,
                GuestName = r.GuestName.Trim(), Phone = Clean(r.Phone, 32), IdNumber = Clean(r.IdNumber, 64), StartedAt = now, DueAt = now.AddHours(p.Hours), Total = p.Price, SoldByName = by,
                Note = Clean(r.Note, 256),
            };
            s.Charges.Add(Charge(s, branch, biz, p, taxes, r.Method, r.Reference, now, $"{p.Name} · room {room.Number}"));
            room.IsOccupied = true;
            _db.DayUseStays.Add(s);
            await _db.SaveChangesAsync(ct);
            return Dto(s, now);
        }, ct);
    }

    public async Task<Result<DayUseDto>> ExtendAsync(Guid id, ExtendDayUseRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        if (!Enum.IsDefined(r.Method)) return Error.Validation("Choose how the guest paid.");
        if (r.Method == DepositMethod.MobileMoney && !await ManualMoMoAllowedAsync(branch, ct))
            return Error.Forbidden("Mobile money is taken with the payment prompt here. Recording it by hand needs a supervisor (payments.manual_verify).");
        var taxes = await _taxes.GetActiveAsync(CompanyId, ct);
        return await _res.LockedAsync<DayUseDto>(branch, async () =>
        {
            var s = await _db.DayUseStays.Include(x => x.Charges).FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branch, ct);
            if (s is null) return Error.NotFound("Day use");
            var now = _clock.UtcNow;
            if (s.Charges.Any(c => c.Id == r.Id)) return Dto(s, now);
            if (s.EndedAt is not null || s.VoidedAt is not null) return Error.Conflict($"{s.Number} has ended. Start a new day use.");
            var p = await _db.DayUsePackages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.PackageId && x.BranchId == branch && x.IsActive, ct);
            if (p is null) return Error.Validation("Choose a day-use package.");
            var biz = (await _office.BusinessDayAsync(branch, ct)).Date;
            var c = Charge(s, branch, biz, p, taxes, r.Method, r.Reference, now, $"Extension: {p.Name} · room {s.RoomNumber}");
            c.Id = r.Id;
            _db.DayUseCharges.Add(c);
            s.DueAt = DayUseMath.Extend(s.DueAt, now, p.Hours); s.Total = StayMath.R2(s.Total + p.Price);
            await _db.SaveChangesAsync(ct);
            return Dto(s, now);
        }, ct);
    }

    /// <summary>The guest has left: the room is free and goes to housekeeping.</summary>
    public async Task<Result<DayUseDto>> EndAsync(Guid id, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var autoTasks = await SettingAsync(branch, "housekeeping.auto_tasks", true, ct);
        var by = await MyNameAsync(ct);
        return await _res.LockedAsync<DayUseDto>(branch, async () =>
        {
            var s = await _db.DayUseStays.Include(x => x.Charges).FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branch, ct);
            if (s is null) return Error.NotFound("Day use");
            var now = _clock.UtcNow;
            if (s.EndedAt is not null || s.VoidedAt is not null) return Dto(s, now);
            s.EndedAt = now; s.EndedByName = by;
            await ReleaseRoomAsync(s, autoTasks, ct);
            await _db.SaveChangesAsync(ct);
            return Dto(s, now);
        }, ct);
    }

    /// <summary>
    /// Sold by mistake, or the guest left at once and was given the money back: the sale leaves the day's takings.
    /// Only while everything taken for it is still in the open business day (after the night audit the books have it).
    /// </summary>
    public async Task<Result<DayUseDto>> VoidAsync(Guid id, VoidDayUseRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why it is cancelled.");
        var branch = await _scope.BranchIdAsync(ct);
        var autoTasks = await SettingAsync(branch, "housekeeping.auto_tasks", true, ct);
        return await _res.LockedAsync<DayUseDto>(branch, async () =>
        {
            var s = await _db.DayUseStays.Include(x => x.Charges).FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branch, ct);
            if (s is null) return Error.NotFound("Day use");
            var now = _clock.UtcNow;
            if (s.VoidedAt is not null) return Dto(s, now);
            var biz = (await _office.BusinessDayAsync(branch, ct)).Date;
            if (s.Charges.Any(c => c.BusinessDate != biz)) return Error.Conflict($"{s.Number} is in a day that has been audited. Give the money back and record it in Accounts.");
            s.VoidedAt = now; s.VoidReason = Clean(r.Reason, 256);
            if (s.EndedAt is null) await ReleaseRoomAsync(s, autoTasks, ct);
            await _db.SaveChangesAsync(ct);
            return Dto(s, now);
        }, ct);
    }

    private async Task ReleaseRoomAsync(DayUseStay s, bool autoTasks, CancellationToken ct)
    {
        var room = await _db.Rooms.FirstOrDefaultAsync(x => x.Id == s.RoomId, ct);
        if (room is null) return;
        // Not if a booked guest has been checked in to the room since (the day use was left open by mistake).
        if (await _db.Stays.AnyAsync(x => x.RoomId == room.Id && x.Status == StayStatus.InHouse, ct)) return;
        room.IsOccupied = false; room.Housekeeping = HousekeepingStatus.Dirty; room.DoNotDisturb = false; room.DndSince = null;
        if (autoTasks) await HousekeepingService.EnsureTaskAsync(_db, CompanyId, room, Today, HkTaskKind.Departure, ct);
    }

    private DayUseCharge Charge(DayUseStay s, Guid branch, DateOnly biz, DayUsePackage p, IReadOnlyList<TaxComponentInfo> taxes, DepositMethod method, string? reference, DateTimeOffset now, string what) =>
        new()
        {
            StayId = s.Id, BranchId = branch, BusinessDate = biz, Description = what, Hours = p.Hours, Amount = p.Price, TaxAmount = TaxCalculator.Compute(p.Price, taxes, true).TotalTax,
            Method = method, Reference = Clean(reference, 64), At = now, ByUserId = _user.UserId,
        };

    private async Task<bool> ManualMoMoAllowedAsync(Guid branch, CancellationToken ct) =>
        _user.Has(Permissions.PaymentsManualVerify) || !string.Equals(await _settings.GetAsync(branch, "payments.require_gateway_momo", ct), "true", StringComparison.OrdinalIgnoreCase)
        || !(await _gateway.InfoAsync(CompanyId, ct)).Enabled;

    private static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(s.Trim().Length, max)];

    private static DayUsePackageDto Dto(DayUsePackage p, IReadOnlyDictionary<Guid, string> types) =>
        new(p.Id, p.Name, p.Hours, p.Price, p.RoomTypeId, p.RoomTypeId is { } t ? types.GetValueOrDefault(t) : null, p.IsActive, p.SortOrder);

    private static DayUseDto Dto(DayUseStay s, DateTimeOffset now) =>
        new(s.Id, s.Number, s.RoomId, s.RoomNumber, s.PackageName, s.GuestName, s.Phone, s.IdNumber, s.StartedAt, s.DueAt, s.EndedAt, s.EndedByName, s.Total, s.SoldByName,
            DayUseMath.State(s.DueAt, s.EndedAt, s.VoidedAt, now), DayUseMath.MinutesLeft(s.DueAt, now), s.VoidReason, s.Note,
            s.Charges.OrderBy(c => c.At).Select(c => new DayUseChargeDto(c.Id, c.Description, c.Hours, c.Amount, c.Method, c.Reference, c.At)).ToList());
}
