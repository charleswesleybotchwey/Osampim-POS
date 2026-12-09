using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Osampim.Infrastructure.Backups;
using Osampim.Infrastructure.Persistence;
using Osampim.Modules.Cloud.Domain;
using Osampim.Modules.Cloud.Dtos;
using Osampim.Modules.Cloud.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Reporting;
using Osampim.Shared.Results;

namespace Osampim.Modules.Cloud.Services;

/// <summary>
/// Sprint 4.5 — this property's server reporting to its owners' cloud hub: linked once with the key from the hub, then every few minutes it
/// sends a heartbeat (version, backups, live figures) and its figures for today and yesterday, and works back through the last 30 days once.
/// Only figures go up, never guests' or staff's personal details; nothing comes down.
/// </summary>
public sealed class LinkService
{
    private readonly CloudDbContext _db;
    private readonly CloudContext _ctx;
    private readonly IHttpClientFactory _http;
    private readonly IEnumerable<ISiteMetricsSource> _sources;
    private readonly BackupStatus _backups;
    private readonly InfrastructureDbContext _infra;
    private readonly ILogger<LinkService> _log;

    public LinkService(CloudDbContext db, CloudContext ctx, IHttpClientFactory http, IEnumerable<ISiteMetricsSource> sources, BackupStatus backups, InfrastructureDbContext infra,
        ILogger<LinkService> log)
    {
        _db = db; _ctx = ctx; _http = http; _sources = sources; _backups = backups; _infra = infra; _log = log;
    }

    public static string AppVersion => typeof(LinkService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? typeof(LinkService).Assembly.GetName().Version?.ToString(3) ?? "0";

    private async Task<Guid> BranchAsync(CancellationToken ct) =>
        _ctx.BranchId ?? (await _ctx.Branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");

    private LinkDto Dto(HubLink? l) => l is null
        ? new LinkDto(false, null, null, null, null, false, null, null, null, null, null, null, _ctx.IsHub)
        : new LinkDto(true, l.HubUrl, l.SiteId, l.SiteName, l.HubCompany, l.Enabled, l.LinkedAt, l.LinkedByName, l.LastPushAt, l.LastErrorAt, l.LastError, l.BackfillFrom, _ctx.IsHub);

    public async Task<LinkDto> GetAsync(CancellationToken ct)
    {
        var branch = await BranchAsync(ct);
        return Dto(await _db.Links.AsNoTracking().FirstOrDefaultAsync(l => l.BranchId == branch, ct));
    }

    private HttpClient Client(string hubUrl, string key)
    {
        var c = _http.CreateClient("cloud");
        c.BaseAddress = new Uri(hubUrl.TrimEnd('/') + "/");
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"Osampim/{AppVersion}");
        return c;
    }

    private static async Task<string> ProblemAsync(HttpResponseMessage res, CancellationToken ct)
    {
        var text = await res.Content.ReadAsStringAsync(ct);
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("detail", out var d) && d.GetString() is { Length: > 0 } detail) return detail;
            if (doc.RootElement.TryGetProperty("title", out var t) && t.GetString() is { Length: > 0 } title) return title;
        }
        catch (System.Text.Json.JsonException) { }
        return res.StatusCode switch
        {
            System.Net.HttpStatusCode.Unauthorized => "The hub did not accept the key. It may have been replaced; get the current key from the hub.",
            System.Net.HttpStatusCode.NotFound => "That address is not an Osampim cloud hub.",
            _ => $"The hub answered {(int)res.StatusCode}."
        };
    }

    public async Task<Result<LinkDto>> LinkAsync(LinkRequest r, CancellationToken ct)
    {
        var (url, error) = CloudMath.NormaliseHubUrl(r.HubUrl);
        if (error is not null) return Error.Validation(error);
        var key = r.Key?.Trim() ?? "";
        if (CloudMath.SiteIdOf(key) is null) return Error.Validation("Paste the whole key the hub showed when the property was added (it starts with osk_).");
        HelloResponse? hello;
        try
        {
            using var res = await Client(url!, key).PostAsync("api/cloud/ingest/hello", null, ct);
            if (!res.IsSuccessStatusCode) return Error.Validation(await ProblemAsync(res, ct));
            hello = await res.Content.ReadFromJsonAsync<HelloResponse>(HubService.Json, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NotSupportedException or System.Text.Json.JsonException)
        {
            return Error.Validation($"Could not reach the hub at {url}: {ex.Message}");
        }
        if (hello is null) return Error.Validation("The hub's answer could not be read.");
        var branch = await BranchAsync(ct);
        var info = await _ctx.Branches.FindAsync(branch, ct);
        var link = await _db.Links.FirstOrDefaultAsync(l => l.BranchId == branch, ct);
        if (link is null) { link = new HubLink(Guid.NewGuid()) { CompanyId = info?.CompanyId ?? _ctx.CompanyId, BranchId = branch }; _db.Links.Add(link); }
        var sameSite = link.SiteId == hello.SiteId && link.HubUrl == url;
        link.HubUrl = url!; link.SiteKey = key; link.SiteId = hello.SiteId; link.SiteName = hello.SiteName; link.HubCompany = hello.Company; link.Enabled = true;
        link.LinkedAt = _ctx.Now; link.LinkedByName = await _ctx.UserNameAsync(ct); link.LastError = null; link.LastErrorAt = null;
        if (!sameSite) { link.BackfillFrom = _ctx.Today.AddDays(-30); link.LastPushAt = null; }
        await _db.SaveChangesAsync(ct);
        await PushAsync(link, ct);
        return Dto(link);
    }

    public async Task<Result> UnlinkAsync(CancellationToken ct)
    {
        var branch = await BranchAsync(ct);
        var link = await _db.Links.FirstOrDefaultAsync(l => l.BranchId == branch, ct);
        if (link is null) return Result.Failure(Error.NotFound("Link"));
        _db.Links.Remove(link);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result<LinkDto>> PushNowAsync(CancellationToken ct)
    {
        var branch = await BranchAsync(ct);
        var link = await _db.Links.FirstOrDefaultAsync(l => l.BranchId == branch, ct);
        if (link is null) return Error.NotFound("Link");
        await PushAsync(link, ct);
        return Dto(link);
    }

    /// <summary>The background run: every enabled link on this server.</summary>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var links = await _db.Links.Where(l => l.Enabled).ToListAsync(ct);
        foreach (var l in links) await PushAsync(l, ct);
        return links.Count;
    }

    /// <summary>One business day's figures from every module.</summary>
    public async Task<SnapshotPayload> CollectAsync(Guid companyId, Guid branchId, DateOnly date, CancellationToken ct)
    {
        var tz = _ctx.Clock.TimeZone;
        var start = ReportPeriod.StartOf(date, tz);
        var r = new SiteMetricsRequest(companyId, branchId, date, start, ReportPeriod.StartOf(date.AddDays(1), tz), date == _ctx.Today, _ctx.Now);
        var into = new SiteMetricsResult();
        foreach (var source in _sources)
        {
            try { await source.CollectAsync(r, into, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Figures from {Source} for {Date} could not be collected", source.GetType().Name, date); }
        }
        return new SnapshotPayload(date, into.Metrics.Where(kv => !kv.Key.StartsWith("now.", StringComparison.Ordinal)).ToDictionary(kv => kv.Key, kv => kv.Value), into.Breakdowns);
    }

    private async Task<Dictionary<string, decimal>> NowAsync(HubLink l, CancellationToken ct)
    {
        var today = _ctx.Today;
        var tz = _ctx.Clock.TimeZone;
        var r = new SiteMetricsRequest(l.CompanyId, l.BranchId, today, ReportPeriod.StartOf(today, tz), ReportPeriod.StartOf(today.AddDays(1), tz), true, _ctx.Now);
        var into = new SiteMetricsResult();
        foreach (var source in _sources)
        {
            try { await source.CollectAsync(r, into, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Live figures from {Source} could not be collected", source.GetType().Name); }
        }
        var now = into.Metrics.Where(kv => kv.Key.StartsWith("now.", StringComparison.Ordinal)).ToDictionary(kv => kv.Key, kv => kv.Value);
        now["now.outbox_backlog"] = await _infra.OutboxMessages.AsNoTracking().CountAsync(m => m.ProcessedAt == null, ct);
        return now;
    }

    private async Task PushAsync(HubLink l, CancellationToken ct)
    {
        try
        {
            var client = Client(l.HubUrl, l.SiteKey);
            var info = await _ctx.Branches.FindAsync(l.BranchId, ct);
            var b = _backups;
            var beat = new HeartbeatRequest(AppVersion, info?.Name ?? "", info?.Code ?? "", info?.Currency ?? "GHS", info?.TimeZone ?? _ctx.Clock.TimeZone.Id, _ctx.Now,
                await NowAsync(l, ct), new BackupHealth(b.LastRunAt, b.NextRunAt, b.LastError, b.OffsiteTarget, b.Encrypted, b.LastOffsiteAt, b.OffsiteError));
            using (var res = await client.PostAsJsonAsync("api/cloud/ingest/heartbeat", beat, HubService.Json, ct))
                if (!res.IsSuccessStatusCode) throw new InvalidOperationException(await ProblemAsync(res, ct));
            var today = _ctx.Today;
            var days = CloudMath.DaysToSend(today, l.BackfillFrom);
            var batch = new SnapshotBatch(new List<SnapshotPayload>());
            foreach (var d in days) batch.Snapshots.Add(await CollectAsync(l.CompanyId, l.BranchId, d, ct));
            using (var res = await client.PostAsJsonAsync("api/cloud/ingest/snapshots", batch, HubService.Json, ct))
                if (!res.IsSuccessStatusCode) throw new InvalidOperationException(await ProblemAsync(res, ct));
            l.BackfillFrom = CloudMath.NextBackfill(today, l.BackfillFrom, days);
            l.LastPushAt = _ctx.Now; l.LastError = null; l.LastErrorAt = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or NotSupportedException)
        {
            if (ex is TaskCanceledException && ct.IsCancellationRequested) throw;
            l.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message; l.LastErrorAt = _ctx.Now;
            _log.LogWarning("Cloud hub push failed: {Error}", ex.Message);
        }
        await _db.SaveChangesAsync(ct);
    }
}
