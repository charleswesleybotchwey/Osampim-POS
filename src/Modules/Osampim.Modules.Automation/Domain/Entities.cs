using Osampim.Shared.Domain;

namespace Osampim.Modules.Automation.Domain;

public enum FollowUpStatus { Open = 1, Done = 2, Cancelled = 3 }

/// <summary>
/// Sprint 5.3 — a manager's rule: when something happens (the trigger), if the conditions hold, then do the actions (tell people in the inbox, send a
/// message, give someone a follow-up task). Rules act after the event; they never block or change the till, the front desk or the books.
/// </summary>
public sealed class Rule : Entity
{
    public Rule() { }
    public Rule(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    /// <summary>Only events at this branch; null for every branch.</summary>
    public Guid? BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Trigger { get; set; } = string.Empty;
    /// <summary>All conditions must hold (true) or any one (false).</summary>
    public bool MatchAll { get; set; } = true;
    public string ConditionsJson { get; set; } = "[]";
    public string ActionsJson { get; set; } = "[]";
    public bool Active { get; set; } = true;
    /// <summary>Quiet time after the rule acts, so a burst of events gives one notice (0 = act every time).</summary>
    public int CooldownMinutes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public DateTimeOffset? UpdatedAt { get; set; }
    public string? UpdatedByName { get; set; }
    public int RunCount { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
    public string? LastError { get; set; }
}

/// <summary>A time a rule acted (or was held back by its quiet time). EventKey makes a redelivered event act once.</summary>
public sealed class RuleRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid RuleId { get; set; }
    public string EventKey { get; set; } = string.Empty;
    public string Trigger { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    /// <summary>Done, Quiet (inside the quiet time) or Failed.</summary>
    public string Outcome { get; set; } = string.Empty;
    public string? Detail { get; set; }
    public DateTimeOffset At { get; set; }
}

/// <summary>A notice in one person's inbox.</summary>
public sealed class InboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid UserId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string? Link { get; set; }
    /// <summary>info, warning or critical.</summary>
    public string Severity { get; set; } = "info";
    public string? Source { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

/// <summary>A follow-up task a rule gave to people (anyone of them may mark it done). Overdue tasks are flagged to the same people once.</summary>
public sealed class FollowUp : Entity
{
    public FollowUp() { }
    public FollowUp(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid? BranchId { get; set; }
    public Guid? RuleId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public string? Link { get; set; }
    /// <summary>The people it was given to (user ids).</summary>
    public List<string> UserIds { get; set; } = new();
    public DateTimeOffset DueAt { get; set; }
    public FollowUpStatus Status { get; set; } = FollowUpStatus.Open;
    public DateTimeOffset? DoneAt { get; set; }
    public string? DoneByName { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset? OverdueAlertedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>An extra field a manager adds to a kind of record (guest, employee, product, supplier, room, member).</summary>
public sealed class CustomField : Entity
{
    public CustomField() { }
    public CustomField(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public string Entity { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    /// <summary>text, number, date, choice or yesno.</summary>
    public string Type { get; set; } = "text";
    public List<string> Options { get; set; } = new();
    public int Sort { get; set; }
    public bool Active { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A record's value for a custom field (kept as text in a fixed form: numbers with a dot, dates yyyy-MM-dd, yes/no as true/false).</summary>
public sealed class CustomValue
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid FieldId { get; set; }
    public string Entity { get; set; } = string.Empty;
    public Guid RecordId { get; set; }
    public string Value { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; }
    public string UpdatedByName { get; set; } = string.Empty;
}
