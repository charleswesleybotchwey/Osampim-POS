using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Osampim.Shared.Security;

namespace Osampim.Modules.Automation.Services;

/// <summary>A value a trigger carries that rules can test and messages can show. Type: number, text or yesno.</summary>
public sealed record TriggerField(string Name, string Label, string Type);
public sealed record TriggerDef(string Key, string Label, string Area, string Example, IReadOnlyList<TriggerField> Fields);

/// <summary>Field op value, e.g. amount gte 500.</summary>
public sealed record Condition(string Field, string Op, string Value);

/// <summary>
/// One thing a rule does. Kind notify: an inbox notice to the roles and people listed. Kind message: an SMS, e-mail or WhatsApp to one address (through the
/// messaging set up under Guests). Kind task: a follow-up task for the roles and people listed, due after DueHours.
/// </summary>
public sealed record RuleAction(string Kind, List<Guid>? RoleIds = null, List<Guid>? UserIds = null, string? Channel = null, string? To = null, string? Subject = null,
    string? Title = null, string? Body = null, int? DueHours = null, string? Severity = null);

/// <summary>What happened, as rules see it: the trigger, where, the values, and keys that only identify it (ids, never shown).</summary>
public sealed record EventFacts(string Trigger, Guid CompanyId, Guid? BranchId, IReadOnlyDictionary<string, object?> Values, string? Link = null);

/// <summary>A kind of record managers can add fields to, and who may see and change those fields.</summary>
public sealed record FieldEntity(string Key, string Label, string[] View, string[] Edit);

/// <summary>Sprint 5.3 — the rules' building blocks: triggers, conditions, message templates, checks. Pure functions only.</summary>
public static class AutomationMath
{
    private static TriggerField Num(string n, string l) => new(n, l, "number");
    private static TriggerField Txt(string n, string l) => new(n, l, "text");
    private static TriggerField Yes(string n, string l) => new(n, l, "yesno");

    public static readonly IReadOnlyList<TriggerDef> Triggers = new[]
    {
        new TriggerDef("order.closed", "A bill is paid", "Sales", "Bill {number} paid: {total}", new[] { Txt("number", "Bill number"), Num("total", "Total"), Num("tax", "Tax"), Num("items", "Items"), Yes("roomCharge", "Charged to a room") }),
        new TriggerDef("order.refunded", "A refund is given", "Sales", "Refund {refund} on bill {order}: {amount}", new[] { Txt("refund", "Refund number"), Txt("order", "Bill number"), Num("amount", "Amount"), Yes("restocked", "Items put back in stock") }),
        new TriggerDef("order.voided", "A bill is voided", "Sales", "Bill {order} voided: {reason}", new[] { Txt("order", "Bill number"), Txt("reason", "Reason") }),
        new TriggerDef("payment.reversed", "A payment on a paid bill is reversed", "Sales", "Payment reversed on bill {order}", new[] { Txt("order", "Bill number"), Yes("stillPaid", "Bill still fully paid") }),
        new TriggerDef("till.closed", "A till is closed", "Sales", "Till {session} closed: {short} short, {over} over", new[] { Txt("session", "Session number"), Num("expected", "Cash expected"),
            Num("counted", "Cash counted"), Num("variance", "Difference (counted − expected)"), Num("short", "Cash short"), Num("over", "Cash over") }),
        new TriggerDef("reservation.changed", "A booking is made or changes", "Front desk", "Booking {number} is now {status}", new[] { Txt("number", "Booking number"), Txt("status", "Status"), Txt("source", "Source"),
            Txt("arrival", "Arrival (yyyy-mm-dd)"), Txt("departure", "Departure (yyyy-mm-dd)"), Num("nights", "Nights"), Num("deposit", "Deposit asked"), Num("depositDue", "Deposit still due") }),
        new TriggerDef("stay.ended", "A guest leaves a room", "Front desk", "Room {room} released ({reason}): {guest}", new[] { Txt("room", "Room"), Txt("guest", "Guest"), Txt("reason", "Why (check-out or room move)") }),
        new TriggerDef("guest.issue", "A guest reports a problem in the room", "Front desk", "Room {room}: {details}", new[] { Txt("room", "Room"), Txt("guest", "Guest"), Txt("details", "What they said") }),
        new TriggerDef("payment.received", "An online payment comes in", "Payments", "{amount} received by {provider} ({purpose})", new[] { Num("amount", "Amount"), Txt("purpose", "For"), Txt("provider", "Provider"),
            Txt("network", "Network"), Txt("reference", "Reference") }),
        new TriggerDef("coupon.redeemed", "A coupon is used", "Guests", "Coupon {code} used on bill {order}: {discount} off", new[] { Txt("code", "Coupon code"), Txt("order", "Bill number"), Num("discount", "Discount") }),
        new TriggerDef("clock.offline", "A time clock goes offline", "Devices", "Time clock {clock} offline since {lastSeen}", new[] { Txt("clock", "Clock"), Txt("lastSeen", "Last in touch") }),
        new TriggerDef("key.lost", "A room key is reported lost", "Devices", "Key for room {room} lost ({guest})", new[] { Txt("room", "Room"), Txt("guest", "Guest"), Txt("card", "Card number") }),
    };

    public static TriggerDef? Trigger(string key) => Triggers.FirstOrDefault(t => t.Key == key);

    public static readonly string[] NumberOps = { "eq", "ne", "gt", "gte", "lt", "lte" };
    public static readonly string[] TextOps = { "eq", "ne", "contains" };
    public static readonly string[] YesNoOps = { "eq" };
    public static readonly string[] Channels = { "Sms", "Email", "WhatsApp" };
    public static readonly string[] Severities = { "info", "warning", "critical" };

    // ---------- conditions ----------

    public static bool Matches(bool matchAll, IReadOnlyList<Condition> conditions, IReadOnlyDictionary<string, object?> values)
    {
        if (conditions.Count == 0) return true;
        return matchAll ? conditions.All(c => Holds(c, values)) : conditions.Any(c => Holds(c, values));
    }

    public static bool Holds(Condition c, IReadOnlyDictionary<string, object?> values)
    {
        if (!values.TryGetValue(c.Field, out var v) || v is null) return false;
        switch (v)
        {
            case decimal d:
                if (!TryNumber(c.Value, out var n)) return false;
                return c.Op switch { "eq" => d == n, "ne" => d != n, "gt" => d > n, "gte" => d >= n, "lt" => d < n, "lte" => d <= n, _ => false };
            case bool b:
                var want = c.Value.Trim().ToLowerInvariant() is "true" or "yes" or "1";
                return c.Op switch { "eq" => b == want, "ne" => b != want, _ => false };
            default:
                var s = Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
                var t = c.Value.Trim();
                return c.Op switch
                {
                    "eq" => string.Equals(s, t, StringComparison.OrdinalIgnoreCase),
                    "ne" => !string.Equals(s, t, StringComparison.OrdinalIgnoreCase),
                    "contains" => t.Length > 0 && s.Contains(t, StringComparison.OrdinalIgnoreCase),
                    _ => false
                };
        }
    }

    public static bool TryNumber(string? text, out decimal n) =>
        decimal.TryParse((text ?? "").Replace(",", "").Replace("GH₵", "").Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out n);

    // ---------- templates ----------

    private static readonly Regex Placeholder = new(@"\{([A-Za-z][A-Za-z0-9]*)\}", RegexOptions.Compiled);

    /// <summary>Fills {field} with the event's values: amounts as GH₵1,234.50 (fields named like money), other numbers plainly, yes/no for flags. Unknown names stay as typed.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, object?> values, IReadOnlyList<TriggerField>? fields = null) =>
        Placeholder.Replace(template, m => values.TryGetValue(m.Groups[1].Value, out var v) ? Show(m.Groups[1].Value, v) : m.Value);

    private static readonly HashSet<string> CountFields = new(StringComparer.OrdinalIgnoreCase) { "items", "nights" };

    public static string Show(string field, object? v) => v switch
    {
        null => "",
        decimal d when CountFields.Contains(field) => d.ToString("0.##", CultureInfo.InvariantCulture),
        decimal d => "GH₵" + d.ToString("N2", CultureInfo.InvariantCulture),
        bool b => b ? "yes" : "no",
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
    };

    /// <summary>A one-line account of the event (the trigger's example filled in).</summary>
    public static string Summary(EventFacts f) => Trigger(f.Trigger) is { } t ? Cut(Render(t.Example, f.Values), 512) : f.Trigger;

    public static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    /// <summary>The same event delivered twice gives the same key, so a rule acts on it once.</summary>
    public static string EventKey(EventFacts f)
    {
        var sb = new StringBuilder(f.Trigger).Append('|').Append(f.BranchId);
        foreach (var (k, v) in f.Values.OrderBy(x => x.Key, StringComparer.Ordinal)) sb.Append('|').Append(k).Append('=').Append(Convert.ToString(v, CultureInfo.InvariantCulture));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..40].ToLowerInvariant();
    }

    // ---------- checking a rule ----------

    public static string? Check(string name, string trigger, IReadOnlyList<Condition> conditions, IReadOnlyList<RuleAction> actions, int cooldown)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 128) return "Give the rule a name (up to 128 characters).";
        var t = Trigger(trigger);
        if (t is null) return "Choose what the rule watches for.";
        if (conditions.Count > 10) return "A rule can test at most 10 conditions.";
        foreach (var c in conditions)
        {
            var f = t.Fields.FirstOrDefault(x => x.Name == c.Field);
            if (f is null) return $"\"{c.Field}\" is not something \"{t.Label}\" carries.";
            var ops = f.Type switch { "number" => NumberOps, "yesno" => YesNoOps, _ => TextOps };
            if (!ops.Contains(c.Op)) return $"\"{f.Label}\" cannot be tested that way.";
            if (f.Type == "number" && !TryNumber(c.Value, out _)) return $"\"{f.Label}\" needs a number.";
            if ((c.Value ?? "").Length > 200) return "A condition's value is at most 200 characters.";
        }
        if (actions.Count is < 1 or > 5) return "Give the rule from 1 to 5 actions.";
        foreach (var a in actions)
        {
            switch (a.Kind)
            {
                case "notify":
                    if ((a.RoleIds?.Count ?? 0) + (a.UserIds?.Count ?? 0) == 0) return "Choose who the notice goes to.";
                    if (string.IsNullOrWhiteSpace(a.Title) || a.Title.Length > 200) return "A notice needs a title (up to 200 characters).";
                    if ((a.Body ?? "").Length > 2000) return "A notice is at most 2000 characters.";
                    if (a.Severity is { } s && !Severities.Contains(s)) return "Importance is info, warning or critical.";
                    break;
                case "message":
                    if (!Channels.Contains(a.Channel)) return "Send by SMS, e-mail or WhatsApp.";
                    if (string.IsNullOrWhiteSpace(a.To) || a.To.Trim().Length > 128 || a.To.Contains(',') || a.To.Contains(';')) return "Give one phone number or e-mail address to send to.";
                    if (a.Channel == "Email" && !a.To.Contains('@')) return "Give an e-mail address.";
                    if (a.Channel == "Email" && string.IsNullOrWhiteSpace(a.Subject)) return "An e-mail needs a subject.";
                    if (string.IsNullOrWhiteSpace(a.Body) || a.Body.Length > 1000) return "Write the message (up to 1000 characters).";
                    break;
                case "task":
                    if ((a.RoleIds?.Count ?? 0) + (a.UserIds?.Count ?? 0) == 0) return "Choose who the task goes to.";
                    if (string.IsNullOrWhiteSpace(a.Title) || a.Title.Length > 200) return "A task needs a title (up to 200 characters).";
                    if ((a.Body ?? "").Length > 2000) return "A task's details are at most 2000 characters.";
                    if (a.DueHours is not (>= 1 and <= 720)) return "A task is due in 1 to 720 hours.";
                    break;
                default:
                    return "An action is a notice, a message or a task.";
            }
        }
        if (cooldown is < 0 or > 1440) return "Quiet time is from 0 to 1440 minutes.";
        return null;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string ToJson<T>(T value) => JsonSerializer.Serialize(value, Json);
    public static List<T> FromJson<T>(string? json)
    {
        try { return string.IsNullOrWhiteSpace(json) ? new List<T>() : JsonSerializer.Deserialize<List<T>>(json, Json) ?? new List<T>(); }
        catch (JsonException) { return new List<T>(); }
    }

    // ---------- custom fields ----------

    public static readonly IReadOnlyList<FieldEntity> Entities = new[]
    {
        new FieldEntity("guest", "Guests", new[] { Permissions.CrmView, Permissions.FrontDeskView }, new[] { Permissions.CrmManage, Permissions.ReservationsManage }),
        new FieldEntity("employee", "Staff", new[] { Permissions.HrView }, new[] { Permissions.EmployeesManage }),
        new FieldEntity("product", "Products", new[] { Permissions.CatalogueView }, new[] { Permissions.CatalogueManage }),
        new FieldEntity("supplier", "Suppliers", new[] { Permissions.ProcurementView }, new[] { Permissions.SuppliersManage }),
        new FieldEntity("room", "Rooms", new[] { Permissions.FrontDeskView }, new[] { Permissions.RoomsManage }),
        new FieldEntity("member", "Members", new[] { Permissions.MembershipsView }, new[] { Permissions.MembershipsManage }),
    };

    public static FieldEntity? Entity(string? key) => Entities.FirstOrDefault(e => e.Key == key);

    public static readonly string[] FieldTypes = { "text", "number", "date", "choice", "yesno" };

    /// <summary>A field's key from its label: lower case letters, digits and underscores ("Passport no." → passport_no).</summary>
    public static string FieldKey(string label)
    {
        var k = Regex.Replace(label.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "_").Trim('_');
        if (k.Length == 0 || char.IsDigit(k[0])) k = "f_" + k;
        return k.Length > 48 ? k[..48].TrimEnd('_') : k;
    }

    public static string? CheckField(string label, string type, IReadOnlyList<string> options)
    {
        if (string.IsNullOrWhiteSpace(label) || label.Trim().Length > 80) return "Give the field a label (up to 80 characters).";
        if (!FieldTypes.Contains(type)) return "Type is text, number, date, choice or yes/no.";
        if (type == "choice")
        {
            var o = options.Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            if (o.Count is < 2 or > 30) return "A choice field needs 2 to 30 options.";
            if (o.Any(x => x.Length > 60)) return "An option is at most 60 characters.";
            if (o.Distinct(StringComparer.OrdinalIgnoreCase).Count() != o.Count) return "The options must differ.";
        }
        return null;
    }

    /// <summary>A typed value in its stored form, or an error. Empty means "no value" (stored form null, no error).</summary>
    public static (string? Value, string? Error) Normalise(string type, IReadOnlyList<string> options, string label, string? input)
    {
        var v = input?.Trim() ?? "";
        if (v.Length == 0) return (null, null);
        switch (type)
        {
            case "number":
                return TryNumber(v, out var n) ? (n.ToString(CultureInfo.InvariantCulture), null) : (null, $"{label} must be a number.");
            case "date":
                return DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? (d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null) : (null, $"{label} must be a date.");
            case "choice":
                var match = options.FirstOrDefault(o => string.Equals(o, v, StringComparison.OrdinalIgnoreCase));
                return match is null ? (null, $"{label} must be one of: {string.Join(", ", options)}.") : (match, null);
            case "yesno":
                return v.ToLowerInvariant() switch { "true" or "yes" => ("true", null), "false" or "no" => ("false", null), _ => (null, $"{label} is yes or no.") };
            default:
                return v.Length > 1000 ? (null, $"{label} is at most 1000 characters.") : (v, null);
        }
    }

    // ---------- follow-ups ----------

    public static bool IsOverdue(DateTimeOffset due, DateTimeOffset now) => now > due;

    public static bool ShouldFlagOverdue(DateTimeOffset due, DateTimeOffset? flaggedAt, DateTimeOffset now) => now > due && flaggedAt is null;
}
