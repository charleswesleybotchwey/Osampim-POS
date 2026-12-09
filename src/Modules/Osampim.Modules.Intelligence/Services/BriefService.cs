using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Intelligence.Domain;
using Osampim.Modules.Intelligence.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Intelligence.Services;

public sealed record BriefDto(Guid Id, Guid BranchId, DateOnly Date, string Source, string Text, DateTimeOffset CreatedAt, DateTimeOffset? SentAt);
public sealed record TurnDto(Guid Id, string Question, string Answer, string Source, DateTimeOffset CreatedAt, string UserName);
public sealed record AskRequest(string Question, Guid? BranchId);

/// <summary>Words shared by the brief and the assistant: figures turned into short plain sentences.</summary>
public static class Wording
{
    public static string Money(decimal v, string currency) => $"{currency} {v.ToString("N2", CultureInfo.InvariantCulture)}";
    public static string Change(decimal now, decimal before) =>
        before <= 0 ? "" : now == before ? " (same as before)" : $" ({(now > before ? "+" : "−")}{Math.Abs((now - before) / before * 100):0.#}%)";
    public static string Day(DateOnly d) => d.ToString("dddd d MMMM", CultureInfo.InvariantCulture);
    public static string Span(DateOnly from, DateOnly to) => from == to ? Day(from) : $"{from:d MMM} – {to:d MMM yyyy}";

    /// <summary>The figures sent to the AI service: totals only, no guest or staff names.</summary>
    public static Dictionary<string, object?> Facts(Totals t, Totals? before, string currency) => new()
    {
        ["from"] = t.From.ToString("yyyy-MM-dd"), ["to"] = t.To.ToString("yyyy-MM-dd"), ["days"] = t.Days, ["currency"] = currency,
        ["takings"] = t.Takings, ["takingsPreviousPeriod"] = before?.Takings,
        ["outletSales"] = t.M("sales.total"), ["bills"] = t.M("sales.bills"), ["averageBill"] = t.AverageBill, ["covers"] = t.M("sales.covers"),
        ["discounts"] = t.M("sales.discounts"), ["refunds"] = t.M("sales.refunds"), ["refundCount"] = t.M("sales.refund_count"), ["voids"] = t.M("sales.voids"),
        ["voidValue"] = t.M("sales.void_total"), ["tillVariance"] = t.M("cash.variance"), ["shortTills"] = t.M("cash.short_sessions"),
        ["roomNightsAvailable"] = t.M("rooms.available"), ["roomNightsSold"] = t.M("rooms.occupied"), ["occupancyPercent"] = t.Occupancy, ["adr"] = t.Adr,
        ["roomRevenue"] = t.M("rooms.revenue"), ["otherFolioRevenue"] = t.M("rooms.other_revenue"), ["arrivals"] = t.M("rooms.arrivals"), ["departures"] = t.M("rooms.departures"),
        ["eventPayments"] = t.M("events.received"), ["membershipPayments"] = t.M("memberships.received"), ["memberVisits"] = t.M("memberships.visits"),
        ["onlineBookings"] = t.M("online.bookings"), ["onlineBookingValue"] = t.M("online.booking_value"),
        ["staffAttended"] = t.M("staff.attended"), ["staffLate"] = t.M("staff.late"), ["maintenanceReported"] = t.M("maint.reported"),
        ["salesByOutlet"] = t.Outlets, ["salesByPaymentMethod"] = t.Methods,
        ["previous"] = before is null ? null : new Dictionary<string, object?>
        {
            ["outletSales"] = before.M("sales.total"), ["bills"] = before.M("sales.bills"), ["occupancyPercent"] = before.Occupancy, ["adr"] = before.Adr,
            ["roomRevenue"] = before.M("rooms.revenue"), ["salesByOutlet"] = before.Outlets,
        },
    };

    public static string Sales(Totals t, Totals? before, string cur) =>
        t.M("sales.bills") > 0
            ? $"Outlet sales {Money(t.M("sales.total"), cur)}{(before is null ? "" : Change(t.M("sales.total"), before.M("sales.total")))} from {t.M("sales.bills"):0} bills (average {Money(t.AverageBill, cur)})."
            : "No bills were closed in the outlets.";

    public static string Outlets(Totals t, string cur) =>
        t.Outlets.Count == 0 ? "" : string.Join("; ", t.Outlets.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {Money(x.Value, cur)}")) + ".";

    public static string Rooms(Totals t, Totals? before, string cur) =>
        !t.HasRooms ? "" : $"Rooms: {t.M("rooms.occupied"):0} of {t.M("rooms.available"):0} room nights sold ({t.Occupancy:0.#}%{(before is { HasRooms: true } ? $", before {before.Occupancy:0.#}%" : "")}), ADR {Money(t.Adr, cur)}, room revenue {Money(t.M("rooms.revenue"), cur)}.";

    public static string Watch(Totals t, string cur)
    {
        var w = new List<string>();
        if (t.M("sales.voids") > 0) w.Add($"{t.M("sales.voids"):0} void(s) worth {Money(t.M("sales.void_total"), cur)}");
        if (t.M("sales.refund_count") > 0) w.Add($"{t.M("sales.refund_count"):0} refund(s) worth {Money(t.M("sales.refunds"), cur)}");
        if (t.M("cash.variance") < 0) w.Add($"tills {Money(-t.M("cash.variance"), cur)} short");
        if (t.M("staff.late") > 0) w.Add($"{t.M("staff.late"):0} late arrival(s) of staff");
        return w.Count == 0 ? "" : "Watch: " + string.Join(", ", w) + ".";
    }
}

/// <summary>
/// Sprint 5.2 — the morning brief: yesterday in a few lines for each branch, written from the day's figures (and phrased by the AI service when one is set up),
/// shown on the Insights page and e-mailed to the people listed in Settings → AI.
/// </summary>
public sealed class BriefService
{
    private readonly IntelligenceDbContext _db;
    private readonly DailyFigures _figures;
    private readonly AiClient _ai;
    private readonly SecretBox _secrets;
    private readonly IBranchDirectory _branches;
    private readonly ITransactionalMessages _messages;
    private readonly IClock _clock;

    public BriefService(IntelligenceDbContext db, DailyFigures figures, AiClient ai, SecretBox secrets, IBranchDirectory branches, ITransactionalMessages messages, IClock clock)
    {
        _db = db; _figures = figures; _ai = ai; _secrets = secrets; _branches = branches; _messages = messages; _clock = clock;
    }

    public static BriefDto Dto(DailyBrief b) => new(b.Id, b.BranchId, b.Date, b.Source, b.Text, b.CreatedAt, b.SentAt);

    /// <summary>The built-in brief: the same every time for the same figures.</summary>
    public static string BuiltIn(string branchName, DateOnly date, Totals day, Totals lastWeek, int openFlags, int openPrices, string cur)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{Wording.Day(date)} at {branchName}");
        sb.AppendLine($"Takings {Wording.Money(day.Takings, cur)}{(lastWeek.Takings > 0 ? $"{Wording.Change(day.Takings, lastWeek.Takings)} on last {date.DayOfWeek}" : "")}.");
        sb.AppendLine(Wording.Sales(day, lastWeek, cur) + (Wording.Outlets(day, cur) is { Length: > 0 } o ? " " + o : ""));
        if (Wording.Rooms(day, lastWeek, cur) is { Length: > 0 } r) sb.AppendLine(r);
        var other = new List<string>();
        if (day.M("events.received") != 0) other.Add($"events {Wording.Money(day.M("events.received"), cur)} received");
        if (day.M("memberships.received") != 0 || day.M("memberships.visits") > 0) other.Add($"memberships {Wording.Money(day.M("memberships.received"), cur)} received, {day.M("memberships.visits"):0} visits");
        if (day.M("online.bookings") > 0) other.Add($"{day.M("online.bookings"):0} online booking(s) worth {Wording.Money(day.M("online.booking_value"), cur)}");
        if (other.Count > 0) sb.AppendLine(char.ToUpperInvariant(other[0][0]) + string.Join("; ", other)[1..] + ".");
        if (Wording.Watch(day, cur) is { Length: > 0 } w) sb.AppendLine(w);
        var todo = new List<string>();
        if (openFlags > 0) todo.Add($"{openFlags} till flag(s) to review");
        if (openPrices > 0) todo.Add($"{openPrices} price suggestion(s) waiting");
        if (todo.Count > 0) sb.AppendLine("To do: " + string.Join(", ", todo) + ".");
        return sb.ToString().Trim();
    }

    /// <summary>Writes (or rewrites) a branch's brief for a day.</summary>
    public async Task<DailyBrief> WriteAsync(Guid companyId, Guid branchId, DateOnly date, CancellationToken ct)
    {
        var branch = await _branches.FindAsync(branchId, ct);
        var cur = branch?.Currency ?? "GHS";
        var day = await _figures.PeriodAsync(companyId, branchId, date, date, ct);
        var lastWeek = await _figures.PeriodAsync(companyId, branchId, date.AddDays(-7), date.AddDays(-7), ct);
        var flags = await _db.Flags.CountAsync(f => f.BranchId == branchId && f.Status == FlagStatus.Open, ct);
        var prices = await _db.Prices.CountAsync(p => p.BranchId == branchId && p.Status == SuggestionStatus.Open, ct);
        var text = BuiltIn(branch?.Name ?? "the hotel", date, day, lastWeek, flags, prices, cur);
        var source = "Built-in";
        var facts = Wording.Facts(day, lastWeek, cur);
        facts["sameWeekdayLastWeekTakings"] = lastWeek.Takings;
        facts["tillFlagsToReview"] = flags;
        facts["priceSuggestionsWaiting"] = prices;
        var settings = await IntelContext.SettingsAsync(_db, companyId, ct);
        if (IntelContext.Ai(settings, _secrets) is { } ai)
        {
            var answer = await _ai.AskAsync(ai, new AiRequest(
                $"You write the morning brief for the manager of {branch?.Name ?? "a hotel"} in Ghana. Use only the figures given; never invent a number. " +
                "At most 120 words, plain sentences, no headings or lists. Lead with takings and how they compare with the same day last week, then rooms and outlets, " +
                "then anything to check (voids, refunds, short tills, flags, waiting price suggestions). Amounts in " + cur + ".",
                $"Brief for {Wording.Day(date)}. Figures (JSON): {JsonSerializer.Serialize(facts)}", null, 500), ct);
            if (answer.Ok) { text = $"{Wording.Day(date)} at {branch?.Name}\n{answer.Text}"; source = "AI"; }
        }
        var brief = await _db.Briefs.FirstOrDefaultAsync(b => b.BranchId == branchId && b.Date == date, ct);
        if (brief is null) { brief = new DailyBrief { CompanyId = companyId, BranchId = branchId, Date = date }; _db.Briefs.Add(brief); }
        brief.Text = text.Length > 8000 ? text[..8000] : text; brief.Source = source; brief.FactsJson = JsonSerializer.Serialize(facts); brief.CreatedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return brief;
    }

    /// <summary>E-mails a brief once to the addresses in the settings.</summary>
    public async Task SendAsync(DailyBrief brief, CancellationToken ct)
    {
        var settings = await IntelContext.SettingsAsync(_db, brief.CompanyId, ct);
        if (!settings.BriefEnabled || settings.BriefEmails.Count == 0 || brief.SentAt is not null) return;
        foreach (var to in settings.BriefEmails)
            await _messages.QueueAsync(new TransactionalMessage(brief.CompanyId, null, "Email", to, $"Morning brief — {Wording.Day(brief.Date)}", brief.Text,
                $"brief-{brief.BranchId}-{brief.Date:yyyyMMdd}-{to.ToLowerInvariant()}"), ct);
        var row = await _db.Briefs.FirstAsync(b => b.Id == brief.Id, ct);
        row.SentAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// Sprint 5.2 — the management assistant. Questions in plain words about the hotel's own figures ("how did the bar do last week?").
/// Built-in: the period and subjects are read from the question and the answer is put together from the figures. With the AI service: the same figures
/// (totals only — no guest or staff names) go with the question, and the service is told to use nothing else.
/// </summary>
public sealed class AssistantService
{
    private readonly IntelContext _ctx;
    private readonly DailyFigures _figures;
    private readonly AiClient _ai;
    private readonly IBranchDirectory _branches;

    public AssistantService(IntelContext ctx, DailyFigures figures, AiClient ai, IBranchDirectory branches) { _ctx = ctx; _figures = figures; _ai = ai; _branches = branches; }

    public static string BuiltInAnswer(IntelMath.Period p, IReadOnlySet<string> topics, Totals now, Totals before, string cur)
    {
        var all = topics.Contains("all");
        var parts = new List<string> { $"{char.ToUpperInvariant(p.Label[0])}{p.Label[1..]} ({Wording.Span(p.From, p.To)}): takings {Wording.Money(now.Takings, cur)}{Wording.Change(now.Takings, before.Takings)} on the {before.Days} day(s) before." };
        var named = topics.Where(t => t.StartsWith("outlet:", StringComparison.Ordinal)).Select(t => t[7..]).ToList();
        foreach (var o in named)
        {
            var v = now.Outlets.GetValueOrDefault(o); var b = before.Outlets.GetValueOrDefault(o);
            var share = now.M("sales.total") > 0 ? v / now.M("sales.total") * 100 : 0;
            parts.Add($"{o}: {Wording.Money(v, cur)}{Wording.Change(v, b)}, {share:0.#}% of outlet sales.");
        }
        if (all || topics.Contains("sales") || topics.Contains("outlets"))
        {
            parts.Add(Wording.Sales(now, before, cur));
            if (named.Count == 0 && Wording.Outlets(now, cur) is { Length: > 0 } o) parts.Add("By outlet: " + o);
        }
        if ((all || topics.Contains("rooms")) && Wording.Rooms(now, before, cur) is { Length: > 0 } r) parts.Add(r);
        if (all || topics.Contains("events")) parts.Add($"Event payments {Wording.Money(now.M("events.received"), cur)}.");
        if (all || topics.Contains("memberships")) parts.Add($"Membership payments {Wording.Money(now.M("memberships.received"), cur)}, {now.M("memberships.visits"):0} member visits.");
        if (topics.Contains("refunds")) parts.Add($"{now.M("sales.refund_count"):0} refund(s) worth {Wording.Money(now.M("sales.refunds"), cur)}.");
        if (topics.Contains("voids")) parts.Add($"{now.M("sales.voids"):0} void(s) worth {Wording.Money(now.M("sales.void_total"), cur)}.");
        if (topics.Contains("cash")) parts.Add($"Tills: {now.M("cash.sessions"):0} closed, variance {Wording.Money(now.M("cash.variance"), cur)}, {now.M("cash.short_sessions"):0} short.");
        if (topics.Contains("staff")) parts.Add($"Staff: {now.M("staff.attended"):0} attendances, {now.M("staff.late"):0} late.");
        if (all && Wording.Watch(now, cur) is { Length: > 0 } w) parts.Add(w);
        return string.Join("\n", parts.Where(x => x.Length > 0));
    }

    public async Task<TurnDto> AskAsync(AskRequest r, CancellationToken ct)
    {
        var question = (r.Question ?? "").Trim();
        if (question.Length == 0) question = "How did we do yesterday?";
        if (question.Length > 1000) question = question[..1000];
        var branchId = await _ctx.BranchAsync(r.BranchId, ct);
        var branch = await _branches.FindAsync(branchId, ct);
        var cur = branch?.Currency ?? "GHS";
        var outletNames = (await _branches.ListOutletsAsync(branchId, ct)).Select(o => o.Name).ToList();
        var period = IntelMath.ParsePeriod(question, _ctx.Today);
        var topics = IntelMath.ParseTopics(question, outletNames);
        var days = period.To.DayNumber - period.From.DayNumber + 1;
        var now = await _figures.PeriodAsync(_ctx.CompanyId, branchId, period.From, period.To, ct);
        var before = await _figures.PeriodAsync(_ctx.CompanyId, branchId, period.From.AddDays(-days), period.From.AddDays(-1), ct);
        var answer = BuiltInAnswer(period, topics, now, before, cur);
        var source = "Built-in";
        var settings = await IntelContext.SettingsAsync(_ctx.Db, _ctx.CompanyId, ct);
        if (IntelContext.Ai(settings, _ctx.Secrets) is { } ai)
        {
            var recent = new List<object>();
            for (var d = _ctx.Today.AddDays(-14); d < _ctx.Today; d = d.AddDays(1))
                recent.Add(new { date = d.ToString("yyyy-MM-dd"), takings = DailyFigures.Takings(await _figures.DayAsync(_ctx.CompanyId, branchId, d, ct)) });
            var facts = new { branch = branch?.Name, today = _ctx.Today.ToString("yyyy-MM-dd"), period = period.Label, figures = Wording.Facts(now, before, cur), last14DaysTakings = recent };
            var reply = await _ai.AskAsync(ai, new AiRequest(
                "You are the management assistant of a hotel in Ghana. Answer the manager's question using only the figures provided as JSON; never invent numbers or details. " +
                "If the figures do not answer the question, say so and give what they do show. Under 120 words, plain language, amounts in " + cur + ". " +
                "Do not give financial, legal or employment advice; suggest what to look into instead.",
                $"Figures: {JsonSerializer.Serialize(facts)}\n\nQuestion: {question}", null, 600), ct);
            if (reply.Ok) { answer = reply.Text; source = "AI"; }
            else answer += $"\n(The AI service was not used: {reply.Error})";
        }
        var turn = new AssistantTurn { CompanyId = _ctx.CompanyId, BranchId = branchId, UserId = _ctx.UserId, UserName = await _ctx.NameAsync(ct), Question = question,
            Answer = answer.Length > 8000 ? answer[..8000] : answer, Source = source, CreatedAt = _ctx.Clock.UtcNow };
        _ctx.Db.Turns.Add(turn);
        await _ctx.Db.SaveChangesAsync(ct);
        return new TurnDto(turn.Id, turn.Question, turn.Answer, turn.Source, turn.CreatedAt, turn.UserName);
    }

    public async Task<IReadOnlyList<TurnDto>> HistoryAsync(CancellationToken ct) =>
        (await _ctx.Db.Turns.AsNoTracking().Where(t => t.CompanyId == _ctx.CompanyId && t.UserId == _ctx.UserId).OrderByDescending(t => t.CreatedAt).Take(30).ToListAsync(ct))
        .Select(t => new TurnDto(t.Id, t.Question, t.Answer, t.Source, t.CreatedAt, t.UserName)).ToList();
}
