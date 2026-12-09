using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Devices.Domain;
using Osampim.Modules.Devices.Persistence;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Devices.Services;

// ---------------- DTOs ----------------

public sealed record ClockDto(Guid Id, Guid BranchId, string BranchName, string SerialNumber, string Name, string Status, bool Online, DateTimeOffset? LastSeenAt, string? LastIp,
    bool LockToIp, string? AllowedIp, int PunchCount, DateTimeOffset? LastPunchAt, int CommandsWaiting, DateTimeOffset CreatedAt, DateTimeOffset? AcceptedAt, string? AcceptedByName);
public sealed record SaveClockRequest(string Name, Guid BranchId, bool LockToIp);
public sealed record ClockStaffDto(string EmployeeNumber, string Name, Guid? BranchId, int? Pin, bool Active);
public sealed record SetPinRequest(int Pin);
public sealed record SyncResultDto(int PinsGiven, int Queued, int Removed, int Clocks);
public sealed record PunchDto(Guid Id, string ClockName, int Pin, string? EmployeeNumber, string? Name, DateTimeOffset PunchedAt, string Outcome, DateTimeOffset ReceivedAt);
public sealed record CommandDto(Guid Id, int Seq, string Command, string Status, DateTimeOffset CreatedAt, DateTimeOffset? SentAt, DateTimeOffset? DoneAt, int? ReturnCode);

public sealed record KeyDto(Guid Id, Guid StayId, string RoomNumber, string GuestName, string? CardNumber, DateTimeOffset ValidFrom, DateTimeOffset ValidUntil, string Status,
    string Method, DateTimeOffset IssuedAt, string IssuedByName, string? Terminal, DateTimeOffset? ClosedAt, string? ClosedByName, string? ClosedReason, bool NeedsRecut);
public sealed record StayKeysDto(Guid StayId, string ReservationNumber, string RoomNumber, string GuestName, DateOnly Arrival, DateOnly Departure, bool InHouse,
    int ActiveKeys, bool NeedsRecut, IReadOnlyList<KeyDto> Keys, EncodeValues Encode);
/// <summary>What the desktop app hands the lock encoder: room, from, until (local, yyyy-MM-ddTHH:mm) and a short guest name.</summary>
public sealed record EncodeValues(string Room, string From, string Until, string Guest);
public sealed record InHouseKeysDto(Guid StayId, string RoomNumber, string GuestName, DateOnly Departure, int ActiveKeys, bool NeedsRecut);
public sealed record IssueKeysRequest(string Method, List<IssuedCard> Cards, string? Terminal);
public sealed record IssuedCard(string? CardNumber);
public sealed record CloseKeyRequest(string Status, string? Reason);

// ---------------- context ----------------

/// <summary>Who is asking, which branch, and now.</summary>
public sealed class DevicesContext
{
    private readonly ICurrentUser _user;
    private readonly IBranchDirectory _branches;
    private readonly IUserDirectory _users;
    private string? _name;

    public DevicesContext(ICurrentUser user, IClock clock, IBranchDirectory branches, IUserDirectory users, DevicesDbContext db)
    {
        _user = user; Clock = clock; _branches = branches; _users = users; Db = db;
    }

    public IClock Clock { get; }
    public DevicesDbContext Db { get; }
    public IBranchDirectory Branches => _branches;
    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public bool Has(string permission) => _user.Has(permission);

    public async Task<Guid> BranchAsync(Guid? asked, CancellationToken ct)
    {
        if (_user.BranchId is { } mine) return mine;
        if (asked is { } b && (await _branches.FindAsync(b, ct))?.CompanyId == CompanyId) return b;
        return (await _branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");
    }

    public async Task<string> NameAsync(CancellationToken ct)
    {
        if (_name is not null) return _name;
        if (_user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n)) return _name = n;
        return _name = _user.Username ?? "System";
    }

    public DateTime Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, Clock.TimeZone).DateTime;
    public DateTimeOffset FromLocal(DateTime local) => new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Clock.TimeZone.GetUtcOffset(local)).ToUniversalTime();
}

// ---------------- time clocks (managers) ----------------

/// <summary>Accepting clocks, giving staff their clock numbers, sending staff lists to the clocks, and the punch log.</summary>
public sealed class ClockService
{
    private readonly DevicesContext _c;
    private readonly IStaffClock _staff;
    public ClockService(DevicesContext c, IStaffClock staff) { _c = c; _staff = staff; }

    public async Task<IReadOnlyList<ClockDto>> ListAsync(CancellationToken ct)
    {
        var clocks = await _c.Db.Clocks.AsNoTracking().Where(x => x.CompanyId == _c.CompanyId).OrderBy(x => x.Status).ThenBy(x => x.Name).ToListAsync(ct);
        var ids = clocks.Select(x => x.Id).ToList();
        var waiting = await _c.Db.Commands.AsNoTracking().Where(x => ids.Contains(x.DeviceId) && (x.Status == CommandStatus.Queued || x.Status == CommandStatus.Sent))
            .GroupBy(x => x.DeviceId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var branches = (await _c.Branches.ListAsync(ct)).ToDictionary(b => b.BranchId, b => b.Name);
        var now = _c.Clock.UtcNow;
        return clocks.Select(x => Dto(x, branches.GetValueOrDefault(x.BranchId) ?? "", waiting.GetValueOrDefault(x.Id), now)).ToList();
    }

    internal static ClockDto Dto(ClockDevice x, string branch, int waiting, DateTimeOffset now) => new(x.Id, x.BranchId, branch, x.SerialNumber, x.Name, x.Status.ToString(),
        ZkMath.IsOnline(x.LastSeenAt, now), x.LastSeenAt, x.LastIp, x.LockToIp, x.AllowedIp, x.PunchCount, x.LastPunchAt, waiting, x.CreatedAt, x.AcceptedAt, x.AcceptedByName);

    public async Task<Result<ClockDto>> SaveAsync(Guid id, SaveClockRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 128) return Error.Validation("Give the clock a name (up to 128 characters).");
        var clock = await _c.Db.Clocks.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _c.CompanyId, ct);
        if (clock is null) return Error.NotFound("Clock");
        if ((await _c.Branches.FindAsync(r.BranchId, ct))?.CompanyId != _c.CompanyId) return Error.Validation("Choose a branch.");
        clock.Name = r.Name.Trim(); clock.BranchId = r.BranchId;
        clock.LockToIp = r.LockToIp;
        if (r.LockToIp && clock.AllowedIp is null) clock.AllowedIp = clock.LastIp;
        if (!r.LockToIp) clock.AllowedIp = null;
        await _c.Db.SaveChangesAsync(ct);
        return Result.Success(Dto(clock, (await _c.Branches.FindAsync(clock.BranchId, ct))?.Name ?? "", 0, _c.Clock.UtcNow));
    }

    /// <summary>Accept a clock that called in (it may then send punches), or turn one off.</summary>
    public async Task<Result<ClockDto>> SetStatusAsync(Guid id, bool active, CancellationToken ct)
    {
        var clock = await _c.Db.Clocks.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _c.CompanyId, ct);
        if (clock is null) return Error.NotFound("Clock");
        if (active && clock.Status != ClockStatus.Active)
        {
            clock.Status = ClockStatus.Active;
            clock.AcceptedAt ??= _c.Clock.UtcNow;
            clock.AcceptedByName = await _c.NameAsync(ct);
            if (clock.LockToIp) clock.AllowedIp = clock.LastIp;
        }
        else if (!active) clock.Status = ClockStatus.Disabled;
        await _c.Db.SaveChangesAsync(ct);
        return Result.Success(Dto(clock, (await _c.Branches.FindAsync(clock.BranchId, ct))?.Name ?? "", 0, _c.Clock.UtcNow));
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct)
    {
        var clock = await _c.Db.Clocks.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _c.CompanyId, ct);
        if (clock is null) return Result.Failure(Error.NotFound("Clock"));
        if (clock.Status == ClockStatus.Active || clock.PunchCount > 0) return Result.Failure(Error.Conflict("Turn the clock off instead: it has been in use and its punches are kept."));
        _c.Db.Commands.RemoveRange(await _c.Db.Commands.Where(x => x.DeviceId == id).ToListAsync(ct));
        _c.Db.Clocks.Remove(clock);
        await _c.Db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<ClockStaffDto>> StaffAsync(CancellationToken ct)
    {
        var staff = await _staff.ActiveStaffAsync(_c.CompanyId, ct);
        var users = await _c.Db.ClockUsers.AsNoTracking().Where(x => x.CompanyId == _c.CompanyId).ToListAsync(ct);
        var byNumber = users.ToDictionary(u => u.EmployeeNumber);
        var active = staff.Select(s => new ClockStaffDto(s.Number, s.Name, s.BranchId, byNumber.GetValueOrDefault(s.Number)?.Pin, true));
        var gone = users.Where(u => staff.All(s => s.Number != u.EmployeeNumber)).Select(u => new ClockStaffDto(u.EmployeeNumber, u.Name, null, u.Pin, false));
        return active.Concat(gone).OrderBy(x => !x.Active).ThenBy(x => x.EmployeeNumber).ToList();
    }

    /// <summary>Matches a staff member to the number they were already enrolled under on a clock.</summary>
    public async Task<Result> SetPinAsync(string employeeNumber, SetPinRequest r, CancellationToken ct)
    {
        if (r.Pin is < 1 or > 99_999_999) return Result.Failure(Error.Validation("A clock number is from 1 to 99999999."));
        var number = employeeNumber.Trim().ToUpperInvariant();
        var person = (await _staff.ActiveStaffAsync(_c.CompanyId, ct)).FirstOrDefault(s => s.Number == number);
        if (person is null) return Result.Failure(Error.NotFound("Active staff member"));
        var taken = await _c.Db.ClockUsers.FirstOrDefaultAsync(x => x.CompanyId == _c.CompanyId && x.Pin == r.Pin, ct);
        if (taken is not null && taken.EmployeeNumber != number) return Result.Failure(Error.Conflict($"Clock number {r.Pin} belongs to {taken.Name} ({taken.EmployeeNumber})."));
        var user = await _c.Db.ClockUsers.FirstOrDefaultAsync(x => x.CompanyId == _c.CompanyId && x.EmployeeNumber == number, ct);
        if (user is null) _c.Db.ClockUsers.Add(user = new ClockUser { CompanyId = _c.CompanyId, EmployeeNumber = number });
        user.Pin = r.Pin; user.Name = person.Name; user.UpdatedAt = _c.Clock.UtcNow;
        await _c.Db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>
    /// Gives every active staff member a clock number, and queues their names for the clocks at their branch; people who left are taken off every clock.
    /// Fingerprints and faces are enrolled on the clock itself, against the clock number.
    /// </summary>
    public async Task<SyncResultDto> SyncAsync(CancellationToken ct)
    {
        var company = _c.CompanyId;
        var now = _c.Clock.UtcNow;
        var staff = await _staff.ActiveStaffAsync(company, ct);
        var users = await _c.Db.ClockUsers.Where(x => x.CompanyId == company).ToListAsync(ct);
        var taken = users.Select(u => u.Pin).ToHashSet();
        var given = 0;
        foreach (var s in staff)
        {
            var u = users.FirstOrDefault(x => x.EmployeeNumber == s.Number);
            if (u is null)
            {
                u = new ClockUser { CompanyId = company, EmployeeNumber = s.Number, Pin = ZkMath.PickPin(s.Number, taken), Name = s.Name, UpdatedAt = now };
                taken.Add(u.Pin); users.Add(u); _c.Db.ClockUsers.Add(u); given++;
            }
            else if (u.Name != s.Name) { u.Name = s.Name; u.UpdatedAt = now; }
        }
        var clocks = await _c.Db.Clocks.Where(x => x.CompanyId == company && x.Status == ClockStatus.Active).ToListAsync(ct);
        var clockIds = clocks.Select(x => x.Id).ToList();
        var pending = await _c.Db.Commands.Where(x => clockIds.Contains(x.DeviceId) && x.Status == CommandStatus.Queued).ToListAsync(ct);
        var seqs = await _c.Db.Commands.Where(x => clockIds.Contains(x.DeviceId)).GroupBy(x => x.DeviceId).Select(g => new { g.Key, Max = g.Max(x => x.Seq) }).ToDictionaryAsync(x => x.Key, x => x.Max, ct);
        int queued = 0, removed = 0;
        foreach (var clock in clocks)
        {
            var seq = seqs.GetValueOrDefault(clock.Id);
            void Queue(string cmd)
            {
                if (pending.Any(p => p.DeviceId == clock.Id && p.Command == cmd)) return;
                var c = new ClockCommand { CompanyId = company, DeviceId = clock.Id, Seq = ++seq, Command = cmd, CreatedAt = now };
                _c.Db.Commands.Add(c); pending.Add(c);
            }
            foreach (var s in staff.Where(s => s.BranchId == clock.BranchId))
            {
                var u = users.First(x => x.EmployeeNumber == s.Number);
                Queue(ZkMath.AddUser(u.Pin, u.Name)); queued++;
            }
            foreach (var u in users.Where(u => staff.All(s => s.Number != u.EmployeeNumber)))
            {
                Queue(ZkMath.RemoveUser(u.Pin)); removed++;
            }
        }
        await _c.Db.SaveChangesAsync(ct);
        return new SyncResultDto(given, queued, removed, clocks.Count);
    }

    public async Task<IReadOnlyList<PunchDto>> PunchesAsync(DateOnly? day, CancellationToken ct)
    {
        var d = day ?? DateOnly.FromDateTime(_c.Clock.Now.DateTime);
        var from = _c.FromLocal(d.ToDateTime(TimeOnly.MinValue));
        var to = from.AddDays(1);
        var punches = await _c.Db.Punches.AsNoTracking().Where(x => x.CompanyId == _c.CompanyId && x.PunchedAt >= from && x.PunchedAt < to).OrderByDescending(x => x.PunchedAt).Take(1000).ToListAsync(ct);
        var clocks = await _c.Db.Clocks.AsNoTracking().Where(x => x.CompanyId == _c.CompanyId).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var users = await _c.Db.ClockUsers.AsNoTracking().Where(x => x.CompanyId == _c.CompanyId).ToDictionaryAsync(x => x.Pin, ct);
        return punches.Select(p => new PunchDto(p.Id, clocks.GetValueOrDefault(p.DeviceId) ?? "?", p.Pin, users.GetValueOrDefault(p.Pin)?.EmployeeNumber, users.GetValueOrDefault(p.Pin)?.Name,
            p.PunchedAt, p.Outcome, p.ReceivedAt)).ToList();
    }

    public async Task<IReadOnlyList<CommandDto>> CommandsAsync(Guid clockId, CancellationToken ct) =>
        (await _c.Db.Commands.AsNoTracking().Where(x => x.DeviceId == clockId && x.CompanyId == _c.CompanyId).OrderByDescending(x => x.Seq).Take(200).ToListAsync(ct))
        .Select(x => new CommandDto(x.Id, x.Seq, x.Command, x.Status.ToString(), x.CreatedAt, x.SentAt, x.DoneAt, x.ReturnCode)).ToList();
}

// ---------------- the clocks' own calls ----------------

/// <summary>Answers the clocks (no login: a clock is known by its serial number and must have been accepted by a manager).</summary>
public sealed class ClockProtocol
{
    private readonly DevicesDbContext _db;
    private readonly IClock _clock;
    private readonly IBranchDirectory _branches;
    private readonly IStaffClock _staff;
    private readonly IEnumerable<ILicenceGuard> _licence;
    private readonly ILogger<ClockProtocol> _log;

    public ClockProtocol(DevicesDbContext db, IClock clock, IBranchDirectory branches, IStaffClock staff, IEnumerable<ILicenceGuard> licence, ILogger<ClockProtocol> log)
    {
        _db = db; _clock = clock; _branches = branches; _staff = staff; _licence = licence; _log = log;
    }

    /// <summary>The most clocks that may wait to be accepted, so random callers cannot fill the table.</summary>
    public const int MaxPending = 20;

    public sealed record Reply(int Status, string Body);
    private static Reply Ok(string body) => new(200, body);
    private static Reply Refuse(int status, string why) => new(status, why);

    private async Task<(ClockDevice? Clock, Reply? Refusal)> IdentifyAsync(string? sn, string? ip, bool register, CancellationToken ct)
    {
        if (!ZkMath.ValidSerial(sn)) return (null, Refuse(400, "Bad serial number"));
        var licensed = true;
        foreach (var l in _licence) licensed &= await l.HasAsync("devices", ct);
        if (!licensed) return (null, Refuse(402, "Time clocks are not included in this licence"));
        var clock = await _db.Clocks.FirstOrDefaultAsync(x => x.SerialNumber == sn, ct);
        if (clock is null)
        {
            if (!register) return (null, Refuse(403, "Unknown clock"));
            if (await _db.Clocks.CountAsync(x => x.Status == ClockStatus.Pending, ct) >= MaxPending) return (null, Refuse(429, "Too many clocks waiting to be accepted"));
            var branch = await _branches.GetDefaultAsync(ct);
            if (branch is null) return (null, Refuse(503, "No branch is set up"));
            clock = new ClockDevice { CompanyId = branch.CompanyId, BranchId = branch.BranchId, SerialNumber = sn!, Name = $"Clock {sn}", CreatedAt = _clock.UtcNow };
            _db.Clocks.Add(clock);
            _log.LogInformation("New time clock {Serial} from {Ip} is waiting to be accepted", sn, ip);
        }
        if (clock.Status == ClockStatus.Disabled) return (null, Refuse(403, "Clock turned off"));
        if (clock.Status == ClockStatus.Active && clock.LockToIp && clock.AllowedIp is { } allowed && allowed != ip) return (null, Refuse(403, "Clock calling from another address"));
        clock.LastSeenAt = _clock.UtcNow; clock.LastIp = ip;
        return (clock, null);
    }

    /// <summary>GET /iclock/cdata — the clock's first call (and every restart): its options.</summary>
    public async Task<Reply> HandshakeAsync(string? sn, string? ip, CancellationToken ct)
    {
        var (clock, refusal) = await IdentifyAsync(sn, ip, register: true, ct);
        if (refusal is not null) return refusal;
        await _db.SaveChangesAsync(ct);
        var tz = _clock.TimeZone.GetUtcOffset(_clock.UtcNow).TotalHours;
        return Ok(ZkMath.Options(clock!.SerialNumber, clock.AttLogStamp, clock.OperLogStamp, tz));
    }

    /// <summary>POST /iclock/cdata?table=ATTLOG|OPERLOG|… — logs. Only accepted clocks; refusing makes the clock keep the punches and try again.</summary>
    public async Task<Reply> UploadAsync(string? sn, string? ip, string? table, string? stamp, string body, CancellationToken ct)
    {
        var (clock, refusal) = await IdentifyAsync(sn, ip, register: true, ct);
        if (refusal is not null) return refusal;
        if (clock!.Status != ClockStatus.Active)
        {
            await _db.SaveChangesAsync(ct);
            return Refuse(403, "Clock not accepted yet");
        }
        var kind = (table ?? "").ToUpperInvariant();
        if (kind != "ATTLOG")
        {
            if (kind == "OPERLOG" && !string.IsNullOrEmpty(stamp) && stamp.Length <= 32) clock.OperLogStamp = stamp;
            await _db.SaveChangesAsync(ct);
            return Ok($"OK: {ZkMath.CountLines(body)}");
        }
        var (punches, bad) = ZkMath.ParseAttLog(body);
        if (bad > 0) _log.LogWarning("Time clock {Serial} sent {Bad} line(s) that could not be read", clock.SerialNumber, bad);
        var now = _clock.UtcNow;
        var rows = punches.Select(p => (p, At: new DateTimeOffset(DateTime.SpecifyKind(p.LocalTime, DateTimeKind.Unspecified), _clock.TimeZone.GetUtcOffset(p.LocalTime)).ToUniversalTime())).ToList();
        var times = rows.Select(r => r.At).Distinct().ToList();
        var seen = await _db.Punches.Where(x => x.DeviceId == clock.Id && times.Contains(x.PunchedAt)).Select(x => new { x.Pin, x.PunchedAt }).ToListAsync(ct);
        var seenSet = seen.Select(x => (x.Pin, x.PunchedAt)).ToHashSet();
        var fresh = rows.Where(r => seenSet.Add((r.p.Pin, r.At))).ToList();
        var pins = fresh.Select(r => r.p.Pin).Distinct().ToList();
        var users = await _db.ClockUsers.AsNoTracking().Where(x => x.CompanyId == clock.CompanyId && pins.Contains(x.Pin)).ToDictionaryAsync(x => x.Pin, x => x.EmployeeNumber, ct);
        var cutoff = (clock.AcceptedAt ?? clock.CreatedAt).AddDays(-1);
        var records = new List<ClockPunch>();
        foreach (var (p, at) in fresh)
        {
            var outcome = at < cutoff ? "old" : users.ContainsKey(p.Pin) ? "pending" : "unknown";
            var row = new ClockPunch { CompanyId = clock.CompanyId, DeviceId = clock.Id, Pin = p.Pin, PunchedAt = at, State = p.State, Verify = p.Verify, Outcome = outcome, ReceivedAt = now };
            records.Add(row); _db.Punches.Add(row);
        }
        // One punch at a time so each row says whether it clocked in or out.
        foreach (var row in records.Where(r => r.Outcome == "pending").OrderBy(r => r.PunchedAt))
        {
            var number = users[row.Pin];
            var result = await _staff.RecordAsync(clock.CompanyId, new[] { new DevicePunch(number, TimeZoneInfo.ConvertTime(row.PunchedAt, _clock.TimeZone).DateTime) }, ct);
            row.Outcome = result.Unknown.Count > 0 ? "unknown" : result.Repeats > 0 ? "repeat" : "recorded";
        }
        clock.PunchCount += records.Count;
        if (records.Count > 0) clock.LastPunchAt = records.Max(r => r.PunchedAt);
        if (!string.IsNullOrEmpty(stamp) && stamp.Length <= 32) clock.AttLogStamp = stamp;
        await _db.SaveChangesAsync(ct);
        return Ok($"OK: {punches.Count}");
    }

    /// <summary>GET /iclock/getrequest — commands waiting for the clock (a few at a time).</summary>
    public async Task<Reply> CommandsAsync(string? sn, string? ip, CancellationToken ct)
    {
        var (clock, refusal) = await IdentifyAsync(sn, ip, register: true, ct);
        if (refusal is not null) return refusal;
        if (clock!.Status != ClockStatus.Active) { await _db.SaveChangesAsync(ct); return Ok("OK"); }
        var now = _clock.UtcNow;
        // A command sent but never answered (the clock restarted) goes again after ten minutes.
        var due = await _db.Commands.Where(x => x.DeviceId == clock.Id && (x.Status == CommandStatus.Queued || (x.Status == CommandStatus.Sent && x.SentAt < now.AddMinutes(-10))))
            .OrderBy(x => x.Seq).Take(20).ToListAsync(ct);
        foreach (var c in due) { c.Status = CommandStatus.Sent; c.SentAt = now; }
        await _db.SaveChangesAsync(ct);
        return Ok(ZkMath.Commands(due.Select(c => (c.Seq, c.Command))));
    }

    /// <summary>POST /iclock/devicecmd — how the commands went.</summary>
    public async Task<Reply> ResultsAsync(string? sn, string? ip, string body, CancellationToken ct)
    {
        var (clock, refusal) = await IdentifyAsync(sn, ip, register: false, ct);
        if (refusal is not null) return refusal;
        var results = ZkMath.ParseResults(body);
        var seqs = results.Select(r => r.Seq).ToList();
        var cmds = await _db.Commands.Where(x => x.DeviceId == clock!.Id && seqs.Contains(x.Seq)).ToListAsync(ct);
        foreach (var (seq, ret) in results)
            if (cmds.FirstOrDefault(c => c.Seq == seq) is { } c) { c.Status = ret >= 0 ? CommandStatus.Done : CommandStatus.Failed; c.ReturnCode = ret; c.DoneAt = _clock.UtcNow; }
        await _db.SaveChangesAsync(ct);
        return Ok("OK");
    }
}

// ---------------- room keys ----------------

/// <summary>Room key cards: cut (through the lock encoder on the desktop app, or on the lock vendor's program and recorded here), handed back, lost, voided; they expire when the guest leaves the room.</summary>
public sealed class KeyService
{
    private readonly DevicesContext _c;
    private readonly IStayKeys _stays;
    public KeyService(DevicesContext c, IStayKeys stays) { _c = c; _stays = stays; }

    private DateTimeOffset Until(StayKeyInfo s) => _c.FromLocal(KeyMath.ValidUntilLocal(s.Departure, s.CheckOutTime));

    private static KeyDto Dto(KeyCard k, DateTimeOffset? stayEnds) => new(k.Id, k.StayId, k.RoomNumber, k.GuestName, k.CardNumber, k.ValidFrom, k.ValidUntil, k.Status.ToString(), k.Method,
        k.IssuedAt, k.IssuedByName, k.Terminal, k.ClosedAt, k.ClosedByName, k.ClosedReason, k.Status == KeyStatus.Active && stayEnds is { } e && KeyMath.NeedsRecut(k.ValidUntil, e));

    public async Task<IReadOnlyList<InHouseKeysDto>> InHouseAsync(Guid? branchId, CancellationToken ct)
    {
        var branch = await _c.BranchAsync(branchId, ct);
        var stays = await _stays.InHouseAsync(_c.CompanyId, branch, ct);
        var ids = stays.Select(s => s.StayId).ToList();
        var keys = await _c.Db.Keys.AsNoTracking().Where(k => ids.Contains(k.StayId) && k.Status == KeyStatus.Active).ToListAsync(ct);
        return stays.Select(s =>
        {
            var mine = keys.Where(k => k.StayId == s.StayId).ToList();
            var until = Until(s);
            return new InHouseKeysDto(s.StayId, s.RoomNumber, s.GuestName, s.Departure, mine.Count, mine.Any(k => KeyMath.NeedsRecut(k.ValidUntil, until)));
        }).ToList();
    }

    public async Task<Result<StayKeysDto>> StayAsync(Guid stayId, CancellationToken ct)
    {
        var s = await _stays.FindAsync(_c.CompanyId, stayId, ct);
        if (s is null) return Error.NotFound("Stay");
        var keys = await _c.Db.Keys.AsNoTracking().Where(k => k.StayId == stayId).OrderByDescending(k => k.IssuedAt).ToListAsync(ct);
        var until = Until(s);
        var now = _c.Local(_c.Clock.UtcNow);
        var from = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
        var dtos = keys.Select(k => Dto(k, until)).ToList();
        return new StayKeysDto(s.StayId, s.ReservationNumber, s.RoomNumber, s.GuestName, s.Arrival, s.Departure, s.InHouse, dtos.Count(k => k.Status == "Active"), dtos.Any(k => k.NeedsRecut), dtos,
            new EncodeValues(s.RoomNumber, KeyMath.EncoderTime(from), KeyMath.EncoderTime(KeyMath.ValidUntilLocal(s.Departure, s.CheckOutTime)), KeyMath.EncoderGuest(s.GuestName)));
    }

    public async Task<Result<IReadOnlyList<KeyDto>>> IssueAsync(Guid stayId, IssueKeysRequest r, CancellationToken ct)
    {
        if (r.Method is not ("Encoder" or "Manual")) return Error.Validation("Method is Encoder or Manual.");
        if (r.Cards is null || r.Cards.Count is < 1 or > 6) return Error.Validation("Record from 1 to 6 cards at a time.");
        var s = await _stays.FindAsync(_c.CompanyId, stayId, ct);
        if (s is null) return Error.NotFound("Stay");
        if (!s.InHouse) return Error.Conflict("Keys are only cut for guests who are checked in.");
        var active = await _c.Db.Keys.CountAsync(k => k.StayId == stayId && k.Status == KeyStatus.Active, ct);
        if (active + r.Cards.Count > KeyMath.MaxActivePerStay) return Error.Conflict($"A room may have at most {KeyMath.MaxActivePerStay} working keys; close the old ones first.");
        var cards = r.Cards.Select(c => KeyMath.CleanCard(c.CardNumber)).ToList();
        if (cards.Where(c => c is not null).GroupBy(c => c).Any(g => g.Count() > 1)) return Error.Validation("The same card number is listed twice.");
        var numbers = cards.Where(c => c is not null).ToList();
        var inUse = await _c.Db.Keys.Where(k => k.CompanyId == _c.CompanyId && k.Status == KeyStatus.Active && numbers.Contains(k.CardNumber) && k.StayId != stayId).Select(k => new { k.CardNumber, k.RoomNumber }).FirstOrDefaultAsync(ct);
        if (inUse is not null) return Error.Conflict($"Card {inUse.CardNumber} is still recorded as a working key for room {inUse.RoomNumber}. Close it there first.");
        var now = _c.Clock.UtcNow;
        var by = await _c.NameAsync(ct);
        var list = cards.Select(card => new KeyCard
        {
            CompanyId = _c.CompanyId, BranchId = s.BranchId, StayId = s.StayId, ReservationId = s.ReservationId, RoomId = s.RoomId, RoomNumber = s.RoomNumber, GuestName = s.GuestName,
            CardNumber = card, ValidFrom = now, ValidUntil = Until(s), Method = r.Method, IssuedAt = now, IssuedByName = by, Terminal = r.Terminal?.Trim() is { Length: > 0 and <= 64 } t ? t : null
        }).ToList();
        _c.Db.Keys.AddRange(list);
        await _c.Db.SaveChangesAsync(ct);
        return Result.Success<IReadOnlyList<KeyDto>>(list.Select(k => Dto(k, null)).ToList());
    }

    public async Task<Result<KeyDto>> CloseAsync(Guid id, CloseKeyRequest r, CancellationToken ct)
    {
        if (!Enum.TryParse<KeyStatus>(r.Status, true, out var status) || status is KeyStatus.Active or KeyStatus.Expired) return Error.Validation("Choose Returned, Lost or Voided.");
        if (status != KeyStatus.Returned && string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say what happened.");
        var key = await _c.Db.Keys.FirstOrDefaultAsync(k => k.Id == id && k.CompanyId == _c.CompanyId, ct);
        if (key is null) return Error.NotFound("Key");
        if (key.Status != KeyStatus.Active && !(key.Status == KeyStatus.Expired && status == KeyStatus.Returned)) return Error.Conflict($"This key is already {key.Status.ToString().ToLowerInvariant()}.");
        key.Status = status; key.ClosedAt = _c.Clock.UtcNow; key.ClosedByName = await _c.NameAsync(ct);
        key.ClosedReason = string.IsNullOrWhiteSpace(r.Reason) ? (status == KeyStatus.Returned ? "Handed back" : null) : r.Reason.Trim()[..Math.Min(256, r.Reason.Trim().Length)];
        if (status == KeyStatus.Lost) key.Raise(new KeyCardLost(key.CompanyId, key.BranchId, key.Id, key.RoomNumber, key.GuestName, key.CardNumber));
        await _c.Db.SaveChangesAsync(ct);
        return Result.Success(Dto(key, null));
    }

    public async Task<IReadOnlyList<KeyDto>> LogAsync(DateOnly? from, DateOnly? to, string? status, Guid? branchId, CancellationToken ct)
    {
        var branch = await _c.BranchAsync(branchId, ct);
        var f = _c.FromLocal((from ?? DateOnly.FromDateTime(_c.Clock.Now.DateTime).AddDays(-6)).ToDateTime(TimeOnly.MinValue));
        var t = _c.FromLocal((to ?? DateOnly.FromDateTime(_c.Clock.Now.DateTime)).AddDays(1).ToDateTime(TimeOnly.MinValue));
        var q = _c.Db.Keys.AsNoTracking().Where(k => k.CompanyId == _c.CompanyId && k.BranchId == branch && k.IssuedAt >= f && k.IssuedAt < t);
        if (Enum.TryParse<KeyStatus>(status, true, out var st)) q = q.Where(k => k.Status == st);
        return (await q.OrderByDescending(k => k.IssuedAt).Take(1000).ToListAsync(ct)).Select(k => Dto(k, null)).ToList();
    }
}

/// <summary>When a guest leaves a room (check-out or room move), their keys to it stop counting as working keys.</summary>
public sealed class KeyExpiryHandler : IDomainEventHandler<StayRoomReleased>
{
    private readonly DevicesDbContext _db;
    private readonly IClock _clock;
    public KeyExpiryHandler(DevicesDbContext db, IClock clock) { _db = db; _clock = clock; }

    public async Task HandleAsync(StayRoomReleased e, CancellationToken ct)
    {
        var keys = await _db.Keys.Where(k => k.StayId == e.StayId && k.RoomId == e.RoomId && k.Status == KeyStatus.Active).ToListAsync(ct);
        foreach (var k in keys)
        {
            k.Status = KeyStatus.Expired; k.ClosedAt = _clock.UtcNow; k.ClosedByName = "System";
            k.ClosedReason = e.Reason == "room move" ? "Guest moved to another room — not handed back" : "Guest checked out — not handed back";
        }
        if (keys.Count > 0) await _db.SaveChangesAsync(ct);
    }
}

// ---------------- background ----------------

/// <summary>Every five minutes: tells managers (once per outage) about time clocks that stopped calling in.</summary>
public sealed class DevicesWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<DevicesWorker> _log;
    public DevicesWorker(IServiceScopeFactory scopes, ILogger<DevicesWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await CheckAsync(scope.ServiceProvider, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Time clock check failed"); }
            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        }
    }

    public static async Task<int> CheckAsync(IServiceProvider sp, CancellationToken ct)
    {
        var db = sp.GetRequiredService<DevicesDbContext>();
        var now = sp.GetRequiredService<IClock>().UtcNow;
        var since = now - ZkMath.OfflineAfter;
        var clocks = await db.Clocks.Where(x => x.Status == ClockStatus.Active && x.LastSeenAt != null && x.LastSeenAt < since).ToListAsync(ct);
        var told = 0;
        foreach (var c in clocks.Where(c => ZkMath.ShouldAlert(c.LastSeenAt, c.OfflineAlertedAt, now)))
        {
            c.OfflineAlertedAt = now;
            var seen = TimeZoneInfo.ConvertTime(c.LastSeenAt!.Value, sp.GetRequiredService<IClock>().TimeZone);
            c.Raise(new ClockWentOffline(c.CompanyId, c.BranchId, c.Id, c.Name, c.LastSeenAt));
            foreach (var inbox in sp.GetServices<IInbox>())
                await inbox.SendToPermissionAsync(c.CompanyId, c.BranchId, Permissions.DevicesManage,
                    new InboxItem($"Time clock offline: {c.Name}", $"{c.Name} has not been in touch since {seen:dd MMM HH:mm}. Punches wait on the clock until it reconnects; check its power and network.",
                        "/settings/devices", "warning", "devices"), ct);
            told++;
        }
        if (told > 0) await db.SaveChangesAsync(ct);
        return told;
    }
}
