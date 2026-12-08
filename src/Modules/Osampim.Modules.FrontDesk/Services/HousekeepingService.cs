using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Dtos;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>
/// Room cleaning: the board, daily task list (departures from check-out, stay-overs for occupied rooms), assignment by hand or by
/// workload, checklists, start → cleaned → inspected (or failed and back), DND, minibar charges to the folio, lost and found.
/// </summary>
public sealed class HousekeepingService
{
    private readonly FrontDeskDbContext _db;
    private readonly FrontDeskScope _scope;
    private readonly ReservationService _res;
    private readonly FrontOfficeService _office;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly ISettingsReader _settings;
    private readonly INumberSequences _numbers;
    private readonly IUserDirectory _users;
    private readonly INotifier _notifier;

    public HousekeepingService(FrontDeskDbContext db, FrontDeskScope scope, ReservationService res, FrontOfficeService office, ICurrentUser user, IClock clock,
        ISettingsReader settings, INumberSequences numbers, IUserDirectory users, INotifier notifier)
    {
        _db = db; _scope = scope; _res = res; _office = office; _user = user; _clock = clock; _settings = settings; _numbers = numbers; _users = users; _notifier = notifier;
    }

    private Guid CompanyId => _scope.CompanyId;
    private DateOnly Today => _res.Today;

    internal static readonly IReadOnlyDictionary<HkTaskKind, string[]> DefaultChecklists = new Dictionary<HkTaskKind, string[]>
    {
        [HkTaskKind.Departure] = new[] { "Strip and remake bed with fresh linen", "Bathroom cleaned and disinfected", "Fresh towels and toiletries", "Dust and wipe surfaces", "Vacuum / mop floor",
            "Empty bins", "Check minibar and report use", "Check for guest items left behind", "AC, lights, TV and remote working" },
        [HkTaskKind.Stayover] = new[] { "Make bed (change linen if requested)", "Bathroom wiped, towels replaced", "Replenish toiletries and water", "Empty bins", "Tidy and vacuum", "Check minibar" },
        [HkTaskKind.Touchup] = new[] { "Quick tidy and bins", "Bathroom check", "Towels and water" },
        [HkTaskKind.Deep] = new[] { "Move furniture and clean behind", "Mattress turned", "Curtains and upholstery", "Grout and fittings descaled", "Windows and AC filters", "Walls and skirting" },
        [HkTaskKind.Turndown] = new[] { "Turn down bed", "Close curtains, bedside light on", "Fresh water", "Tidy bathroom, replace used towels" },
    };

    /// <summary>
    /// Adds a task for a room unless one is already open for it; used by check-out and room moves too (the caller saves).
    /// </summary>
    internal static async Task<HousekeepingTask?> EnsureTaskAsync(FrontDeskDbContext db, Guid companyId, Room room, DateOnly date, HkTaskKind kind, CancellationToken ct,
        Guid? id = null, bool priority = false, string? notes = null)
    {
        var open = await db.HousekeepingTasks.Include(t => t.Items).FirstOrDefaultAsync(t => t.RoomId == room.Id && (t.Status == HkTaskStatus.Pending || t.Status == HkTaskStatus.InProgress || t.Status == HkTaskStatus.Skipped), ct);
        if (open is not null)
        {
            // The guest left before the stay-over was finished: it becomes a full departure clean.
            if (kind == HkTaskKind.Departure && open.Kind != HkTaskKind.Departure)
            {
                open.Kind = HkTaskKind.Departure; open.Date = date; open.SkipReason = null;
                if (open.Status == HkTaskStatus.Skipped) open.Status = HkTaskStatus.Pending;
                await ReplaceItemsAsync(db, companyId, open, true, ct);
            }
            return null;
        }
        var t = new HousekeepingTask(id ?? Guid.NewGuid())
        {
            CompanyId = companyId, BranchId = room.BranchId, RoomId = room.Id, RoomNumber = room.Number, Floor = room.Floor, Date = date, Kind = kind, Priority = priority, Notes = notes
        };
        await ReplaceItemsAsync(db, companyId, t, false, ct);
        db.HousekeepingTasks.Add(t);
        return t;
    }

    private static async Task ReplaceItemsAsync(FrontDeskDbContext db, Guid companyId, HousekeepingTask t, bool tracked, CancellationToken ct)
    {
        var list = await db.HousekeepingChecklists.AsNoTracking().FirstOrDefaultAsync(c => c.CompanyId == companyId && c.Kind == t.Kind, ct);
        var labels = list?.Items ?? DefaultChecklists.GetValueOrDefault(t.Kind)?.ToList() ?? new();
        foreach (var old in t.Items.ToList()) { t.Items.Remove(old); db.HousekeepingTaskItems.Remove(old); }
        var i = 0;
        foreach (var label in labels.Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            var item = new HousekeepingTaskItem { Task = t, TaskId = t.Id, Label = label.Trim(), SortOrder = i++ };
            t.Items.Add(item);
            if (tracked) db.HousekeepingTaskItems.Add(item);
        }
    }

    private async Task<bool> SettingAsync(Guid branch, string key, bool fallback, CancellationToken ct)
    {
        var v = await _settings.GetAsync(branch, key, ct);
        return v is null ? fallback : string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
    }

    // ================= board & tasks =================

    private sealed record RoomContext(Dictionary<Guid, Stay> InHouse, HashSet<Guid> Arrivals, Dictionary<Guid, string> Blocks);

    private async Task<RoomContext> ContextAsync(Guid branch, CancellationToken ct)
    {
        var today = Today;
        var stays = await _db.Stays.AsNoTracking().Where(s => s.BranchId == branch && s.Status == StayStatus.InHouse).ToListAsync(ct);
        var arrivals = await _db.ReservationRooms.AsNoTracking()
            .Where(r => r.RoomId != null && !r.IsCancelled && r.Arrival == today && r.Reservation.BranchId == branch
                && (r.Reservation.Status == ReservationStatus.Confirmed || r.Reservation.Status == ReservationStatus.Tentative))
            .Select(r => r.RoomId!.Value).ToListAsync(ct);
        var blocks = await _db.RoomBlocks.AsNoTracking().Where(b => b.BranchId == branch && b.From <= today && b.To > today)
            .Select(b => new { b.RoomId, b.Kind, b.Reason }).ToListAsync(ct);
        return new RoomContext(
            stays.GroupBy(s => s.RoomId).ToDictionary(g => g.Key, g => g.First()),
            arrivals.ToHashSet(),
            blocks.GroupBy(b => b.RoomId).ToDictionary(g => g.Key, g => $"{(g.First().Kind == BlockKind.OutOfOrder ? "Out of order" : "Out of service")}: {g.First().Reason}"));
    }

    private static HkTaskDto ToDto(HousekeepingTask t, Room? room, Stay? stay) => new(t.Id, t.RoomId, t.RoomNumber, t.Floor, room?.RoomType?.Name ?? "", t.Date, t.Kind, t.Status, t.Priority,
        t.AssignedTo, t.AssignedName, t.StartedAt, t.CleanedAt, t.InspectedAt, t.InspectorName, t.InspectionNote, t.FailCount, t.SkipReason, t.Notes,
        room?.DoNotDisturb ?? false, room?.IsOccupied ?? false, stay?.GuestName,
        t.Items.OrderBy(i => i.SortOrder).Select(i => new HkTaskItemDto(i.Id, i.Label, i.Done)).ToList());

    /// <summary>Open tasks, and today's finished ones (a task finished on an earlier day is history).</summary>
    private IQueryable<HousekeepingTask> Current(Guid branch) =>
        _db.HousekeepingTasks.Include(t => t.Items).Where(t => t.BranchId == branch &&
            (t.Status == HkTaskStatus.Pending || t.Status == HkTaskStatus.InProgress || t.Status == HkTaskStatus.Skipped || t.Status == HkTaskStatus.Cleaned || t.Date == Today));

    public async Task<HkBoardDto> BoardAsync(CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var rooms = await _db.Rooms.AsNoTracking().Include(r => r.RoomType).Where(r => r.BranchId == branch && r.IsActive).ToListAsync(ct);
        var tasks = await Current(branch).AsNoTracking().ToListAsync(ct);
        var ctx = await ContextAsync(branch, ct);
        var today = Today;
        var list = rooms.OrderBy(r => r.Floor).ThenBy(r => r.SortOrder).ThenBy(r => r.Number.Length).ThenBy(r => r.Number).Select(r =>
        {
            var stay = ctx.InHouse.GetValueOrDefault(r.Id);
            // The room's live task: an open one first, else today's latest.
            var task = tasks.Where(t => t.RoomId == r.Id).OrderBy(t => t.Status is HkTaskStatus.Passed ? 1 : 0).ThenByDescending(t => t.CreatedAt).FirstOrDefault();
            return new HkRoomDto(r.Id, r.Number, r.Floor, r.RoomType?.Name ?? "", r.Housekeeping, r.IsOccupied, r.DoNotDisturb, r.DndSince, ctx.Blocks.GetValueOrDefault(r.Id),
                ctx.Arrivals.Contains(r.Id), stay?.Departure == today, stay?.GuestName, stay?.Id, task is null ? null : ToDto(task, r, stay));
        }).ToList();
        return new HkBoardDto(today, list,
            list.Count(r => r.Housekeeping == HousekeepingStatus.Dirty), list.Count(r => r.Housekeeping == HousekeepingStatus.Clean), list.Count(r => r.Housekeeping == HousekeepingStatus.Inspected),
            tasks.Count(t => t.Status == HkTaskStatus.Pending), tasks.Count(t => t.Status == HkTaskStatus.InProgress), tasks.Count(t => t.Status == HkTaskStatus.Cleaned));
    }

    public async Task<IReadOnlyList<HkTaskDto>> TasksAsync(Guid? assignedTo, bool mine, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var q = Current(branch).AsNoTracking();
        if (mine) q = q.Where(t => t.AssignedTo == _user.UserId);
        else if (assignedTo is not null) q = q.Where(t => t.AssignedTo == assignedTo);
        var tasks = await q.ToListAsync(ct);
        var roomIds = tasks.Select(t => t.RoomId).Distinct().ToList();
        var rooms = await _db.Rooms.AsNoTracking().Include(r => r.RoomType).Where(r => roomIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        var ctx = await ContextAsync(branch, ct);
        return tasks.OrderBy(t => t.Status switch { HkTaskStatus.InProgress => 0, HkTaskStatus.Pending => 1, HkTaskStatus.Skipped => 2, HkTaskStatus.Cleaned => 3, _ => 4 })
            .ThenByDescending(t => t.Priority || ctx.Arrivals.Contains(t.RoomId)).ThenBy(t => t.Floor).ThenBy(t => t.RoomNumber.Length).ThenBy(t => t.RoomNumber)
            .Select(t => ToDto(t, rooms.GetValueOrDefault(t.RoomId), ctx.InHouse.GetValueOrDefault(t.RoomId)) with { Priority = t.Priority || ctx.Arrivals.Contains(t.RoomId) }).ToList();
    }

    /// <summary>
    /// Builds the day's list: unfinished tasks from earlier days move to today, dirty empty rooms get a departure clean,
    /// occupied rooms not leaving today get a stay-over (and are marked dirty). Rooms with an arrival today are flagged priority.
    /// </summary>
    public async Task<GenerateTasksResult> GenerateAsync(CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var today = Today;
        var ctx = await ContextAsync(branch, ct);
        foreach (var old in await _db.HousekeepingTasks.Where(t => t.BranchId == branch && t.Date < today && (t.Status == HkTaskStatus.Pending || t.Status == HkTaskStatus.Skipped)).ToListAsync(ct))
        {
            old.Date = today;
            if (old.Status == HkTaskStatus.Skipped) { old.Status = HkTaskStatus.Pending; old.SkipReason = null; }
        }
        await _db.SaveChangesAsync(ct);
        var rooms = await _db.Rooms.Where(r => r.BranchId == branch && r.IsActive).ToListAsync(ct);
        int dep = 0, stay = 0;
        foreach (var r in rooms.Where(r => !ctx.Blocks.ContainsKey(r.Id)))
        {
            var guest = ctx.InHouse.GetValueOrDefault(r.Id);
            var priority = ctx.Arrivals.Contains(r.Id);
            if (!r.IsOccupied && r.Housekeeping == HousekeepingStatus.Dirty)
            {
                if (await EnsureTaskAsync(_db, CompanyId, r, today, HkTaskKind.Departure, ct, priority: priority) is not null) dep++;
            }
            else if (r.IsOccupied && guest is not null && guest.Departure > today)
            {
                var done = await _db.HousekeepingTasks.AnyAsync(t => t.RoomId == r.Id && t.Date == today && t.Kind == HkTaskKind.Stayover, ct);
                if (!done && await EnsureTaskAsync(_db, CompanyId, r, today, HkTaskKind.Stayover, ct) is not null) { stay++; r.Housekeeping = HousekeepingStatus.Dirty; }
            }
        }
        await _db.SaveChangesAsync(ct);
        return new GenerateTasksResult(dep, stay, dep + stay);
    }

    public async Task<Result<HkTaskDto>> CreateAsync(CreateTaskRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        if (await _db.HousekeepingTasks.AnyAsync(t => t.Id == r.Id, ct)) return await OneAsync(r.Id, ct);
        var room = await _db.Rooms.FirstOrDefaultAsync(x => x.Id == r.RoomId && x.BranchId == branch, ct);
        if (room is null) return Error.NotFound("Room");
        var t = await EnsureTaskAsync(_db, CompanyId, room, Today, r.Kind, ct, r.Id, r.Priority, r.Notes?.Trim());
        if (t is null) return Error.Conflict($"Room {room.Number} already has an open task. Finish or reassign that one.");
        if (r.Kind != HkTaskKind.Turndown) room.Housekeeping = HousekeepingStatus.Dirty;
        if (r.AssignedTo is { } u) { t.AssignedTo = u; t.AssignedName = (await _users.GetNamesAsync(new[] { u }, ct)).GetValueOrDefault(u); }
        await _db.SaveChangesAsync(ct);
        if (t.AssignedTo is { } a) await Push(a, "housekeeping.assigned", new { count = 1, rooms = new[] { room.Number } }, ct);
        await RoomChanged(room, ct);
        return await OneAsync(t.Id, ct);
    }

    private async Task<Result<HkTaskDto>> OneAsync(Guid id, CancellationToken ct)
    {
        var t = await _db.HousekeepingTasks.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return Error.NotFound("Task");
        var room = await _db.Rooms.AsNoTracking().Include(r => r.RoomType).FirstOrDefaultAsync(r => r.Id == t.RoomId, ct);
        var stay = await _db.Stays.AsNoTracking().FirstOrDefaultAsync(s => s.RoomId == t.RoomId && s.Status == StayStatus.InHouse, ct);
        return ToDto(t, room, stay);
    }

    public async Task<IReadOnlyList<StaffDto>> StaffAsync(CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var people = await _users.WithPermissionAsync(Permissions.HousekeepingTasks, branch, ct);
        var tasks = await Current(branch).AsNoTracking().Where(t => t.AssignedTo != null).Select(t => new { t.AssignedTo, t.Kind, t.Status }).ToListAsync(ct);
        return people.Select(p =>
        {
            var mine = tasks.Where(t => t.AssignedTo == p.Id).ToList();
            return new StaffDto(p.Id, p.Name, mine.Count, mine.Sum(t => HousekeepingMath.Credits(t.Kind)), mine.Count(t => t.Status is HkTaskStatus.Cleaned or HkTaskStatus.Passed));
        }).OrderBy(p => p.Name).ToList();
    }

    public async Task<Result<int>> AssignAsync(AssignTasksRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        if (r.TaskIds.Count == 0) return Error.Validation("Choose the rooms to assign.");
        var tasks = await _db.HousekeepingTasks.Where(t => t.BranchId == branch && r.TaskIds.Contains(t.Id)).ToListAsync(ct);
        if (tasks.Any(t => t.Status is HkTaskStatus.Passed)) return Error.Conflict("Finished tasks cannot be reassigned.");
        string? name = null;
        if (r.UserId is { } u)
        {
            var staff = await _users.WithPermissionAsync(Permissions.HousekeepingTasks, branch, ct);
            name = staff.FirstOrDefault(s => s.Id == u)?.Name;
            if (name is null) return Error.Validation("That person cannot do housekeeping tasks.");
        }
        foreach (var t in tasks) { t.AssignedTo = r.UserId; t.AssignedName = name; }
        await _db.SaveChangesAsync(ct);
        if (r.UserId is { } who) await Push(who, "housekeeping.assigned", new { count = tasks.Count, rooms = tasks.Select(t => t.RoomNumber).ToList() }, ct);
        return tasks.Count;
    }

    public async Task<Result<int>> AutoAssignAsync(AutoAssignRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var staff = await _users.WithPermissionAsync(Permissions.HousekeepingTasks, branch, ct);
        var chosen = staff.Where(s => r.UserIds.Contains(s.Id)).ToList();
        if (chosen.Count == 0) return Error.Validation("Choose who is on shift.");
        var ctx = await ContextAsync(branch, ct);
        var open = await _db.HousekeepingTasks.Where(t => t.BranchId == branch && t.Status == HkTaskStatus.Pending && t.AssignedTo == null).ToListAsync(ct);
        var existing = (await _db.HousekeepingTasks.AsNoTracking().Where(t => t.BranchId == branch && t.Date == Today && t.AssignedTo != null && t.Status != HkTaskStatus.Skipped)
            .Select(t => new { t.AssignedTo, t.Kind }).ToListAsync(ct)).GroupBy(t => t.AssignedTo!.Value).ToDictionary(g => g.Key, g => g.Sum(t => HousekeepingMath.Credits(t.Kind)));
        var plan = HousekeepingMath.AutoAssign(open.Select(t => new HousekeepingMath.Job(t.Id, t.Floor, HousekeepingMath.Credits(t.Kind), t.Priority || ctx.Arrivals.Contains(t.RoomId))).ToList(),
            chosen.Select(c => c.Id).ToList(), existing);
        foreach (var t in open) if (plan.TryGetValue(t.Id, out var who)) { t.AssignedTo = who; t.AssignedName = chosen.First(c => c.Id == who).Name; }
        await _db.SaveChangesAsync(ct);
        foreach (var g in open.Where(t => t.AssignedTo != null).GroupBy(t => t.AssignedTo!.Value))
            await Push(g.Key, "housekeeping.assigned", new { count = g.Count(), rooms = g.Select(t => t.RoomNumber).ToList() }, ct);
        return plan.Count;
    }

    private async Task<Result<HkTaskDto>> OnTaskAsync(Guid id, bool assigneeOnly, Func<HousekeepingTask, Room, Task<Error?>> work, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var t = await _db.HousekeepingTasks.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branch, ct);
        if (t is null) return Error.NotFound("Task");
        if (assigneeOnly && t.AssignedTo != _user.UserId && !_user.Has(Permissions.HousekeepingAssign))
            return Error.Forbidden(t.AssignedTo is null ? "Ask the supervisor to assign this room to you first." : $"Room {t.RoomNumber} is assigned to {t.AssignedName}.");
        var room = await _db.Rooms.FirstAsync(r => r.Id == t.RoomId, ct);
        if (await work(t, room) is { } err) return err;
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Error.Conflict("The task changed on another device. Refresh and try again."); }
        await RoomChanged(room, ct);
        return await OneAsync(id, ct);
    }

    private static Error? Move(HousekeepingTask t, HkTaskStatus to) =>
        HousekeepingMath.CanMove(t.Status, to) ? null : Error.Conflict($"Room {t.RoomNumber} is {Label(t.Status)}; it cannot be marked {Label(to)}.");

    private static string Label(HkTaskStatus s) => s switch { HkTaskStatus.InProgress => "in progress", HkTaskStatus.Passed => "inspected", _ => s.ToString().ToLowerInvariant() };

    private async Task<string?> MyNameAsync(CancellationToken ct) =>
        _user.UserId is { } u ? (await _users.GetNamesAsync(new[] { u }, ct)).GetValueOrDefault(u) ?? _user.Username : _user.Username;

    public async Task<Result<HkTaskDto>> StartAsync(Guid id, CancellationToken ct)
    {
        var me = await MyNameAsync(ct);
        return await OnTaskAsync(id, true, (t, room) =>
    {
        if (t.Status == HkTaskStatus.InProgress) return Task.FromResult<Error?>(null);
        if (Move(t, HkTaskStatus.InProgress) is { } e) return Task.FromResult<Error?>(e);
        if (room.DoNotDisturb && t.Kind != HkTaskKind.Departure) return Task.FromResult<Error?>(Error.Conflict($"Room {room.Number} is on Do Not Disturb. Skip it and come back later."));
        t.Status = HkTaskStatus.InProgress; t.StartedAt = _clock.UtcNow; t.SkipReason = null;
        t.AssignedTo ??= _user.UserId; t.AssignedName ??= me;
        room.Housekeeping = HousekeepingStatus.Dirty;
        return Task.FromResult<Error?>(null);
    }, ct);
    }

    public Task<Result<HkTaskDto>> ToggleItemAsync(Guid id, Guid itemId, CancellationToken ct) => OnTaskAsync(id, true, (t, _) =>
    {
        var item = t.Items.FirstOrDefault(i => i.Id == itemId);
        if (item is null) return Task.FromResult<Error?>(Error.NotFound("Checklist item"));
        if (t.Status is HkTaskStatus.Passed) return Task.FromResult<Error?>(Error.Conflict("The room has been inspected."));
        item.Done = !item.Done;
        return Task.FromResult<Error?>(null);
    }, ct);

    public Task<Result<HkTaskDto>> CleanedAsync(Guid id, CancellationToken ct) => OnTaskAsync(id, true, async (t, room) =>
    {
        if (Move(t, HkTaskStatus.Cleaned) is { } e) return e;
        var left = t.Items.Where(i => !i.Done).Select(i => i.Label).ToList();
        if (left.Count > 0) return Error.Validation($"Finish the checklist first: {string.Join("; ", left.Take(3))}{(left.Count > 3 ? "…" : "")}");
        t.Status = HkTaskStatus.Cleaned; t.CleanedAt = _clock.UtcNow; t.CleanedBy = _user.UserId; t.StartedAt ??= t.CleanedAt;
        // Without inspections the clean is final.
        if (!await SettingAsync(t.BranchId, "housekeeping.inspection_required", true, ct)) { t.Status = HkTaskStatus.Passed; t.InspectedAt = t.CleanedAt; }
        room.Housekeeping = HousekeepingMath.RoomAfter(t.Status, room.Housekeeping);
        return null;
    }, ct);

    public Task<Result<HkTaskDto>> SkipAsync(Guid id, SkipTaskRequest r, CancellationToken ct) => OnTaskAsync(id, true, (t, _) =>
    {
        if (string.IsNullOrWhiteSpace(r.Reason)) return Task.FromResult<Error?>(Error.Validation("Say why the room was skipped (DND, guest declined…)."));
        if (Move(t, HkTaskStatus.Skipped) is { } e) return Task.FromResult<Error?>(e);
        t.Status = HkTaskStatus.Skipped; t.SkipReason = r.Reason.Trim();
        return Task.FromResult<Error?>(null);
    }, ct);

    /// <summary>Supervisor check: pass makes the room Inspected (ready to sell); fail sends it back to the attendant with the note.</summary>
    public async Task<Result<HkTaskDto>> InspectAsync(Guid id, InspectRequest r, CancellationToken ct)
    {
        Guid? notify = null; string? room = null;
        var me = await MyNameAsync(ct);
        var result = await OnTaskAsync(id, false, (t, rm) =>
        {
            if (t.Status != HkTaskStatus.Cleaned) return Task.FromResult<Error?>(Error.Conflict($"Room {t.RoomNumber} is not waiting for inspection."));
            if (!r.Passed && string.IsNullOrWhiteSpace(r.Note)) return Task.FromResult<Error?>(Error.Validation("Say what needs redoing."));
            if (t.CleanedBy == _user.UserId && !_user.Has(Permissions.HousekeepingAssign)) return Task.FromResult<Error?>(Error.Forbidden("Someone else must inspect your own room."));
            t.InspectedAt = _clock.UtcNow; t.InspectedBy = _user.UserId; t.InspectorName = me; t.InspectionNote = r.Note?.Trim();
            if (r.Passed) t.Status = HkTaskStatus.Passed;
            else
            {
                t.Status = HkTaskStatus.Pending; t.FailCount++; t.CleanedAt = null; t.StartedAt = null;
                foreach (var i in t.Items) i.Done = false;
                notify = t.AssignedTo; room = t.RoomNumber;
            }
            rm.Housekeeping = HousekeepingMath.RoomAfter(t.Status, rm.Housekeeping);
            return Task.FromResult<Error?>(null);
        }, ct);
        if (notify is { } u) await Push(u, "housekeeping.failed", new { taskId = id, room, note = r.Note }, ct);
        return result;
    }

    public async Task<Result<HkRoomDto>> SetDndAsync(Guid roomId, bool on, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var room = await _db.Rooms.FirstOrDefaultAsync(r => r.Id == roomId && r.BranchId == branch, ct);
        if (room is null) return Error.NotFound("Room");
        if (on && !room.IsOccupied) return Error.Conflict($"Room {room.Number} is empty.");
        room.DoNotDisturb = on; room.DndSince = on ? _clock.UtcNow : null;
        await _db.SaveChangesAsync(ct);
        await RoomChanged(room, ct);
        return (await BoardAsync(ct)).Rooms.First(r => r.RoomId == roomId);
    }

    // ================= checklists =================

    public async Task<IReadOnlyList<ChecklistDto>> ChecklistsAsync(CancellationToken ct)
    {
        var saved = await _db.HousekeepingChecklists.AsNoTracking().Where(c => c.CompanyId == CompanyId).ToListAsync(ct);
        return Enum.GetValues<HkTaskKind>().Select(k => new ChecklistDto(k, saved.FirstOrDefault(s => s.Kind == k)?.Items ?? DefaultChecklists[k].ToList())).ToList();
    }

    public async Task<Result<ChecklistDto>> SaveChecklistAsync(SaveChecklistRequest r, CancellationToken ct)
    {
        var items = r.Items.Select(i => i.Trim()).Where(i => i.Length > 0).Distinct().ToList();
        if (items.Count == 0) return Error.Validation("A checklist needs at least one step.");
        if (items.Any(i => i.Length > 128)) return Error.Validation("Keep each step under 128 characters.");
        var c = await _db.HousekeepingChecklists.FirstOrDefaultAsync(x => x.CompanyId == CompanyId && x.Kind == r.Kind, ct);
        if (c is null) { c = new HousekeepingChecklist { CompanyId = CompanyId, Kind = r.Kind }; _db.HousekeepingChecklists.Add(c); }
        c.Items = items;
        await _db.SaveChangesAsync(ct);
        return new ChecklistDto(c.Kind, c.Items);
    }

    // ================= minibar =================

    public async Task<IReadOnlyList<MinibarItemDto>> MinibarItemsAsync(CancellationToken ct) =>
        (await _db.MinibarItems.AsNoTracking().Where(i => i.CompanyId == CompanyId).OrderBy(i => i.SortOrder).ThenBy(i => i.Name).ToListAsync(ct))
        .Select(i => new MinibarItemDto(i.Id, i.Name, i.Price, i.Par, i.SortOrder, i.IsActive)).ToList();

    public async Task<Result<MinibarItemDto>> SaveMinibarItemAsync(Guid? id, SaveMinibarItemRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the item.");
        if (r.Price <= 0) return Error.Validation("The price must be more than zero.");
        if (r.Par < 0) return Error.Validation("Par cannot be negative.");
        MinibarItem? item;
        if (id is null) { item = new MinibarItem { CompanyId = CompanyId }; _db.MinibarItems.Add(item); }
        else if ((item = await _db.MinibarItems.FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == CompanyId, ct)) is null) return Error.NotFound("Minibar item");
        item.Name = r.Name.Trim(); item.Price = HousekeepingMath.R2(r.Price); item.Par = r.Par; item.SortOrder = r.SortOrder; item.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        return new MinibarItemDto(item.Id, item.Name, item.Price, item.Par, item.SortOrder, item.IsActive);
    }

    /// <summary>Charges what was taken from a room's minibar to the in-house guest's folio (prices tax inclusive). Idempotent by id.</summary>
    public async Task<Result<MinibarChargeDto>> ChargeMinibarAsync(MinibarChargeRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        if (await _db.MinibarCharges.AsNoTracking().AnyAsync(c => c.Id == r.Id, ct)) return (await MinibarChargesAsync(null, null, ct, r.Id)).First();
        var lines = r.Lines.Where(l => l.Qty > 0).GroupBy(l => l.ItemId).Select(g => (ItemId: g.Key, Qty: g.Sum(x => x.Qty))).ToList();
        if (lines.Count == 0) return Error.Validation("Count what was taken.");
        var room = await _db.Rooms.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.RoomId && x.BranchId == branch, ct);
        if (room is null) return Error.NotFound("Room");
        var stay = await _db.Stays.AsNoTracking().FirstOrDefaultAsync(s => s.RoomId == room.Id && s.Status == StayStatus.InHouse, ct);
        if (stay is null) return Error.Conflict($"No guest is checked in to room {room.Number}. Give the count to the front desk to post on the guest's bill.");
        var ids = lines.Select(l => l.ItemId).ToList();
        var items = await _db.MinibarItems.AsNoTracking().Where(i => i.CompanyId == CompanyId && ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        if (items.Count != ids.Count) return Error.Validation("Unknown minibar item.");
        var charge = new MinibarCharge { Id = r.Id, CompanyId = CompanyId, BranchId = branch, RoomId = room.Id, RoomNumber = room.Number, StayId = stay.Id, FolioId = stay.FolioId,
            PostedAt = _clock.UtcNow, PostedBy = _user.UserId };
        foreach (var (itemId, qty) in lines)
        {
            var it = items[itemId];
            charge.Lines.Add(new MinibarChargeLine { Charge = charge, ChargeId = charge.Id, ItemId = it.Id, Name = it.Name, Qty = qty, Price = it.Price });
        }
        charge.Total = HousekeepingMath.R2(charge.Lines.Sum(l => l.Qty * l.Price));
        _db.MinibarCharges.Add(charge);
        var summary = "Minibar: " + string.Join(", ", charge.Lines.Select(l => $"{l.Qty}× {l.Name}"));
        var posted = await _office.PostChargeAsync(stay.FolioId, new PostChargeRequest(r.Id, PostingKind.Extra, summary, 1, charge.Total, true, $"Room {room.Number}"), "minibar", charge.Id, ct);
        if (posted.IsFailure) { _db.ChangeTracker.Clear(); return posted.Error; }
        return (await MinibarChargesAsync(null, null, ct, r.Id)).First();
    }

    public async Task<IReadOnlyList<MinibarChargeDto>> MinibarChargesAsync(DateOnly? from, DateOnly? to, CancellationToken ct, Guid? id = null)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var q = _db.MinibarCharges.AsNoTracking().Include(c => c.Lines).Where(c => c.BranchId == branch);
        if (id is not null) q = q.Where(c => c.Id == id);
        else
        {
            var (start, end) = Range(from, to);
            q = q.Where(c => c.PostedAt >= start && c.PostedAt < end);
        }
        var list = await q.OrderByDescending(c => c.PostedAt).Take(500).ToListAsync(ct);
        var names = await _users.GetNamesAsync(list.Where(c => c.PostedBy != null).Select(c => c.PostedBy!.Value).Distinct(), ct);
        return list.Select(c => new MinibarChargeDto(c.Id, c.RoomNumber, c.FolioId, c.Total, c.PostedAt, c.PostedBy is { } u ? names.GetValueOrDefault(u) : null,
            c.Lines.Select(l => new MinibarChargeLineDto(l.ItemId, l.Name, l.Qty, l.Price)).ToList())).ToList();
    }

    public async Task<IReadOnlyList<MinibarConsumptionDto>> MinibarConsumptionAsync(DateOnly? from, DateOnly? to, CancellationToken ct) =>
        (await MinibarChargesAsync(from, to, ct)).SelectMany(c => c.Lines).GroupBy(l => (l.ItemId, l.Name))
            .Select(g => new MinibarConsumptionDto(g.Key.ItemId, g.Key.Name, g.Sum(l => l.Qty), HousekeepingMath.R2(g.Sum(l => l.Qty * l.Price))))
            .OrderByDescending(x => x.Qty).ToList();

    /// <summary>Local calendar days → UTC instants (end exclusive).</summary>
    private (DateTimeOffset Start, DateTimeOffset End) Range(DateOnly? from, DateOnly? to)
    {
        var f = from ?? Today; var t = (to ?? Today).AddDays(1);
        DateTimeOffset At(DateOnly d) { var local = d.ToDateTime(TimeOnly.MinValue); return new DateTimeOffset(local, _clock.TimeZone.GetUtcOffset(local)); }
        return (At(f), At(t));
    }

    // ================= lost & found =================

    private LostItemDto ToDto(LostItem i) => new(i.Id, i.Number, i.FoundOn, i.RoomId, i.RoomNumber, i.Place, i.Description, i.Category, i.FoundBy, i.StoredAt, i.Status,
        i.GuestName, i.ContactPhone, i.ReturnedTo, i.ReturnedAt, i.Notes, Math.Max(0, Today.DayNumber - i.FoundOn.DayNumber));

    public async Task<IReadOnlyList<LostItemDto>> LostItemsAsync(LostItemStatus? status, string? search, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var q = _db.LostItems.AsNoTracking().Where(i => i.BranchId == branch);
        if (status is not null) q = q.Where(i => i.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = $"%{search.Trim()}%";
            q = q.Where(i => EF.Functions.ILike(i.Description, s) || EF.Functions.ILike(i.Number, s) || (i.GuestName != null && EF.Functions.ILike(i.GuestName, s)) || (i.RoomNumber != null && EF.Functions.ILike(i.RoomNumber, s)));
        }
        return (await q.OrderByDescending(i => i.FoundOn).ThenByDescending(i => i.Number).Take(300).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<Result<LostItemDto>> SaveLostItemAsync(Guid? id, SaveLostItemRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        if (string.IsNullOrWhiteSpace(r.Description)) return Error.Validation("Describe the item.");
        if (string.IsNullOrWhiteSpace(r.FoundBy)) return Error.Validation("Who found it?");
        if (r.RoomId is null && string.IsNullOrWhiteSpace(r.Place)) return Error.Validation("Say which room or where it was found.");
        LostItem? item;
        if (id is null)
        {
            item = new LostItem { CompanyId = CompanyId, BranchId = branch, Number = await _numbers.NextAsync(branch, "LF", "LF", ct) };
            _db.LostItems.Add(item);
        }
        else if ((item = await _db.LostItems.FirstOrDefaultAsync(i => i.Id == id && i.BranchId == branch, ct)) is null) return Error.NotFound("Item");
        else if (item.Status != LostItemStatus.Stored) return Error.Conflict($"{item.Number} is already closed.");
        string? roomNumber = null;
        if (r.RoomId is { } rid)
        {
            var room = await _db.Rooms.AsNoTracking().FirstOrDefaultAsync(x => x.Id == rid && x.BranchId == branch, ct);
            if (room is null) return Error.Validation("Unknown room.");
            roomNumber = room.Number;
            // The last guest in the room is the likely owner.
            if (string.IsNullOrWhiteSpace(r.GuestName) && id is null)
                item.GuestName = await _db.Stays.AsNoTracking().Where(s => s.RoomId == rid).OrderByDescending(s => s.CheckedInAt).Select(s => s.GuestName).FirstOrDefaultAsync(ct);
        }
        item.FoundOn = r.FoundOn ?? Today; item.RoomId = r.RoomId; item.RoomNumber = roomNumber; item.Place = r.Place?.Trim(); item.Description = r.Description.Trim();
        item.Category = string.IsNullOrWhiteSpace(r.Category) ? "Other" : r.Category.Trim(); item.FoundBy = r.FoundBy.Trim(); item.StoredAt = r.StoredAt?.Trim();
        if (!string.IsNullOrWhiteSpace(r.GuestName)) item.GuestName = r.GuestName.Trim();
        item.ContactPhone = r.ContactPhone?.Trim(); item.Notes = r.Notes?.Trim();
        await _db.SaveChangesAsync(ct);
        return ToDto(item);
    }

    public async Task<Result<LostItemDto>> CloseLostItemAsync(Guid id, LostItemStatus status, string text, string? phone, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var item = await _db.LostItems.FirstOrDefaultAsync(i => i.Id == id && i.BranchId == branch, ct);
        if (item is null) return Error.NotFound("Item");
        if (item.Status != LostItemStatus.Stored) return Error.Conflict($"{item.Number} is already {item.Status.ToString().ToLowerInvariant()}.");
        if (string.IsNullOrWhiteSpace(text)) return Error.Validation(status == LostItemStatus.Returned ? "Who collected it?" : "Say how it was disposed of (donated, destroyed, handed to police…).");
        item.Status = status; item.ReturnedAt = _clock.UtcNow; item.ClosedBy = _user.UserId;
        if (status == LostItemStatus.Returned) { item.ReturnedTo = text.Trim(); if (!string.IsNullOrWhiteSpace(phone)) item.ContactPhone = phone.Trim(); }
        else item.Notes = string.IsNullOrWhiteSpace(item.Notes) ? text.Trim() : $"{item.Notes}\n{text.Trim()}";
        await _db.SaveChangesAsync(ct);
        return ToDto(item);
    }

    // ================= notifications =================

    private async Task Push(Guid user, string evt, object payload, CancellationToken ct)
    {
        try { await _notifier.UserAsync(user, evt, payload, ct); } catch { /* best effort */ }
    }

    private async Task RoomChanged(Room room, CancellationToken ct)
    {
        try { await _notifier.BranchAsync(room.BranchId, "housekeeping.room", new { roomId = room.Id, room.Number, status = room.Housekeeping.ToString(), dnd = room.DoNotDisturb }, ct); }
        catch { /* best effort */ }
    }
}
