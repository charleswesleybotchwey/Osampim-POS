using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Automation.Domain;
using Osampim.Modules.Automation.Persistence;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Automation.Services;

// ---------------- DTOs ----------------

public sealed record InboxDto(Guid Id, string Title, string Body, string? Link, string Severity, string? Source, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);
public sealed record InboxPageDto(int Unread, int OpenTasks, IReadOnlyList<InboxDto> Items);
public sealed record TaskDto(Guid Id, string Title, string Details, string? Link, DateTimeOffset DueAt, bool Overdue, string Status, IReadOnlyList<string> AssignedTo,
    DateTimeOffset CreatedAt, DateTimeOffset? DoneAt, string? DoneByName, string? Note, string? RuleName);
public sealed record DoneRequest(string? Note);

public sealed record RuleDto(Guid Id, string Name, Guid? BranchId, string Trigger, string TriggerLabel, bool MatchAll, IReadOnlyList<Condition> Conditions, IReadOnlyList<RuleAction> Actions,
    bool Active, int CooldownMinutes, DateTimeOffset CreatedAt, string CreatedByName, DateTimeOffset? UpdatedAt, string? UpdatedByName, int RunCount, DateTimeOffset? LastRunAt, string? LastError);
public sealed record SaveRuleRequest(string Name, Guid? BranchId, string Trigger, bool MatchAll, List<Condition>? Conditions, List<RuleAction>? Actions, bool Active, int CooldownMinutes);
public sealed record RunDto(Guid Id, string Summary, string Outcome, string? Detail, DateTimeOffset At);
public sealed record CatalogueDto(IReadOnlyList<TriggerDef> Triggers, IReadOnlyList<RoleRef> Roles, IReadOnlyList<UserRef> Users, IReadOnlyList<BranchRefDto> Branches);
public sealed record BranchRefDto(Guid Id, string Name);
public sealed record TestRuleRequest(SaveRuleRequest Rule, Dictionary<string, string>? Values);
public sealed record TestRuleResult(bool Matches, IReadOnlyList<string> Conditions, IReadOnlyList<string> Actions, string? Problem);

public sealed record FieldDto(Guid Id, string Entity, string Key, string Label, string Type, IReadOnlyList<string> Options, int Sort, bool Active);
public sealed record SaveFieldRequest(string Entity, string Label, string Type, List<string>? Options, int Sort, bool Active);
public sealed record FieldValueDto(Guid FieldId, string Key, string Label, string Type, IReadOnlyList<string> Options, string? Value, DateTimeOffset? UpdatedAt, string? UpdatedByName);
public sealed record RecordFieldsDto(string Entity, Guid RecordId, bool CanEdit, IReadOnlyList<FieldValueDto> Fields);
public sealed record SaveValuesRequest(Dictionary<Guid, string?> Values);

// ---------------- context ----------------

public sealed class AutomationContext
{
    private readonly ICurrentUser _user;
    private readonly IUserDirectory _users;
    private string? _name;

    public AutomationContext(ICurrentUser user, IClock clock, IUserDirectory users, IBranchDirectory branches, AutomationDbContext db)
    {
        _user = user; Clock = clock; _users = users; Branches = branches; Db = db;
    }

    public IClock Clock { get; }
    public AutomationDbContext Db { get; }
    public IBranchDirectory Branches { get; }
    public IUserDirectory Users => _users;
    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public Guid UserId => _user.UserId ?? throw new InvalidOperationException("No user in token.");
    public Guid? BranchId => _user.BranchId;
    public bool Has(string permission) => _user.Has(permission);
    public bool HasAny(IEnumerable<string> permissions) => permissions.Any(_user.Has);

    public async Task<string> NameAsync(CancellationToken ct)
    {
        if (_name is not null) return _name;
        if (_user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n)) return _name = n;
        return _name = _user.Username ?? "System";
    }
}

// ---------------- inbox ----------------

/// <summary>The notification inbox: notices land here (and are pushed to open screens at once).</summary>
public sealed class InboxService : IInbox
{
    private readonly AutomationDbContext _db;
    private readonly IClock _clock;
    private readonly IUserDirectory _users;
    private readonly INotifier _notifier;
    private readonly ILogger<InboxService> _log;

    public InboxService(AutomationDbContext db, IClock clock, IUserDirectory users, INotifier notifier, ILogger<InboxService> log)
    {
        _db = db; _clock = clock; _users = users; _notifier = notifier; _log = log;
    }

    public const int MaxRecipients = 200;

    internal static InboxDto Dto(InboxMessage m) => new(m.Id, m.Title, m.Body, m.Link, m.Severity, m.Source, m.CreatedAt, m.ReadAt);

    public async Task SendAsync(Guid companyId, IReadOnlyCollection<Guid> userIds, InboxItem item, CancellationToken ct)
    {
        try
        {
            var now = _clock.UtcNow;
            var rows = userIds.Distinct().Take(MaxRecipients).Select(u => new InboxMessage
            {
                CompanyId = companyId, UserId = u, Title = AutomationMath.Cut(item.Title.Trim(), 200), Body = AutomationMath.Cut(item.Body.Trim(), 2000),
                Link = item.Link is { Length: > 0 and <= 256 } l && l.StartsWith('/') ? l : null,
                Severity = AutomationMath.Severities.Contains(item.Severity) ? item.Severity : "info", Source = item.Source is { Length: <= 64 } s ? s : null, CreatedAt = now
            }).ToList();
            if (rows.Count == 0) return;
            _db.Inbox.AddRange(rows);
            await _db.SaveChangesAsync(ct);
            foreach (var r in rows) await _notifier.UserAsync(r.UserId, "inbox", Dto(r), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Could not deliver inbox notice {Title}", item.Title); }
    }

    public async Task SendToPermissionAsync(Guid companyId, Guid? branchId, string permission, InboxItem item, CancellationToken ct)
    {
        var people = await _users.WithPermissionAsync(permission, branchId, ct);
        await SendAsync(companyId, people.Select(p => p.Id).ToList(), item, ct);
    }
}

/// <summary>A person's own inbox and tasks.</summary>
public sealed class MyInboxService
{
    private readonly AutomationContext _c;
    public MyInboxService(AutomationContext c) => _c = c;

    public async Task<InboxPageDto> ListAsync(bool unreadOnly, int take, CancellationToken ct)
    {
        var me = _c.UserId;
        var q = _c.Db.Inbox.AsNoTracking().Where(m => m.UserId == me);
        if (unreadOnly) q = q.Where(m => m.ReadAt == null);
        var items = await q.OrderByDescending(m => m.CreatedAt).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        var unread = await _c.Db.Inbox.CountAsync(m => m.UserId == me && m.ReadAt == null, ct);
        var mine = me.ToString();
        var tasks = await _c.Db.Tasks.CountAsync(t => t.CompanyId == _c.CompanyId && t.Status == FollowUpStatus.Open && t.UserIds.Contains(mine), ct);
        return new InboxPageDto(unread, tasks, items.Select(InboxService.Dto).ToList());
    }

    public async Task<Result> ReadAsync(Guid id, CancellationToken ct)
    {
        var m = await _c.Db.Inbox.FirstOrDefaultAsync(x => x.Id == id && x.UserId == _c.UserId, ct);
        if (m is null) return Result.Failure(Error.NotFound("Notice"));
        m.ReadAt ??= _c.Clock.UtcNow;
        await _c.Db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<int> ReadAllAsync(CancellationToken ct)
    {
        var me = _c.UserId;
        var list = await _c.Db.Inbox.Where(m => m.UserId == me && m.ReadAt == null).ToListAsync(ct);
        foreach (var m in list) m.ReadAt = _c.Clock.UtcNow;
        await _c.Db.SaveChangesAsync(ct);
        return list.Count;
    }

    /// <summary>My open tasks (and recent done ones); managers of rules see everyone's.</summary>
    public async Task<IReadOnlyList<TaskDto>> TasksAsync(bool all, bool open, CancellationToken ct)
    {
        var mine = _c.UserId.ToString();
        var q = _c.Db.Tasks.AsNoTracking().Where(t => t.CompanyId == _c.CompanyId);
        if (!(all && _c.Has(Permissions.AutomationManage))) q = q.Where(t => t.UserIds.Contains(mine));
        q = open ? q.Where(t => t.Status == FollowUpStatus.Open) : q.Where(t => t.Status != FollowUpStatus.Open);
        return await DtosAsync(await q.OrderBy(t => t.Status).ThenBy(t => t.DueAt).Take(300).ToListAsync(ct), ct);
    }

    private async Task<IReadOnlyList<TaskDto>> DtosAsync(IReadOnlyList<FollowUp> list, CancellationToken ct)
    {
        var ids = list.SelectMany(t => t.UserIds).Distinct().Select(Guid.Parse).ToList();
        var names = await _c.Users.GetNamesAsync(ids, ct);
        var ruleIds = list.Where(t => t.RuleId != null).Select(t => t.RuleId!.Value).Distinct().ToList();
        var rules = await _c.Db.Rules.AsNoTracking().Where(r => ruleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        var now = _c.Clock.UtcNow;
        return list.Select(t => new TaskDto(t.Id, t.Title, t.Details, t.Link, t.DueAt, t.Status == FollowUpStatus.Open && AutomationMath.IsOverdue(t.DueAt, now), t.Status.ToString(),
            t.UserIds.Select(u => names.GetValueOrDefault(Guid.Parse(u)) ?? "?").ToList(), t.CreatedAt, t.DoneAt, t.DoneByName, t.Note,
            t.RuleId is { } r ? rules.GetValueOrDefault(r) : null)).ToList();
    }

    public async Task<Result<TaskDto>> DoneAsync(Guid id, DoneRequest r, CancellationToken ct)
    {
        var t = await _c.Db.Tasks.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _c.CompanyId, ct);
        if (t is null) return Error.NotFound("Task");
        if (!t.UserIds.Contains(_c.UserId.ToString()) && !_c.Has(Permissions.AutomationManage)) return Error.Forbidden("This task was given to someone else.");
        if (t.Status != FollowUpStatus.Open) return Error.Conflict("This task is already closed.");
        if ((r.Note ?? "").Length > 512) return Error.Validation("A note is at most 512 characters.");
        t.Status = FollowUpStatus.Done; t.DoneAt = _c.Clock.UtcNow; t.DoneByName = await _c.NameAsync(ct); t.Note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        await _c.Db.SaveChangesAsync(ct);
        return (await DtosAsync(new[] { t }, ct))[0];
    }
}

// ---------------- the rule engine ----------------

/// <summary>Runs the company's active rules for an event: each matching rule acts once per event, respecting its quiet time.</summary>
public sealed class RuleEngine
{
    private readonly AutomationDbContext _db;
    private readonly IClock _clock;
    private readonly IUserDirectory _users;
    private readonly IInbox _inbox;
    private readonly IEnumerable<ITransactionalMessages> _messages;
    private readonly ILogger<RuleEngine> _log;

    public RuleEngine(AutomationDbContext db, IClock clock, IUserDirectory users, IInbox inbox, IEnumerable<ITransactionalMessages> messages, ILogger<RuleEngine> log)
    {
        _db = db; _clock = clock; _users = users; _inbox = inbox; _messages = messages; _log = log;
    }

    public async Task<int> RunAsync(EventFacts f, CancellationToken ct)
    {
        var rules = await _db.Rules.Where(r => r.CompanyId == f.CompanyId && r.Active && r.Trigger == f.Trigger && (r.BranchId == null || r.BranchId == f.BranchId)).ToListAsync(ct);
        if (rules.Count == 0) return 0;
        var key = AutomationMath.EventKey(f);
        var summary = AutomationMath.Summary(f);
        var acted = 0;
        foreach (var rule in rules)
        {
            if (!AutomationMath.Matches(rule.MatchAll, AutomationMath.FromJson<Condition>(rule.ConditionsJson), f.Values)) continue;
            if (await _db.Runs.AnyAsync(x => x.RuleId == rule.Id && x.EventKey == key, ct)) continue;
            var now = _clock.UtcNow;
            var run = new RuleRun { CompanyId = f.CompanyId, RuleId = rule.Id, EventKey = key, Trigger = f.Trigger, Summary = summary, At = now };
            if (rule.CooldownMinutes > 0 && rule.LastRunAt is { } last && now - last < TimeSpan.FromMinutes(rule.CooldownMinutes))
            {
                run.Outcome = "Quiet";
                run.Detail = $"Within the {rule.CooldownMinutes}-minute quiet time after the last run.";
            }
            else
            {
                try
                {
                    var done = await ActAsync(rule, f, key, ct);
                    run.Outcome = "Done"; run.Detail = AutomationMath.Cut(string.Join("; ", done), 1024);
                    rule.RunCount++; rule.LastRunAt = now; rule.LastError = null;
                    acted++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.LogWarning(ex, "Rule {Rule} failed on {Trigger}", rule.Name, f.Trigger);
                    run.Outcome = "Failed"; run.Detail = AutomationMath.Cut(ex.Message, 1024);
                    rule.LastError = AutomationMath.Cut(ex.Message, 512);
                }
            }
            _db.Runs.Add(run);
            try { await _db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { _db.ChangeTracker.Clear(); }   // the same event handled at once elsewhere: it acted there
        }
        return acted;
    }

    private async Task<List<Guid>> PeopleAsync(RuleAction a, Guid? branch, CancellationToken ct)
    {
        var people = new HashSet<Guid>();
        if (a.RoleIds is { Count: > 0 } roles) foreach (var u in await _users.InRolesAsync(roles, branch, ct)) people.Add(u.Id);
        if (a.UserIds is { Count: > 0 } chosen)
        {
            var active = (await _users.ActiveAsync(null, ct)).Select(u => u.Id).ToHashSet();
            foreach (var u in chosen.Where(active.Contains)) people.Add(u);
        }
        return people.ToList();
    }

    private async Task<List<string>> ActAsync(Rule rule, EventFacts f, string key, CancellationToken ct)
    {
        var done = new List<string>();
        var actions = AutomationMath.FromJson<RuleAction>(rule.ActionsJson);
        var values = new Dictionary<string, object?>(f.Values) { ["rule"] = rule.Name };
        for (var i = 0; i < actions.Count; i++)
        {
            var a = actions[i];
            var title = AutomationMath.Render(a.Title ?? "", values);
            var body = AutomationMath.Render(a.Body ?? "", values);
            switch (a.Kind)
            {
                case "notify":
                {
                    var people = await PeopleAsync(a, f.BranchId, ct);
                    await _inbox.SendAsync(f.CompanyId, people, new InboxItem(title, body.Length > 0 ? body : AutomationMath.Summary(f), f.Link, a.Severity ?? "info", "rule"), ct);
                    done.Add($"told {people.Count} {(people.Count == 1 ? "person" : "people")}");
                    break;
                }
                case "message":
                {
                    var sender = _messages.FirstOrDefault() ?? throw new InvalidOperationException("Messaging is not available on this installation.");
                    var subject = a.Subject is null ? null : AutomationMath.Render(a.Subject, values);
                    var ok = await sender.QueueAsync(new TransactionalMessage(f.CompanyId, null, a.Channel!, a.To!.Trim(), subject, body, $"rule:{rule.Id:N}:{key[..24]}:{i}"), ct);
                    if (!ok) throw new InvalidOperationException($"\"{a.To}\" cannot receive a {a.Channel} message.");
                    done.Add($"{a.Channel} to {a.To}");
                    break;
                }
                case "task":
                {
                    var people = await PeopleAsync(a, f.BranchId, ct);
                    if (people.Count == 0) { done.Add("task not given: nobody in the chosen roles"); break; }
                    var due = _clock.UtcNow.AddHours(a.DueHours ?? 24);
                    var task = new FollowUp
                    {
                        CompanyId = f.CompanyId, BranchId = f.BranchId, RuleId = rule.Id, Title = AutomationMath.Cut(title, 200), Details = AutomationMath.Cut(body, 2000), Link = f.Link,
                        UserIds = people.Select(p => p.ToString()).ToList(), DueAt = due, CreatedAt = _clock.UtcNow
                    };
                    _db.Tasks.Add(task);
                    await _db.SaveChangesAsync(ct);
                    await _inbox.SendAsync(f.CompanyId, people, new InboxItem($"New task: {task.Title}", AutomationMath.Cut($"{task.Details}\nDue {TimeZoneInfo.ConvertTime(due, _clock.TimeZone):ddd d MMM HH:mm}.".Trim(), 2000), "/inbox", "info", "task"), ct);
                    done.Add($"task for {people.Count} {(people.Count == 1 ? "person" : "people")}");
                    break;
                }
            }
        }
        return done;
    }
}

// ---------------- managing rules ----------------

public sealed class RuleService
{
    private readonly AutomationContext _c;
    public RuleService(AutomationContext c) => _c = c;

    internal static RuleDto Dto(Rule r) => new(r.Id, r.Name, r.BranchId, r.Trigger, AutomationMath.Trigger(r.Trigger)?.Label ?? r.Trigger, r.MatchAll,
        AutomationMath.FromJson<Condition>(r.ConditionsJson), AutomationMath.FromJson<RuleAction>(r.ActionsJson), r.Active, r.CooldownMinutes, r.CreatedAt, r.CreatedByName,
        r.UpdatedAt, r.UpdatedByName, r.RunCount, r.LastRunAt, r.LastError);

    public async Task<CatalogueDto> CatalogueAsync(CancellationToken ct) => new(AutomationMath.Triggers, await _c.Users.RolesAsync(ct), await _c.Users.ActiveAsync(null, ct),
        (await _c.Branches.ListAsync(ct)).Where(b => b.CompanyId == _c.CompanyId).Select(b => new BranchRefDto(b.BranchId, b.Name)).ToList());

    public async Task<IReadOnlyList<RuleDto>> ListAsync(CancellationToken ct) =>
        (await _c.Db.Rules.AsNoTracking().Where(r => r.CompanyId == _c.CompanyId).OrderBy(r => r.Name).ToListAsync(ct)).Select(Dto).ToList();

    private async Task<string?> CheckAsync(SaveRuleRequest r, CancellationToken ct)
    {
        var problem = AutomationMath.Check(r.Name, r.Trigger, r.Conditions ?? new(), r.Actions ?? new(), r.CooldownMinutes);
        if (problem is not null) return problem;
        if (r.BranchId is { } b && (await _c.Branches.FindAsync(b, ct))?.CompanyId != _c.CompanyId) return "Choose a branch.";
        var roles = (await _c.Users.RolesAsync(ct)).Select(x => x.Id).ToHashSet();
        if ((r.Actions ?? new()).Any(a => (a.RoleIds ?? new()).Any(id => !roles.Contains(id)))) return "One of the chosen roles no longer exists.";
        return null;
    }

    private static List<RuleAction> Clean(List<RuleAction>? actions) => (actions ?? new()).Select(a => a with
    {
        RoleIds = a.Kind is "notify" or "task" ? (a.RoleIds ?? new()).Distinct().ToList() : null,
        UserIds = a.Kind is "notify" or "task" ? (a.UserIds ?? new()).Distinct().ToList() : null,
        Channel = a.Kind == "message" ? a.Channel : null, To = a.Kind == "message" ? a.To?.Trim() : null, Subject = a.Kind == "message" ? a.Subject?.Trim() : null,
        Title = a.Title?.Trim(), Body = a.Body?.Trim(), DueHours = a.Kind == "task" ? a.DueHours : null, Severity = a.Kind == "notify" ? a.Severity ?? "info" : null
    }).ToList();

    private static List<Condition> Clean(List<Condition>? conditions) => (conditions ?? new()).Select(c => new Condition(c.Field, c.Op, (c.Value ?? "").Trim())).ToList();

    public async Task<Result<RuleDto>> SaveAsync(Guid? id, SaveRuleRequest r, CancellationToken ct)
    {
        if (await CheckAsync(r, ct) is { } problem) return Error.Validation(problem);
        Rule? rule;
        var who = await _c.NameAsync(ct);
        if (id is { } existing)
        {
            rule = await _c.Db.Rules.FirstOrDefaultAsync(x => x.Id == existing && x.CompanyId == _c.CompanyId, ct);
            if (rule is null) return Error.NotFound("Rule");
            rule.UpdatedAt = _c.Clock.UtcNow; rule.UpdatedByName = who;
        }
        else
        {
            if (await _c.Db.Rules.CountAsync(x => x.CompanyId == _c.CompanyId, ct) >= 200) return Error.Conflict("There are 200 rules already; remove some first.");
            _c.Db.Rules.Add(rule = new Rule { CompanyId = _c.CompanyId, CreatedAt = _c.Clock.UtcNow, CreatedByName = who });
        }
        rule.Name = r.Name.Trim(); rule.BranchId = r.BranchId; rule.Trigger = r.Trigger; rule.MatchAll = r.MatchAll;
        rule.ConditionsJson = AutomationMath.ToJson(Clean(r.Conditions)); rule.ActionsJson = AutomationMath.ToJson(Clean(r.Actions));
        rule.Active = r.Active; rule.CooldownMinutes = r.CooldownMinutes;
        await _c.Db.SaveChangesAsync(ct);
        return Dto(rule);
    }

    public async Task<Result<RuleDto>> SetActiveAsync(Guid id, bool active, CancellationToken ct)
    {
        var rule = await _c.Db.Rules.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _c.CompanyId, ct);
        if (rule is null) return Error.NotFound("Rule");
        rule.Active = active; rule.UpdatedAt = _c.Clock.UtcNow; rule.UpdatedByName = await _c.NameAsync(ct);
        await _c.Db.SaveChangesAsync(ct);
        return Dto(rule);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct)
    {
        var rule = await _c.Db.Rules.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _c.CompanyId, ct);
        if (rule is null) return Result.Failure(Error.NotFound("Rule"));
        _c.Db.Runs.RemoveRange(await _c.Db.Runs.Where(x => x.RuleId == id).ToListAsync(ct));
        _c.Db.Rules.Remove(rule);
        await _c.Db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<IReadOnlyList<RunDto>> RunsAsync(Guid id, CancellationToken ct) =>
        (await _c.Db.Runs.AsNoTracking().Where(x => x.RuleId == id && x.CompanyId == _c.CompanyId).OrderByDescending(x => x.At).Take(100).ToListAsync(ct))
        .Select(x => new RunDto(x.Id, x.Summary, x.Outcome, x.Detail, x.At)).ToList();

    /// <summary>Tries a rule on made-up values without doing anything: which conditions hold and what each action would say.</summary>
    public async Task<TestRuleResult> TestAsync(TestRuleRequest t, CancellationToken ct)
    {
        var r = t.Rule;
        if (await CheckAsync(r, ct) is { } problem) return new TestRuleResult(false, Array.Empty<string>(), Array.Empty<string>(), problem);
        var trigger = AutomationMath.Trigger(r.Trigger)!;
        var values = new Dictionary<string, object?> { ["rule"] = r.Name.Trim() };
        foreach (var f in trigger.Fields)
        {
            var raw = t.Values?.GetValueOrDefault(f.Name);
            values[f.Name] = f.Type switch
            {
                "number" => AutomationMath.TryNumber(raw, out var n) ? n : 0m,
                "yesno" => raw?.Trim().ToLowerInvariant() is "true" or "yes",
                _ => raw ?? ""
            };
        }
        var conditions = Clean(r.Conditions);
        var lines = conditions.Select(c =>
        {
            var label = trigger.Fields.First(x => x.Name == c.Field).Label;
            return $"{(AutomationMath.Holds(c, values) ? "✓" : "✗")} {label} {c.Op} {c.Value}";
        }).ToList();
        var matches = AutomationMath.Matches(r.MatchAll, conditions, values);
        var actions = Clean(r.Actions).Select(a => a.Kind switch
        {
            "notify" => $"Notice: {AutomationMath.Render(a.Title ?? "", values)} — {AutomationMath.Render(a.Body ?? "", values)}",
            "message" => $"{a.Channel} to {a.To}: {AutomationMath.Render(a.Body ?? "", values)}",
            _ => $"Task (due in {a.DueHours} h): {AutomationMath.Render(a.Title ?? "", values)}"
        }).ToList();
        return new TestRuleResult(matches, lines, actions, null);
    }
}

// ---------------- custom fields ----------------

public sealed class FieldService
{
    private readonly AutomationContext _c;
    public FieldService(AutomationContext c) => _c = c;

    private static FieldDto Dto(CustomField f) => new(f.Id, f.Entity, f.Key, f.Label, f.Type, f.Options, f.Sort, f.Active);

    public async Task<IReadOnlyList<FieldDto>> ListAsync(string? entity, CancellationToken ct)
    {
        var q = _c.Db.Fields.AsNoTracking().Where(f => f.CompanyId == _c.CompanyId);
        if (!string.IsNullOrEmpty(entity)) q = q.Where(f => f.Entity == entity);
        return (await q.OrderBy(f => f.Entity).ThenBy(f => f.Sort).ThenBy(f => f.Label).ToListAsync(ct)).Select(Dto).ToList();
    }

    public async Task<Result<FieldDto>> SaveAsync(Guid? id, SaveFieldRequest r, CancellationToken ct)
    {
        if (AutomationMath.Entity(r.Entity) is null) return Error.Validation("Choose what kind of record the field is for.");
        var options = (r.Options ?? new()).Select(o => o.Trim()).Where(o => o.Length > 0).ToList();
        if (AutomationMath.CheckField(r.Label, r.Type, options) is { } problem) return Error.Validation(problem);
        CustomField? f;
        if (id is { } existing)
        {
            f = await _c.Db.Fields.FirstOrDefaultAsync(x => x.Id == existing && x.CompanyId == _c.CompanyId, ct);
            if (f is null) return Error.NotFound("Field");
            if (f.Entity != r.Entity) return Error.Validation("A field cannot move to another kind of record.");
            if (f.Type != r.Type && await _c.Db.Values.AnyAsync(v => v.FieldId == f.Id, ct)) return Error.Conflict("Records already have values for this field; its type cannot change.");
        }
        else
        {
            if (await _c.Db.Fields.CountAsync(x => x.CompanyId == _c.CompanyId && x.Entity == r.Entity, ct) >= 40) return Error.Conflict("A kind of record can have at most 40 extra fields.");
            var key = AutomationMath.FieldKey(r.Label);
            var taken = await _c.Db.Fields.Where(x => x.CompanyId == _c.CompanyId && x.Entity == r.Entity).Select(x => x.Key).ToListAsync(ct);
            var unique = key; var n = 2;
            while (taken.Contains(unique)) unique = $"{key[..Math.Min(key.Length, 44)]}_{n++}";
            _c.Db.Fields.Add(f = new CustomField { CompanyId = _c.CompanyId, Entity = r.Entity, Key = unique, CreatedAt = _c.Clock.UtcNow });
        }
        f.Label = r.Label.Trim(); f.Type = r.Type; f.Options = r.Type == "choice" ? options : new List<string>(); f.Sort = Math.Clamp(r.Sort, 0, 999); f.Active = r.Active;
        await _c.Db.SaveChangesAsync(ct);
        return Dto(f);
    }

    public async Task<Result<RecordFieldsDto>> ValuesAsync(string entity, Guid recordId, CancellationToken ct)
    {
        var e = AutomationMath.Entity(entity);
        if (e is null) return Error.NotFound("Kind of record");
        if (!_c.HasAny(e.View) && !_c.HasAny(e.Edit)) return Error.Forbidden();
        var fields = await _c.Db.Fields.AsNoTracking().Where(f => f.CompanyId == _c.CompanyId && f.Entity == entity && f.Active).OrderBy(f => f.Sort).ThenBy(f => f.Label).ToListAsync(ct);
        var ids = fields.Select(f => f.Id).ToList();
        var values = await _c.Db.Values.AsNoTracking().Where(v => v.CompanyId == _c.CompanyId && v.RecordId == recordId && ids.Contains(v.FieldId)).ToDictionaryAsync(v => v.FieldId, ct);
        return new RecordFieldsDto(entity, recordId, _c.HasAny(e.Edit), fields.Select(f =>
        {
            var v = values.GetValueOrDefault(f.Id);
            return new FieldValueDto(f.Id, f.Key, f.Label, f.Type, f.Options, v?.Value, v?.UpdatedAt, v?.UpdatedByName);
        }).ToList());
    }

    public async Task<Result<RecordFieldsDto>> SaveValuesAsync(string entity, Guid recordId, SaveValuesRequest r, CancellationToken ct)
    {
        var e = AutomationMath.Entity(entity);
        if (e is null) return Error.NotFound("Kind of record");
        if (!_c.HasAny(e.Edit)) return Error.Forbidden();
        if (recordId == Guid.Empty) return Error.Validation("Save the record first.");
        var fields = await _c.Db.Fields.AsNoTracking().Where(f => f.CompanyId == _c.CompanyId && f.Entity == entity && f.Active).ToDictionaryAsync(f => f.Id, ct);
        if (r.Values is null || r.Values.Count == 0) return Error.Validation("Nothing to save.");
        if (r.Values.Keys.Any(k => !fields.ContainsKey(k))) return Error.Validation("One of the fields no longer exists; reload the page.");
        var normalised = new Dictionary<Guid, string?>();
        foreach (var (fieldId, raw) in r.Values)
        {
            var f = fields[fieldId];
            var (value, error) = AutomationMath.Normalise(f.Type, f.Options, f.Label, raw);
            if (error is not null) return Error.Validation(error);
            normalised[fieldId] = value;
        }
        var ids = normalised.Keys.ToList();
        var existing = await _c.Db.Values.Where(v => v.CompanyId == _c.CompanyId && v.RecordId == recordId && ids.Contains(v.FieldId)).ToDictionaryAsync(v => v.FieldId, ct);
        var who = await _c.NameAsync(ct);
        foreach (var (fieldId, value) in normalised)
        {
            existing.TryGetValue(fieldId, out var row);
            if (value is null) { if (row is not null) _c.Db.Values.Remove(row); continue; }
            if (row is null) _c.Db.Values.Add(row = new CustomValue { CompanyId = _c.CompanyId, FieldId = fieldId, Entity = entity, RecordId = recordId });
            else if (row.Value == value) continue;
            row.Value = value; row.UpdatedAt = _c.Clock.UtcNow; row.UpdatedByName = who;
        }
        await _c.Db.SaveChangesAsync(ct);
        return await ValuesAsync(entity, recordId, ct);
    }
}

// ---------------- background ----------------

/// <summary>Every five minutes: overdue follow-up tasks are flagged to the people they were given to (once).</summary>
public sealed class AutomationWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<AutomationWorker> _log;
    public AutomationWorker(IServiceScopeFactory scopes, ILogger<AutomationWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await FlagOverdueAsync(scope.ServiceProvider, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Overdue task check failed"); }
            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        }
    }

    public static async Task<int> FlagOverdueAsync(IServiceProvider sp, CancellationToken ct)
    {
        var db = sp.GetRequiredService<AutomationDbContext>();
        var inbox = sp.GetRequiredService<IInbox>();
        var now = sp.GetRequiredService<IClock>().UtcNow;
        var due = await db.Tasks.Where(t => t.Status == FollowUpStatus.Open && t.DueAt < now && t.OverdueAlertedAt == null).OrderBy(t => t.DueAt).Take(200).ToListAsync(ct);
        foreach (var t in due)
        {
            t.OverdueAlertedAt = now;
            await inbox.SendAsync(t.CompanyId, t.UserIds.Select(Guid.Parse).ToList(), new InboxItem($"Overdue: {t.Title}", t.Details.Length > 0 ? t.Details : "This task is past its due time.", "/inbox", "warning", "task"), ct);
        }
        if (due.Count > 0) await db.SaveChangesAsync(ct);
        return due.Count;
    }
}
