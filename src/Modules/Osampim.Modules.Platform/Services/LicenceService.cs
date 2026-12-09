using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Osampim.Modules.Platform.Domain;
using Osampim.Modules.Platform.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Platform.Services;

/// <summary>
/// Sprint 5.1 — this installation's licence: read once a minute from the database, checked on every request by <see cref="LicenceGate"/>
/// and by the modules before adding branches, users or devices. Licensing:Enforce = false turns the checks off (development).
/// </summary>
public sealed class LicenceService : ILicenceGuard
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IClock _clock;
    private readonly bool _enforce;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private (LicenceState State, DateTimeOffset At)? _cached;

    public LicenceService(IServiceScopeFactory scopes, IClock clock, IConfiguration config)
    {
        _scopes = scopes; _clock = clock; _enforce = config.GetValue("Licensing:Enforce", true);
    }

    public bool Enforced => _enforce;

    public void Forget() => _cached = null;

    public async Task<LicenceState> StateAsync(CancellationToken ct)
    {
        if (_cached is { } c && _clock.UtcNow - c.At < TimeSpan.FromMinutes(1)) return c.State;
        await _lock.WaitAsync(ct);
        try
        {
            if (_cached is { } c2 && _clock.UtcNow - c2.At < TimeSpan.FromMinutes(1)) return c2.State;
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var row = await EnsureAsync(db, _clock, ct);
            var (licence, _) = LicenceMath.Parse(row.LicenceText);
            var clockDay = DateOnly.FromDateTime(_clock.Now.DateTime);
            if (clockDay.DayNumber > row.LastSeenDay) { row.LastSeenDay = clockDay.DayNumber; await db.SaveChangesAsync(ct); }
            var state = LicenceMath.Evaluate(licence, DateOnly.FromDateTime(row.InstalledAt.UtcDateTime), LicenceMath.EffectiveToday(clockDay, row.LastSeenDay));
            _cached = (state, _clock.UtcNow);
            return state;
        }
        finally { _lock.Release(); }
    }

    /// <summary>The single settings row, made the first time this version starts (which starts the trial).</summary>
    internal static async Task<PlatformState> EnsureAsync(PlatformDbContext db, IClock clock, CancellationToken ct)
    {
        var row = await db.State.OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (row is not null) return row;
        row = new PlatformState(Guid.NewGuid()) { InstalledAt = clock.UtcNow, ShowPoweredBy = true };
        db.State.Add(row);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); row = await db.State.OrderBy(x => x.Id).FirstAsync(ct); }
        return row;
    }

    public async Task<string?> CanAddAsync(string limit, int current, CancellationToken ct) =>
        _enforce ? LicenceMath.CanAdd(await StateAsync(ct), limit, current) : null;

    public async Task<bool> HasAsync(string feature, CancellationToken ct) => !_enforce || (await StateAsync(ct)).Features.Contains(feature);
}

/// <summary>Refuses requests for modules the licence does not include (402), with a plain explanation.</summary>
public sealed class LicenceGate
{
    private readonly RequestDelegate _next;
    public LicenceGate(RequestDelegate next) { _next = next; }

    public async Task InvokeAsync(HttpContext http, LicenceService licences)
    {
        if (licences.Enforced && LicenceMath.FeatureFor(http.Request.Path.Value ?? "", http.Request.Method) is { } feature)
        {
            var state = await licences.StateAsync(http.RequestAborted);
            if (!state.Features.Contains(feature))
            {
                await Results.Problem($"{LicenceMath.FeatureName(feature)} is not part of this installation's licence ({state.Plan}). {state.Message}",
                    statusCode: StatusCodes.Status402PaymentRequired, title: "Not licensed").ExecuteAsync(http);
                return;
            }
        }
        await _next(http);
    }
}

public sealed record LicenceDto(string Status, string Plan, string? Customer, DateOnly? Expires, int? DaysLeft, LicenceLimits Limits, IReadOnlyList<string> Features,
    IReadOnlyList<FeatureDto> AllFeatures, string Message, string? LicenceId, DateTimeOffset InstalledAt, DateTimeOffset? LicenceInstalledAt, string? LicenceInstalledByName,
    Dictionary<string, int> InUse, bool Enforced);
public sealed record FeatureDto(string Key, string Name, bool Included);
public sealed record InstallLicenceRequest(string Licence);

/// <summary>Settings → Licence: what is licensed, what is in use, installing a new licence.</summary>
public sealed class LicenceAdmin
{
    private readonly PlatformDbContext _db;
    private readonly LicenceService _licences;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;
    private readonly IUserDirectory _users;
    private readonly LicenceUsage _usage;

    public LicenceAdmin(PlatformDbContext db, LicenceService licences, IClock clock, ICurrentUser user, IUserDirectory users, LicenceUsage usage)
    {
        _db = db; _licences = licences; _clock = clock; _user = user; _users = users; _usage = usage;
    }

    public async Task<LicenceDto> GetAsync(CancellationToken ct)
    {
        var row = await LicenceService.EnsureAsync(_db, _clock, ct);
        var s = await _licences.StateAsync(ct);
        return new LicenceDto(s.Status.ToString(), s.Plan, s.Customer, s.Expires, s.DaysLeft, s.Limits, s.Features,
            LicenceMath.AllFeatures.Select(f => new FeatureDto(f, LicenceMath.FeatureName(f), s.Features.Contains(f))).ToList(), s.Message, s.LicenceId, row.InstalledAt,
            row.LicenceInstalledAt, row.LicenceInstalledByName, await _usage.CountsAsync(ct), _licences.Enforced);
    }

    public async Task<Result<LicenceDto>> InstallAsync(InstallLicenceRequest r, CancellationToken ct)
    {
        var (licence, error) = LicenceMath.Parse(r.Licence);
        if (licence is null) return Error.Validation(error!);
        var today = LicenceMath.EffectiveToday(DateOnly.FromDateTime(_clock.Now.DateTime), (await _db.State.AsNoTracking().OrderBy(x => x.Id).Select(x => x.LastSeenDay).FirstOrDefaultAsync(ct)));
        if (licence.Expires.AddDays(licence.GraceDays) < today) return Error.Validation($"This licence ended on {licence.Expires:d MMM yyyy}. Ask Osampim for a renewed one.");
        var row = await LicenceService.EnsureAsync(_db, _clock, ct);
        row.LicenceText = new string(r.Licence.Where(c => !char.IsWhiteSpace(c)).ToArray());
        row.LicenceInstalledAt = _clock.UtcNow;
        row.LicenceInstalledByName = _user.UserId is { } id ? (await _users.GetNamesAsync(new[] { id }, ct)).GetValueOrDefault(id) ?? _user.Username : _user.Username;
        await _db.SaveChangesAsync(ct);
        _licences.Forget();
        return await GetAsync(ct);
    }
}

/// <summary>How many branches, active users and active devices there are now (Organisation and Identity count them).</summary>
public sealed class LicenceUsage
{
    private readonly IEnumerable<ILicenceCounter> _counters;
    public LicenceUsage(IEnumerable<ILicenceCounter> counters) { _counters = counters; }

    public async Task<Dictionary<string, int>> CountsAsync(CancellationToken ct)
    {
        var d = new Dictionary<string, int>();
        foreach (var c in _counters) d[c.Limit] = await c.CountAsync(ct);
        return d;
    }
}
