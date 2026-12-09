using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Cloud.Domain;
using Osampim.Modules.Cloud.Dtos;
using Osampim.Modules.Cloud.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Cloud.Services;

/// <summary>
/// Sprint 4.5 — the owners' cloud hub: properties' servers report their day here (figures, breakdowns, health), owners see every property
/// on one page with alerts, and add or cut off properties. Only active when Deployment:Mode = Cloud.
/// </summary>
public sealed class HubService
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const int MaxDaysPerBatch = 40;
    private readonly CloudDbContext _db;
    private readonly CloudContext _ctx;

    public HubService(CloudDbContext db, CloudContext ctx) { _db = db; _ctx = ctx; }

    private static readonly Error NotHub = Error.NotFound("This server is not a cloud hub (set Deployment:Mode to Cloud)");

    // ================= ingest (property servers, by site key) =================

    /// <summary>The site behind a bearer key, if the key is current and the site active.</summary>
    public async Task<CloudSite?> AuthenticateAsync(string? authorization, string? address, CancellationToken ct)
    {
        if (!_ctx.IsHub || authorization is null || !authorization.StartsWith("Bearer ", StringComparison.Ordinal)) return null;
        var key = authorization[7..].Trim();
        if (CloudMath.SiteIdOf(key) is not { } id) return null;
        var site = await _db.Sites.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (site is null || site.Status != SiteStatus.Active || !CloudMath.Matches(key, site.KeyHash)) return null;
        site.LastSeenAt = _ctx.Now; site.LinkedAt ??= _ctx.Now;
        if (address is not null) site.LastAddress = address.Length > 64 ? address[..64] : address;
        return site;
    }

    public async Task<HelloResponse> HelloAsync(CloudSite site, CancellationToken ct)
    {
        await _db.SaveChangesAsync(ct);
        var company = (await _ctx.Branches.ListAsync(ct)).FirstOrDefault(b => b.CompanyId == site.CompanyId)?.Name ?? "Cloud hub";
        var setting = await _ctx.Settings.GetAsync(null, "crm.messaging.sender_name", ct);
        return new HelloResponse(site.Id, site.Name, string.IsNullOrWhiteSpace(setting) ? company : setting.Trim());
    }

    public async Task<Result<IngestResult>> HeartbeatAsync(CloudSite site, HeartbeatRequest r, CancellationToken ct)
    {
        if (r.Now.Count > 200) return Error.Validation("Too many figures.");
        static string? Cut(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > n ? s.Trim()[..n] : s.Trim();
        site.AppVersion = Cut(r.AppVersion, 32); site.BranchName = Cut(r.BranchName, 128); site.BranchCode = Cut(r.BranchCode, 16);
        site.Currency = Cut(r.Currency, 3); site.TimeZone = Cut(r.TimeZone, 64);
        var now = r.Now.Where(kv => kv.Key.StartsWith("now.", StringComparison.Ordinal) && kv.Key.Length <= 64).ToDictionary(kv => kv.Key, kv => kv.Value);
        site.HealthJson = JsonSerializer.Serialize(new SiteHealth(_ctx.Now, site.AppVersion ?? "", now, r.Backup), Json);
        await _db.SaveChangesAsync(ct);
        await RefreshAlertsAsync(site, ct);
        return new IngestResult(1);
    }

    public async Task<Result<IngestResult>> SnapshotsAsync(CloudSite site, SnapshotBatch batch, CancellationToken ct)
    {
        if (batch.Snapshots is null || batch.Snapshots.Count == 0) return new IngestResult(0);
        if (batch.Snapshots.Count > MaxDaysPerBatch) return Error.Validation($"Send at most {MaxDaysPerBatch} days at a time.");
        var today = _ctx.Today;
        if (batch.Snapshots.Any(s => s.Date > today.AddDays(1) || s.Date < today.AddYears(-3))) return Error.Validation("A day is out of range.");
        if (batch.Snapshots.Any(s => (s.Metrics?.Count ?? 0) > 300 || (s.Breakdowns?.Count ?? 0) > 300)) return Error.Validation("Too many figures.");
        var dates = batch.Snapshots.Select(s => s.Date).Distinct().ToList();
        var existing = await _db.Snapshots.Where(s => s.SiteId == site.Id && dates.Contains(s.Date)).ToDictionaryAsync(s => s.Date, ct);
        foreach (var s in batch.Snapshots.GroupBy(x => x.Date).Select(g => g.Last()))
        {
            var metrics = (s.Metrics ?? new()).Where(kv => kv.Key.Length <= 64 && !kv.Key.StartsWith("now.", StringComparison.Ordinal) && !CloudMath.IsDerived(kv.Key))
                .ToDictionary(kv => kv.Key, kv => kv.Value);
            var breakdowns = (s.Breakdowns ?? new()).Where(b => b.Key.Length <= 64 && b.Label.Length <= 128).ToList();
            if (!existing.TryGetValue(s.Date, out var row)) { row = new SiteSnapshot { SiteId = site.Id, Date = s.Date }; _db.Snapshots.Add(row); }
            row.MetricsJson = JsonSerializer.Serialize(metrics, Json); row.BreakdownsJson = JsonSerializer.Serialize(breakdowns, Json); row.ReceivedAt = _ctx.Now;
        }
        var latest = dates.Max();
        if (site.LastSnapshotDate is null || latest > site.LastSnapshotDate) site.LastSnapshotDate = latest;
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return Error.Conflict("The same days arrived twice at once; they will be sent again."); }
        await RefreshAlertsAsync(site, ct);
        return new IngestResult(dates.Count);
    }

    // ================= alerts =================

    internal static SiteHealth? Health(CloudSite s) => s.HealthJson is null ? null : JsonSerializer.Deserialize<SiteHealth>(s.HealthJson, Json);
    internal static Dictionary<string, decimal> Metrics(SiteSnapshot? s) => s is null ? new() : JsonSerializer.Deserialize<Dictionary<string, decimal>>(s.MetricsJson, Json) ?? new();

    /// <summary>Opens, updates and clears the site's alerts from its last heartbeat and its figures for its own today.</summary>
    public async Task RefreshAlertsAsync(CloudSite site, CancellationToken ct, CloudMath.AlertSettings? settings = null)
    {
        settings ??= await _ctx.AlertSettingsAsync(ct);
        var health = Health(site);
        var siteToday = SiteToday(site, _ctx.Now);
        var today = await _db.Snapshots.AsNoTracking().FirstOrDefaultAsync(x => x.SiteId == site.Id && x.Date == siteToday, ct);
        var findings = CloudMath.Evaluate(site.Status, site.LastSeenAt, health, today is null ? null : Metrics(today), _ctx.Now, settings);
        var open = await _db.Alerts.Where(a => a.SiteId == site.Id && a.ClearedAt == null).ToListAsync(ct);
        foreach (var f in findings)
        {
            var a = open.FirstOrDefault(x => x.Kind == f.Kind);
            if (a is null) _db.Alerts.Add(new SiteAlert { CompanyId = site.CompanyId, SiteId = site.Id, Kind = f.Kind, Severity = f.Severity, Message = f.Message, RaisedAt = _ctx.Now, LastSeenAt = _ctx.Now });
            else { a.Severity = f.Severity; a.Message = f.Message; a.LastSeenAt = _ctx.Now; }
        }
        foreach (var a in open.Where(a => findings.All(f => f.Kind != a.Kind))) a.ClearedAt = _ctx.Now;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The date at the property right now (its own time zone when it reported one).</summary>
    public static DateOnly SiteToday(CloudSite s, DateTimeOffset nowUtc)
    {
        TimeZoneInfo tz;
        try { tz = s.TimeZone is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(s.TimeZone); } catch { tz = TimeZoneInfo.Utc; }
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, tz).DateTime);
    }

    /// <summary>The hub's background check: sites gone quiet, backups gone stale.</summary>
    public async Task<int> SweepAsync(CancellationToken ct)
    {
        if (!_ctx.IsHub) return 0;
        var settings = await _ctx.AlertSettingsAsync(ct);
        var sites = await _db.Sites.Where(s => s.Status == SiteStatus.Active).ToListAsync(ct);
        foreach (var s in sites) await RefreshAlertsAsync(s, ct, settings);
        return sites.Count;
    }

    private static AlertDto Dto(SiteAlert a, string site) => new(a.Id, a.SiteId, site, a.Kind, a.Severity, a.Message, a.RaisedAt, a.LastSeenAt, a.ClearedAt, a.AcknowledgedAt, a.AcknowledgedByName);

    public async Task<Result<IReadOnlyList<AlertDto>>> AlertsAsync(bool openOnly, Guid? siteId, CancellationToken ct)
    {
        if (!_ctx.IsHub) return NotHub;
        var names = await _db.Sites.AsNoTracking().Where(s => s.CompanyId == _ctx.CompanyId).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var q = _db.Alerts.AsNoTracking().Where(a => a.CompanyId == _ctx.CompanyId);
        if (openOnly) q = q.Where(a => a.ClearedAt == null);
        if (siteId is { } sid) q = q.Where(a => a.SiteId == sid);
        var list = await q.OrderByDescending(a => a.Severity).ThenByDescending(a => a.RaisedAt).Take(300).ToListAsync(ct);
        return list.Select(a => Dto(a, names.GetValueOrDefault(a.SiteId) ?? "")).ToList();
    }

    public async Task<Result<AlertDto>> AcknowledgeAsync(Guid id, CancellationToken ct)
    {
        if (!_ctx.IsHub) return NotHub;
        var a = await _db.Alerts.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (a is null) return Error.NotFound("Alert");
        if (a.AcknowledgedAt is null) { a.AcknowledgedAt = _ctx.Now; a.AcknowledgedByName = await _ctx.UserNameAsync(ct); await _db.SaveChangesAsync(ct); }
        var site = await _db.Sites.AsNoTracking().Where(s => s.Id == a.SiteId).Select(s => s.Name).FirstOrDefaultAsync(ct) ?? "";
        return Dto(a, site);
    }

    // ================= owners' dashboards =================

    private SiteCardDto Card(CloudSite s, SiteSnapshot? day, int openAlerts, CloudMath.AlertSettings settings)
    {
        var health = Health(s);
        var m = Metrics(day);
        return new SiteCardDto(s.Id, s.Name, s.Status, s.BranchName, s.Currency, s.LastSeenAt, CloudMath.IsOnline(s.LastSeenAt, _ctx.Now, settings.OfflineMinutes), s.AppVersion,
            CloudMath.WithDerived(m), health?.Now ?? new(), health?.Backup, openAlerts, m.GetValueOrDefault("rooms.revenue_estimated") > 0);
    }

    public async Task<Result<OverviewDto>> OverviewAsync(DateOnly? date, CancellationToken ct)
    {
        if (!_ctx.IsHub) return NotHub;
        var d = date ?? _ctx.Today;
        var settings = await _ctx.AlertSettingsAsync(ct);
        var sites = await _db.Sites.AsNoTracking().Where(s => s.CompanyId == _ctx.CompanyId && s.Status == SiteStatus.Active).OrderBy(s => s.Name).ToListAsync(ct);
        var ids = sites.Select(s => s.Id).ToList();
        var from = d.AddDays(-13);
        var snaps = await _db.Snapshots.AsNoTracking().Where(x => ids.Contains(x.SiteId) && x.Date >= from && x.Date <= d).ToListAsync(ct);
        var alerts = await _db.Alerts.AsNoTracking().Where(a => a.CompanyId == _ctx.CompanyId && a.ClearedAt == null && ids.Contains(a.SiteId))
            .OrderByDescending(a => a.Severity).ThenByDescending(a => a.RaisedAt).ToListAsync(ct);
        var cards = sites.Select(s => Card(s, snaps.FirstOrDefault(x => x.SiteId == s.Id && x.Date == d), alerts.Count(a => a.SiteId == s.Id), settings)).ToList();
        var totals = CloudMath.Sum(cards.Select(c => (IReadOnlyDictionary<string, decimal>)c.Metrics));
        var trend = snaps.Select(x => { var m = CloudMath.WithDerived(Metrics(x)); return new TrendPointDto(x.Date, x.SiteId, m.GetValueOrDefault("sales.total"), m.GetValueOrDefault("rooms.revenue"), m.GetValueOrDefault("rooms.occupancy")); })
            .OrderBy(t => t.Date).ToList();
        var names = sites.ToDictionary(s => s.Id, s => s.Name);
        return new OverviewDto(d, cards, totals, sites.Select(s => s.Currency ?? "GHS").Distinct().ToList(), alerts.Take(30).Select(a => Dto(a, names[a.SiteId])).ToList(), trend);
    }

    public async Task<Result<SiteDetailDto>> SiteAsync(Guid id, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (!_ctx.IsHub) return NotHub;
        var s = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (s is null) return Error.NotFound("Property");
        var t = to ?? SiteToday(s, _ctx.Now);
        var f = from ?? t.AddDays(-29);
        if (f > t) return Error.Validation("The start is after the end.");
        if (t.DayNumber - f.DayNumber > 400) return Error.Validation("Choose at most 400 days.");
        var snaps = await _db.Snapshots.AsNoTracking().Where(x => x.SiteId == id && x.Date >= f && x.Date <= t).OrderBy(x => x.Date).ToListAsync(ct);
        var settings = await _ctx.AlertSettingsAsync(ct);
        var alerts = await _db.Alerts.AsNoTracking().Where(a => a.SiteId == id && (a.ClearedAt == null || a.RaisedAt >= _ctx.Now.AddDays(-14)))
            .OrderByDescending(a => a.ClearedAt == null).ThenByDescending(a => a.RaisedAt).Take(50).ToListAsync(ct);
        var last = snaps.LastOrDefault();
        var breakdowns = last is null ? new List<Osampim.Shared.Abstractions.SiteBreakdown>()
            : JsonSerializer.Deserialize<List<Osampim.Shared.Abstractions.SiteBreakdown>>(last.BreakdownsJson, Json) ?? new();
        var card = Card(s, snaps.FirstOrDefault(x => x.Date == t), alerts.Count(a => a.ClearedAt == null), settings);
        return new SiteDetailDto(card, f, t, snaps.Select(x => new SeriesPointDto(x.Date, CloudMath.WithDerived(Metrics(x)))).ToList(), last?.Date, breakdowns,
            alerts.Select(a => Dto(a, s.Name)).ToList(), CloudMath.Sum(snaps.Select(x => (IReadOnlyDictionary<string, decimal>)Metrics(x))));
    }

    // ================= managing sites =================

    private static SiteDto Dto(CloudSite s) => new(s.Id, s.Name, s.Status, s.KeyPrefix, s.CreatedAt, s.CreatedByName, s.LinkedAt, s.LastSeenAt, s.LastAddress, s.AppVersion,
        s.BranchName, s.BranchCode, s.LastSnapshotDate);

    public async Task<Result<IReadOnlyList<SiteDto>>> SitesAsync(CancellationToken ct)
    {
        if (!_ctx.IsHub) return NotHub;
        var list = await _db.Sites.AsNoTracking().Where(s => s.CompanyId == _ctx.CompanyId).OrderBy(s => s.Status).ThenBy(s => s.Name).ToListAsync(ct);
        return list.Select(Dto).ToList();
    }

    private static string? CheckName(string? name) => string.IsNullOrWhiteSpace(name) || name.Trim().Length > 128 ? "Name the property (at most 128 characters)." : null;

    public async Task<Result<SiteKeyDto>> AddSiteAsync(SaveSiteRequest r, CancellationToken ct)
    {
        if (!_ctx.IsHub) return NotHub;
        if (CheckName(r.Name) is { } why) return Error.Validation(why);
        if (await _db.Sites.CountAsync(s => s.CompanyId == _ctx.CompanyId && s.Status == SiteStatus.Active, ct) >= 200) return Error.Conflict("200 properties at most.");
        var s = new CloudSite(Guid.NewGuid()) { CompanyId = _ctx.CompanyId, Name = r.Name.Trim(), CreatedAt = _ctx.Now, CreatedByName = await _ctx.UserNameAsync(ct) };
        var key = CloudMath.NewKey(s.Id);
        s.KeyHash = CloudMath.Hash(key); s.KeyPrefix = CloudMath.Prefix(key);
        _db.Sites.Add(s);
        await _db.SaveChangesAsync(ct);
        return new SiteKeyDto(Dto(s), key);
    }

    private async Task<Result<CloudSite>> LoadAsync(Guid id, CancellationToken ct)
    {
        if (!_ctx.IsHub) return NotHub;
        var s = await _db.Sites.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        return s is null ? Error.NotFound("Property") : s;
    }

    public async Task<Result<SiteDto>> RenameAsync(Guid id, SaveSiteRequest r, CancellationToken ct)
    {
        if (CheckName(r.Name) is { } why) return Error.Validation(why);
        var s = await LoadAsync(id, ct);
        if (!s.IsSuccess) return s.Error;
        s.Value.Name = r.Name.Trim();
        await _db.SaveChangesAsync(ct);
        return Dto(s.Value);
    }

    /// <summary>A new key; the old one stops working at once (a stolen key, or a replaced server).</summary>
    public async Task<Result<SiteKeyDto>> NewKeyAsync(Guid id, CancellationToken ct)
    {
        var s = await LoadAsync(id, ct);
        if (!s.IsSuccess) return s.Error;
        var key = CloudMath.NewKey(s.Value.Id);
        s.Value.KeyHash = CloudMath.Hash(key); s.Value.KeyPrefix = CloudMath.Prefix(key); s.Value.Status = SiteStatus.Active;
        await _db.SaveChangesAsync(ct);
        return new SiteKeyDto(Dto(s.Value), key);
    }

    public async Task<Result<SiteDto>> RevokeAsync(Guid id, CancellationToken ct)
    {
        var s = await LoadAsync(id, ct);
        if (!s.IsSuccess) return s.Error;
        s.Value.Status = SiteStatus.Revoked;
        foreach (var a in await _db.Alerts.Where(a => a.SiteId == id && a.ClearedAt == null).ToListAsync(ct)) a.ClearedAt = _ctx.Now;
        await _db.SaveChangesAsync(ct);
        return Dto(s.Value);
    }
}
