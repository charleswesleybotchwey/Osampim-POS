using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Osampim.Modules.Intelligence.Domain;
using Osampim.Modules.Intelligence.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Intelligence.Services;

/// <summary>Who is asking, which branch, today, and the company's AI settings.</summary>
public sealed class IntelContext
{
    private readonly ICurrentUser _user;
    private readonly IBranchDirectory _branches;
    private readonly IUserDirectory _users;
    private string? _name;

    public IntelContext(ICurrentUser user, IClock clock, IBranchDirectory branches, IUserDirectory users, IntelligenceDbContext db, SecretBox secrets)
    {
        _user = user; Clock = clock; _branches = branches; _users = users; Db = db; Secrets = secrets;
    }

    public IClock Clock { get; }
    public IntelligenceDbContext Db { get; }
    public SecretBox Secrets { get; }
    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public Guid? UserId => _user.UserId;
    public bool Has(string permission) => _user.Has(permission);
    public DateOnly Today => DateOnly.FromDateTime(Clock.Now.DateTime);

    public async Task<Guid> BranchAsync(Guid? asked, CancellationToken ct)
    {
        if (_user.BranchId is { } mine) return mine;     // branch staff see their own branch
        if (asked is { } b && (await _branches.FindAsync(b, ct))?.CompanyId == CompanyId) return b;
        return (await _branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");
    }

    public async Task<string> NameAsync(CancellationToken ct)
    {
        if (_name is not null) return _name;
        if (_user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n)) return _name = n;
        return _name = _user.Username ?? "System";
    }

    public static async Task<IntelSettings> SettingsAsync(IntelligenceDbContext db, Guid companyId, CancellationToken ct) =>
        await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == companyId, ct) ?? new IntelSettings { CompanyId = companyId };

    /// <summary>The AI service to use, or null when none is set up (or its key cannot be read any more).</summary>
    public static AiConfig? Ai(IntelSettings s, SecretBox secrets) =>
        s.Provider is "Anthropic" or "OpenAI" && secrets.Open(s.ApiKeyCipher) is { Length: > 0 } key ? new AiConfig(s.Provider, key, s.Model, s.BaseUrl) : null;
}

/// <summary>A business day's figures from every module (the same figures the cloud hub and group report use), cached for days already over.</summary>
public sealed class DailyFigures
{
    private readonly SiteMetricsCollector _collector;
    private readonly IMemoryCache _cache;
    private readonly IClock _clock;
    public DailyFigures(SiteMetricsCollector collector, IMemoryCache cache, IClock clock) { _collector = collector; _cache = cache; _clock = clock; }

    public async Task<SiteMetricsResult> DayAsync(Guid companyId, Guid branchId, DateOnly date, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(_clock.Now.DateTime);
        var key = $"intel:{branchId}:{date:yyyyMMdd}";
        if (date < today && _cache.TryGetValue(key, out SiteMetricsResult? hit) && hit is not null) return hit;
        var r = await _collector.CollectAsync(companyId, branchId, date, _clock.TimeZone, _clock.UtcNow, ct);
        if (date < today) _cache.Set(key, r, TimeSpan.FromMinutes(30));
        return r;
    }

    public static decimal Get(SiteMetricsResult r, string key) => r.Metrics.GetValueOrDefault(key);

    /// <summary>Everything taken in a day: outlet sales, rooms and other folio revenue, event and membership payments.</summary>
    public static decimal Takings(SiteMetricsResult r) =>
        Get(r, "sales.total") + Get(r, "rooms.revenue") + Get(r, "rooms.other_revenue") + Get(r, "events.received") + Get(r, "memberships.received");

    /// <summary>Figures added up over a period (occupancy, ADR and average bill worked out from the sums).</summary>
    public async Task<Totals> PeriodAsync(Guid companyId, Guid branchId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var sum = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var outlets = new Dictionary<string, decimal>();
        var methods = new Dictionary<string, decimal>();
        var takings = 0m; var days = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var r = await DayAsync(companyId, branchId, d, ct);
            days++;
            takings += Takings(r);
            foreach (var (k, v) in r.Metrics) if (!k.StartsWith("now.", StringComparison.Ordinal)) sum[k] = sum.GetValueOrDefault(k) + v;
            foreach (var b in r.Breakdowns)
            {
                if (b.Key == "sales.outlet") outlets[b.Label] = outlets.GetValueOrDefault(b.Label) + b.Value;
                if (b.Key == "sales.method") methods[b.Label] = methods.GetValueOrDefault(b.Label) + b.Value;
            }
        }
        return new Totals(from, to, days, IntelMath.R2(takings), sum, outlets, methods);
    }
}

public sealed record Totals(DateOnly From, DateOnly To, int Days, decimal Takings, IReadOnlyDictionary<string, decimal> Metrics, IReadOnlyDictionary<string, decimal> Outlets,
    IReadOnlyDictionary<string, decimal> Methods)
{
    public decimal M(string key) => Metrics.GetValueOrDefault(key);
    public decimal Occupancy => M("rooms.available") > 0 ? IntelMath.R2(M("rooms.occupied") / M("rooms.available") * 100) : 0;
    public decimal Adr => M("rooms.occupied") > 0 ? IntelMath.R2(M("rooms.revenue") / M("rooms.occupied")) : 0;
    public decimal AverageBill => M("sales.bills") > 0 ? IntelMath.R2(M("sales.total") / M("sales.bills")) : 0;
    public bool HasRooms => M("rooms.available") > 0;
}

public sealed record AiSettingsDto(string Provider, string? ApiKeyHint, string? Model, string? BaseUrl, bool ShareNames, bool BriefEnabled, IReadOnlyList<string> BriefEmails, int BriefHour,
    int MaxChangePercent, bool AiReady, DateTimeOffset? UpdatedAt, string? UpdatedByName);
public sealed record SaveAiSettingsRequest(string Provider, string? ApiKey, bool ClearKey, string? Model, string? BaseUrl, bool ShareNames, bool BriefEnabled, List<string>? BriefEmails,
    int BriefHour, int MaxChangePercent);
public sealed record AiTestResult(bool Ok, string Message);

/// <summary>Settings → AI: the optional AI service, the daily brief and the pricing limit.</summary>
public sealed class IntelSettingsService
{
    private readonly IntelContext _ctx;
    private readonly AiClient _ai;
    private readonly bool _allowLocal;
    public IntelSettingsService(IntelContext ctx, AiClient ai, IConfiguration config) { _ctx = ctx; _ai = ai; _allowLocal = config.GetValue("Intelligence:AllowLocalAi", false); }

    private AiSettingsDto Dto(IntelSettings s) => new(s.Provider, s.ApiKeyHint, s.Model, s.BaseUrl, s.ShareNames, s.BriefEnabled, s.BriefEmails, s.BriefHour, s.MaxChangePercent,
        IntelContext.Ai(s, _ctx.Secrets) is not null, s.UpdatedAt, s.UpdatedByName);

    public async Task<AiSettingsDto> GetAsync(CancellationToken ct) => Dto(await IntelContext.SettingsAsync(_ctx.Db, _ctx.CompanyId, ct));

    public async Task<Result<AiSettingsDto>> SaveAsync(SaveAiSettingsRequest r, CancellationToken ct)
    {
        if (r.Provider is not ("None" or "Anthropic" or "OpenAI")) return Error.Validation("Choose None, Anthropic or OpenAI.");
        if (AiClient.CheckBaseUrl(r.BaseUrl, _allowLocal) is { } bad) return Error.Validation(bad);
        if (r.BriefHour is < 0 or > 23) return Error.Validation("The brief hour is 0 to 23.");
        if (r.MaxChangePercent is < 0 or > 50) return Error.Validation("Price suggestions may change a rate by 0 to 50%.");
        var emails = (r.BriefEmails ?? new()).Select(e => e.Trim()).Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (emails.Count > 10 || emails.Any(e => e.Length > 128 || !e.Contains('@'))) return Error.Validation("Up to 10 valid e-mail addresses for the brief.");
        if (r.Model is { Length: > 64 }) return Error.Validation("The model name is too long.");
        var s = await _ctx.Db.Settings.FirstOrDefaultAsync(x => x.CompanyId == _ctx.CompanyId, ct);
        if (s is null) { s = new IntelSettings(Guid.NewGuid()) { CompanyId = _ctx.CompanyId }; _ctx.Db.Settings.Add(s); }
        s.Provider = r.Provider; s.Model = string.IsNullOrWhiteSpace(r.Model) ? null : r.Model.Trim(); s.BaseUrl = string.IsNullOrWhiteSpace(r.BaseUrl) ? null : r.BaseUrl.Trim();
        if (r.ClearKey || r.Provider == "None") { s.ApiKeyCipher = null; s.ApiKeyHint = null; }
        if (!string.IsNullOrWhiteSpace(r.ApiKey) && r.Provider != "None")
        {
            var key = r.ApiKey.Trim();
            if (key.Length is < 10 or > 400) return Error.Validation("That does not look like an API key.");
            s.ApiKeyCipher = _ctx.Secrets.Seal(key); s.ApiKeyHint = "…" + key[^4..];
        }
        if (s.Provider != "None" && s.ApiKeyCipher is null) return Error.Validation("Enter the AI service's API key.");
        s.ShareNames = r.ShareNames; s.BriefEnabled = r.BriefEnabled; s.BriefEmails = emails; s.BriefHour = r.BriefHour; s.MaxChangePercent = r.MaxChangePercent;
        s.UpdatedAt = _ctx.Clock.UtcNow; s.UpdatedByName = await _ctx.NameAsync(ct);
        await _ctx.Db.SaveChangesAsync(ct);
        return Dto(s);
    }

    /// <summary>Sends a tiny question to the AI service to check the key and model.</summary>
    public async Task<AiTestResult> TestAsync(CancellationToken ct)
    {
        var s = await IntelContext.SettingsAsync(_ctx.Db, _ctx.CompanyId, ct);
        if (IntelContext.Ai(s, _ctx.Secrets) is not { } cfg) return new(false, "No AI service is set up; the built-in assistant is used.");
        var a = await _ai.AskAsync(cfg, new AiRequest("Reply with the single word OK.", "Connection test", null, 10), ct);
        return a.Ok ? new(true, $"{s.Provider} answered.") : new(false, a.Error ?? "No answer.");
    }
}
