using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Hr.Domain;
using Osampim.Modules.Hr.Dtos;
using Osampim.Modules.Hr.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Hr.Services;

/// <summary>
/// Sprint 4.4 — the employee side of the portal beyond payslips, shifts and leave: the notice board (read and acknowledge),
/// shift swaps and covers agreed between colleagues and approved by a manager, and contact or payment details changes approved by HR.
/// </summary>
public sealed class StaffPortalService
{
    private readonly HrDbContext _db;
    private readonly HrContext _ctx;
    private readonly PeopleService _people;

    public StaffPortalService(HrDbContext db, HrContext ctx, PeopleService people) { _db = db; _ctx = ctx; _people = people; }

    private static string Name(Employee e) => $"{e.FirstName} {e.LastName}";

    // ================= notice board =================

    /// <summary>Notices this employee should see: company-wide, their branch, their department; not expired.</summary>
    private IQueryable<Announcement> VisibleTo(Employee e)
    {
        var today = _ctx.Today;
        return _db.Announcements.AsNoTracking().Where(a => a.CompanyId == e.CompanyId && (a.BranchId == null || a.BranchId == e.BranchId)
            && (a.Department == null || a.Department == e.Department) && (a.ExpiresOn == null || a.ExpiresOn >= today));
    }

    public async Task<Result<StaffPortalDto>> MineAsync(CancellationToken ct)
    {
        var e = await _people.MeAsync(ct);
        if (e is null) return PeopleService.NotLinked;
        var notes = await VisibleTo(e).OrderByDescending(a => a.Pinned).ThenByDescending(a => a.PublishedAt).Take(50).ToListAsync(ct);
        var ids = notes.Select(a => a.Id).ToList();
        var reads = await _db.AnnouncementReads.AsNoTracking().Where(r => r.EmployeeId == e.Id && ids.Contains(r.AnnouncementId)).ToDictionaryAsync(r => r.AnnouncementId, ct);
        var list = notes.Select(a => { reads.TryGetValue(a.Id, out var r); return Dto(a, r, 0, 0, 0); }).ToList();
        var swaps = await _db.Swaps.AsNoTracking().Where(s => s.RequesterId == e.Id || s.ColleagueId == e.Id).OrderByDescending(s => s.RequestedAt).Take(30).ToListAsync(ct);
        var changes = await _db.ProfileChanges.AsNoTracking().Where(c => c.EmployeeId == e.Id).OrderByDescending(c => c.RequestedAt).Take(10).ToListAsync(ct);
        var colleagues = await _db.Employees.AsNoTracking().Where(x => x.CompanyId == e.CompanyId && x.BranchId == e.BranchId && x.Department == e.Department && x.Id != e.Id
            && x.Status == EmployeeStatus.Active).OrderBy(x => x.FirstName).ThenBy(x => x.LastName).ToListAsync(ct);
        return new StaffPortalDto(list, list.Count(a => a.ReadAt is null || (a.RequiresAck && a.AcknowledgedAt is null)), await SwapDtosAsync(swaps, ct),
            await ChangeDtosAsync(changes, ct), colleagues.Select(c => new ColleagueDto(c.Id, Name(c), c.Department, c.Position)).ToList());
    }

    private static AnnouncementDto Dto(Announcement a, AnnouncementRead? r, int readers, int acks, int audience) =>
        new(a.Id, a.Title, a.Body, a.Department, a.BranchId, a.Pinned, a.RequiresAck, a.PublishedAt, a.PublishedByName, a.ExpiresOn, r?.ReadAt, r?.AcknowledgedAt, readers, acks, audience);

    public async Task<Result> ReadAsync(Guid id, bool acknowledge, CancellationToken ct)
    {
        var e = await _people.MeAsync(ct);
        if (e is null) return Result.Failure(PeopleService.NotLinked);
        var a = await VisibleTo(e).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return Result.Failure(Error.NotFound("Notice"));
        var r = await _db.AnnouncementReads.FirstOrDefaultAsync(x => x.AnnouncementId == id && x.EmployeeId == e.Id, ct);
        if (r is null) { r = new AnnouncementRead { AnnouncementId = id, EmployeeId = e.Id, ReadAt = _ctx.Now }; _db.AnnouncementReads.Add(r); }
        if (acknowledge && a.RequiresAck) r.AcknowledgedAt ??= _ctx.Now;
        try { await _db.SaveChangesAsync(ct); } catch (DbUpdateException) { }   // read twice at the same moment
        return Result.Success();
    }

    private IQueryable<Employee> Audience(Announcement a) => _db.Employees.AsNoTracking().Where(x => x.CompanyId == a.CompanyId && x.Status == EmployeeStatus.Active
        && (a.BranchId == null || x.BranchId == a.BranchId) && (a.Department == null || x.Department == a.Department));

    public async Task<IReadOnlyList<AnnouncementDto>> ListAsync(CancellationToken ct)
    {
        var list = await _db.Announcements.AsNoTracking().Where(a => a.CompanyId == _ctx.CompanyId).OrderByDescending(a => a.PublishedAt).Take(200).ToListAsync(ct);
        var ids = list.Select(a => a.Id).ToList();
        var reads = await _db.AnnouncementReads.AsNoTracking().Where(r => ids.Contains(r.AnnouncementId)).ToListAsync(ct);
        var result = new List<AnnouncementDto>();
        foreach (var a in list)
        {
            var mine = reads.Where(r => r.AnnouncementId == a.Id).ToList();
            result.Add(Dto(a, null, mine.Count, mine.Count(r => r.AcknowledgedAt != null), await Audience(a).CountAsync(ct)));
        }
        return result;
    }

    public async Task<IReadOnlyList<AnnouncementReaderDto>> ReadersAsync(Guid id, CancellationToken ct)
    {
        var a = await _db.Announcements.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (a is null) return Array.Empty<AnnouncementReaderDto>();
        var people = await Audience(a).OrderBy(x => x.FirstName).ToListAsync(ct);
        var reads = await _db.AnnouncementReads.AsNoTracking().Where(r => r.AnnouncementId == id).ToDictionaryAsync(r => r.EmployeeId, ct);
        return people.Select(p => { reads.TryGetValue(p.Id, out var r); return new AnnouncementReaderDto(p.Id, Name(p), p.Department, r?.ReadAt, r?.AcknowledgedAt); })
            .OrderBy(x => x.AcknowledgedAt ?? x.ReadAt ?? DateTimeOffset.MaxValue).ToList();
    }

    public async Task<Result<AnnouncementDto>> SaveAnnouncementAsync(Guid? id, SaveAnnouncementRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Trim().Length > 128) return Error.Validation("Give the notice a title (up to 128 characters).");
        if (string.IsNullOrWhiteSpace(r.Body) || r.Body.Length > 4000) return Error.Validation("Write the notice (up to 4,000 characters).");
        if (r.ExpiresOn is { } exp && exp < _ctx.Today) return Error.Validation("The end date is in the past.");
        Announcement a;
        if (id is { } existing)
        {
            a = await _db.Announcements.FirstOrDefaultAsync(x => x.Id == existing && x.CompanyId == _ctx.CompanyId, ct) ?? throw new InvalidOperationException();
        }
        else
        {
            a = new Announcement { CompanyId = _ctx.CompanyId, PublishedAt = _ctx.Now, PublishedByName = await _ctx.UserNameAsync(ct) };
            _db.Announcements.Add(a);
        }
        a.Title = r.Title.Trim(); a.Body = r.Body.Trim(); a.Department = string.IsNullOrWhiteSpace(r.Department) ? null : r.Department.Trim(); a.BranchId = r.BranchId;
        a.Pinned = r.Pinned; a.RequiresAck = r.RequiresAck; a.ExpiresOn = r.ExpiresOn;
        await _db.SaveChangesAsync(ct);
        return Dto(a, null, 0, 0, await Audience(a).CountAsync(ct));
    }

    public async Task<Result> DeleteAnnouncementAsync(Guid id, CancellationToken ct)
    {
        var a = await _db.Announcements.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (a is null) return Result.Failure(Error.NotFound("Notice"));
        _db.Announcements.Remove(a);   // soft delete
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    // ================= shift swaps =================

    private async Task<IReadOnlyList<ShiftSwapDto>> SwapDtosAsync(IReadOnlyList<ShiftSwap> list, CancellationToken ct)
    {
        var ids = list.SelectMany(s => new[] { s.RequesterId, s.ColleagueId }).Distinct().ToList();
        var people = await _db.Employees.AsNoTracking().IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var shifts = await _db.Shifts.AsNoTracking().IgnoreQueryFilters().Where(x => x.CompanyId == _ctx.CompanyId).ToDictionaryAsync(x => x.Id, ct);
        string? S(Guid? id) => id is { } v && shifts.TryGetValue(v, out var s) ? $"{s.Name} {s.Start:HH\\:mm}–{s.End:HH\\:mm}" : null;
        string N(Guid id) => people.TryGetValue(id, out var p) ? Name(p) : "—";
        return list.Select(s => new ShiftSwapDto(s.Id, s.Kind.ToString(), s.Date, s.RequesterId, N(s.RequesterId), S(s.RequesterShiftId), s.ColleagueId, N(s.ColleagueId), S(s.ColleagueShiftId),
            people.TryGetValue(s.RequesterId, out var rq) ? rq.Department : "", s.Reason, s.Status.ToString(), s.RequestedAt, s.AnsweredAt, s.DecidedByName, s.DecidedAt, s.DecisionNote)).ToList();
    }

    private Task<RosterEntry?> EntryAsync(Guid employeeId, DateOnly date, CancellationToken ct) => _db.Roster.FirstOrDefaultAsync(r => r.EmployeeId == employeeId && r.Date == date, ct);

    public async Task<Result<ShiftSwapDto>> RequestSwapAsync(CreateSwapRequest r, CancellationToken ct)
    {
        var e = await _people.MeAsync(ct);
        if (e is null) return PeopleService.NotLinked;
        if (!Enum.TryParse<SwapKind>(r.Kind, true, out var kind)) return Error.Validation("Choose a swap or a cover.");
        if (r.Date <= _ctx.Today) return Error.Validation("Swaps are arranged for days ahead.");
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why.");
        var c = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.ColleagueId && x.CompanyId == e.CompanyId && x.Status == EmployeeStatus.Active, ct);
        if (c is null || c.Id == e.Id) return Error.Validation("Choose a colleague.");
        if (c.BranchId != e.BranchId || c.Department != e.Department) return Error.Validation("Swaps are with colleagues in your own department.");
        var mine = (await EntryAsync(e.Id, r.Date, ct))?.ShiftTypeId;
        var theirs = (await EntryAsync(c.Id, r.Date, ct))?.ShiftTypeId;
        if (HrMath.SwapProblem(kind, mine, theirs) is { } problem) return Error.Validation(problem);
        if (await _db.Swaps.AnyAsync(s => s.Date == r.Date && (s.RequesterId == e.Id || s.ColleagueId == e.Id) && (s.Status == SwapStatus.Requested || s.Status == SwapStatus.Accepted), ct))
            return Error.Conflict("You already have a swap waiting for that day.");
        var s = new ShiftSwap(Guid.NewGuid())
        {
            CompanyId = e.CompanyId, BranchId = e.BranchId, Kind = kind, Date = r.Date, RequesterId = e.Id, RequesterShiftId = mine, ColleagueId = c.Id, ColleagueShiftId = theirs,
            Reason = r.Reason.Trim().Length > 256 ? r.Reason.Trim()[..256] : r.Reason.Trim(), RequestedAt = _ctx.Now
        };
        _db.Swaps.Add(s);
        await _db.SaveChangesAsync(ct);
        return (await SwapDtosAsync(new[] { s }, ct))[0];
    }

    /// <summary>The colleague agrees or declines; the requester can withdraw while it waits.</summary>
    public async Task<Result<ShiftSwapDto>> AnswerSwapAsync(Guid id, string action, CancellationToken ct)
    {
        var e = await _people.MeAsync(ct);
        if (e is null) return PeopleService.NotLinked;
        var s = await _db.Swaps.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == e.CompanyId, ct);
        if (s is null) return Error.NotFound("Swap");
        switch (action)
        {
            case "accept" or "decline" when s.ColleagueId == e.Id && s.Status == SwapStatus.Requested:
                s.Status = action == "accept" ? SwapStatus.Accepted : SwapStatus.Declined; s.AnsweredAt = _ctx.Now; break;
            case "cancel" when s.RequesterId == e.Id && s.Status is SwapStatus.Requested or SwapStatus.Accepted:
                s.Status = SwapStatus.Cancelled; break;
            default: return Error.Conflict("This swap cannot be changed now.");
        }
        await _db.SaveChangesAsync(ct);
        return (await SwapDtosAsync(new[] { s }, ct))[0];
    }

    public async Task<IReadOnlyList<ShiftSwapDto>> SwapsAsync(string? status, CancellationToken ct)
    {
        var q = _db.Swaps.AsNoTracking().Where(s => s.CompanyId == _ctx.CompanyId);
        if (Enum.TryParse<SwapStatus>(status, true, out var st)) q = q.Where(s => s.Status == st);
        return await SwapDtosAsync(await q.OrderByDescending(s => s.RequestedAt).Take(200).ToListAsync(ct), ct);
    }

    /// <summary>A manager approves an agreed swap: the roster changes (checked again against the roster as it is now) — or rejects it.</summary>
    public async Task<Result<ShiftSwapDto>> DecideSwapAsync(Guid id, DecisionRequest r, CancellationToken ct)
    {
        var s = await _db.Swaps.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (s is null) return Error.NotFound("Swap");
        if (s.Status != SwapStatus.Accepted) return Error.Conflict(s.Status == SwapStatus.Requested ? "The colleague has not agreed yet." : $"This swap is {s.Status.ToString().ToLowerInvariant()}.");
        if (!r.Approve && string.IsNullOrWhiteSpace(r.Note)) return Error.Validation("Say why it is rejected.");
        if (r.Approve)
        {
            if (s.Date <= _ctx.Today) return Error.Conflict("The day has passed.");
            var mine = await EntryAsync(s.RequesterId, s.Date, ct);
            var theirs = await EntryAsync(s.ColleagueId, s.Date, ct);
            if (mine?.ShiftTypeId != s.RequesterShiftId || theirs?.ShiftTypeId != s.ColleagueShiftId) return Error.Conflict("The roster for that day changed since the swap was asked for. Ask them to request it again.");
            var (requesterGets, colleagueGets) = HrMath.SwapResult(s.Kind, s.RequesterShiftId, s.ColleagueShiftId);
            var note = $"{s.Kind} approved";
            Set(mine, s.RequesterId, requesterGets); Set(theirs, s.ColleagueId, colleagueGets);
            void Set(RosterEntry? entry, Guid employee, Guid? shift)
            {
                if (entry is null) _db.Roster.Add(new RosterEntry { CompanyId = s.CompanyId, EmployeeId = employee, Date = s.Date, ShiftTypeId = shift, Note = note });
                else { entry.ShiftTypeId = shift; entry.Note = note; }
            }
        }
        s.Status = r.Approve ? SwapStatus.Approved : SwapStatus.Rejected;
        s.DecidedBy = _ctx.UserId; s.DecidedByName = await _ctx.UserNameAsync(ct); s.DecidedAt = _ctx.Now;
        s.DecisionNote = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim().Length > 256 ? r.Note.Trim()[..256] : r.Note.Trim();
        await _db.SaveChangesAsync(ct);
        return (await SwapDtosAsync(new[] { s }, ct))[0];
    }

    // ================= details changes =================

    private static readonly string[] PayMethods = { "Bank", "MobileMoney", "Cash" };

    private async Task<IReadOnlyList<ProfileChangeDto>> ChangeDtosAsync(IReadOnlyList<ProfileChange> list, CancellationToken ct)
    {
        var ids = list.Select(c => c.EmployeeId).Distinct().ToList();
        var people = await _db.Employees.AsNoTracking().IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        return list.Select(c =>
        {
            people.TryGetValue(c.EmployeeId, out var p);
            return new ProfileChangeDto(c.Id, c.EmployeeId, p is null ? "—" : Name(p), p?.Department ?? "", c.Phone, c.Email, c.Address, c.EmergencyContact, c.BankName, c.BankAccount, c.MomoNumber,
                c.PayMethod, c.Note, c.Status.ToString(), c.RequestedAt, c.DecidedByName, c.DecidedAt, c.DecisionNote, p is null ? Array.Empty<string>() : HrMath.ProfileChanges(p, c));
        }).ToList();
    }

    public async Task<Result<ProfileChangeDto>> RequestChangeAsync(CreateProfileChangeRequest r, CancellationToken ct)
    {
        var e = await _people.MeAsync(ct);
        if (e is null) return PeopleService.NotLinked;
        static string? T(string? v, int max) => string.IsNullOrWhiteSpace(v) ? null : v.Trim().Length > max ? v.Trim()[..max] : v.Trim();
        var c = new ProfileChange(Guid.NewGuid())
        {
            CompanyId = e.CompanyId, EmployeeId = e.Id, Phone = T(r.Phone, 32), Email = T(r.Email, 128), Address = T(r.Address, 256), EmergencyContact = T(r.EmergencyContact, 256),
            BankName = T(r.BankName, 64), BankAccount = T(r.BankAccount, 64), MomoNumber = T(r.MomoNumber, 32), PayMethod = T(r.PayMethod, 16), Note = T(r.Note, 256), RequestedAt = _ctx.Now
        };
        if (c.PayMethod is { } pm && !PayMethods.Contains(pm)) return Error.Validation("Choose how you are paid: bank, mobile money or cash.");
        if (c.Email is { } em && !em.Contains('@')) return Error.Validation("The e-mail address does not look right.");
        if (HrMath.ProfileChanges(e, c).Count == 0) return Error.Validation("Nothing would change.");
        if (await _db.ProfileChanges.AnyAsync(x => x.EmployeeId == e.Id && x.Status == ChangeStatus.Pending, ct)) return Error.Conflict("You already have a change waiting for HR.");
        _db.ProfileChanges.Add(c);
        await _db.SaveChangesAsync(ct);
        return (await ChangeDtosAsync(new[] { c }, ct))[0];
    }

    public async Task<Result> CancelChangeAsync(Guid id, CancellationToken ct)
    {
        var e = await _people.MeAsync(ct);
        if (e is null) return Result.Failure(PeopleService.NotLinked);
        var c = await _db.ProfileChanges.FirstOrDefaultAsync(x => x.Id == id && x.EmployeeId == e.Id, ct);
        if (c is null || c.Status != ChangeStatus.Pending) return Result.Failure(Error.Conflict("This change is no longer waiting."));
        c.Status = ChangeStatus.Cancelled;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<ProfileChangeDto>> ChangesAsync(string? status, CancellationToken ct)
    {
        var q = _db.ProfileChanges.AsNoTracking().Where(c => c.CompanyId == _ctx.CompanyId);
        if (Enum.TryParse<ChangeStatus>(status, true, out var st)) q = q.Where(c => c.Status == st);
        return await ChangeDtosAsync(await q.OrderByDescending(c => c.RequestedAt).Take(200).ToListAsync(ct), ct);
    }

    public async Task<Result<ProfileChangeDto>> DecideChangeAsync(Guid id, DecisionRequest r, CancellationToken ct)
    {
        var c = await _db.ProfileChanges.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (c is null) return Error.NotFound("Change");
        if (c.Status != ChangeStatus.Pending) return Error.Conflict("This change is no longer waiting.");
        if (!r.Approve && string.IsNullOrWhiteSpace(r.Note)) return Error.Validation("Say why it is rejected.");
        if (r.Approve)
        {
            var e = await _db.Employees.FirstAsync(x => x.Id == c.EmployeeId, ct);
            e.Phone = c.Phone ?? e.Phone; e.Email = c.Email ?? e.Email; e.Address = c.Address ?? e.Address; e.EmergencyContact = c.EmergencyContact ?? e.EmergencyContact;
            e.BankName = c.BankName ?? e.BankName; e.BankAccount = c.BankAccount ?? e.BankAccount; e.MomoNumber = c.MomoNumber ?? e.MomoNumber;
            if (c.PayMethod is { } pm && Enum.TryParse<PayMethod>(pm, out var method)) e.PayMethod = method;
        }
        c.Status = r.Approve ? ChangeStatus.Approved : ChangeStatus.Rejected;
        c.DecidedBy = _ctx.UserId; c.DecidedByName = await _ctx.UserNameAsync(ct); c.DecidedAt = _ctx.Now;
        c.DecisionNote = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim().Length > 256 ? r.Note.Trim()[..256] : r.Note.Trim();
        await _db.SaveChangesAsync(ct);
        return (await ChangeDtosAsync(new[] { c }, ct))[0];
    }
}
