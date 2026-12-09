using System.Security.Cryptography;
using System.Text;
using Osampim.Modules.Cloud.Domain;
using Osampim.Modules.Cloud.Dtos;

namespace Osampim.Modules.Cloud.Services;

/// <summary>Rules of the cloud hub and the link that need no database (unit-tested).</summary>
public static class CloudMath
{
    // ---------- site keys ----------

    /// <summary>"osk_" + the site id (32 hex) + "_" + 32 random bytes (base64url). The id lets the hub find the site; only the hash of the whole key is kept.</summary>
    public static string NewKey(Guid siteId) =>
        $"osk_{siteId:N}_{Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_')}";

    public static Guid? SiteIdOf(string? key)
    {
        if (key is null || key.Length is < 60 or > 100 || !key.StartsWith("osk_", StringComparison.Ordinal) || key[36] != '_') return null;
        return Guid.TryParseExact(key[4..36], "N", out var id) ? id : null;
    }

    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
    public static string Prefix(string key) => key[..16];

    public static bool Matches(string key, string storedHash) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(key)), Encoding.ASCII.GetBytes(storedHash));

    /// <summary>The hub's address as given by the property's administrator: https, or http only for this machine (testing).</summary>
    public static (string? Url, string? Error) NormaliseHubUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (null, "Enter the hub's address.");
        var s = raw.Trim().TrimEnd('/');
        if (!s.Contains("://")) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || u.Query.Length > 0 || u.Fragment.Length > 0) return (null, "That is not a web address.");
        if (u.Scheme == Uri.UriSchemeHttp && !u.IsLoopback) return (null, "The hub must be reached over https.");
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return (null, "That is not a web address.");
        return (u.GetLeftPart(UriPartial.Path).TrimEnd('/'), null);
    }

    // ---------- what is sent ----------

    /// <summary>The days a property sends on each run: today and yesterday (late changes, the night audit), plus up to <paramref name="batch"/> older days still owed.</summary>
    public static IReadOnlyList<DateOnly> DaysToSend(DateOnly today, DateOnly? backfillFrom, int batch = 7)
    {
        var days = new List<DateOnly> { today, today.AddDays(-1) };
        if (backfillFrom is { } from)
            for (var d = from; d < today.AddDays(-1) && days.Count < batch + 2; d = d.AddDays(1)) days.Add(d);
        return days;
    }

    /// <summary>Where the backfill stands after sending <paramref name="sent"/>: the next day not yet sent, or null when caught up.</summary>
    public static DateOnly? NextBackfill(DateOnly today, DateOnly? backfillFrom, IEnumerable<DateOnly> sent)
    {
        if (backfillFrom is null) return null;
        var older = sent.Where(d => d < today.AddDays(-1)).ToList();
        if (older.Count == 0) return null;
        var next = older.Max().AddDays(1);
        return next >= today.AddDays(-1) ? null : next;
    }

    // ---------- figures ----------

    private static decimal Get(IReadOnlyDictionary<string, decimal> m, string k) => m.TryGetValue(k, out var v) ? v : 0m;

    /// <summary>Adds occupancy %, ADR, RevPAR and average bill to a day's (or a total's) figures.</summary>
    public static Dictionary<string, decimal> WithDerived(IReadOnlyDictionary<string, decimal> m)
    {
        var d = new Dictionary<string, decimal>(m, StringComparer.Ordinal);
        var available = Get(m, "rooms.available");
        var occupied = Get(m, "rooms.occupied");
        var revenue = Get(m, "rooms.revenue");
        var bills = Get(m, "sales.bills");
        if (available > 0)
        {
            d["rooms.occupancy"] = Math.Round(occupied / available * 100m, 1);
            d["rooms.revpar"] = Math.Round(revenue / available, 2);
        }
        if (occupied > 0) d["rooms.adr"] = Math.Round(revenue / occupied, 2);
        if (bills > 0) d["sales.average_bill"] = Math.Round(Get(m, "sales.total") / bills, 2);
        d["revenue.total"] = Get(m, "sales.total") + revenue + Get(m, "rooms.other_revenue") + Get(m, "events.received") + Get(m, "memberships.received");
        return d;
    }

    /// <summary>Adds figures together (several sites, or several days). Flags take the largest value; derived figures are worked out again from the sums.</summary>
    public static Dictionary<string, decimal> Sum(IEnumerable<IReadOnlyDictionary<string, decimal>> list)
    {
        var total = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var m in list)
            foreach (var (k, v) in m)
            {
                if (IsDerived(k)) continue;
                total[k] = k.EndsWith("_estimated", StringComparison.Ordinal) ? Math.Max(total.GetValueOrDefault(k), v) : total.GetValueOrDefault(k) + v;
            }
        return WithDerived(total);
    }

    public static bool IsDerived(string key) => key is "rooms.occupancy" or "rooms.revpar" or "rooms.adr" or "sales.average_bill" or "revenue.total";

    // ---------- alerts ----------

    public sealed record AlertSettings(int OfflineMinutes = 30, decimal CashShort = 50m, int OutboxBacklog = 500, int BackupHours = 26);
    public sealed record AlertFinding(string Kind, AlertSeverity Severity, string Message);

    public static bool IsOnline(DateTimeOffset? lastSeen, DateTimeOffset now, int offlineMinutes) => lastSeen is { } s && now - s <= TimeSpan.FromMinutes(offlineMinutes);

    private static string Ago(TimeSpan t) => t.TotalMinutes < 90 ? $"{(int)t.TotalMinutes} minutes" : t.TotalHours < 48 ? $"{(int)t.TotalHours} hours" : $"{(int)t.TotalDays} days";

    /// <summary>What an owner should be told about a site now, from its last heartbeat and today's figures.</summary>
    public static IReadOnlyList<AlertFinding> Evaluate(SiteStatus status, DateTimeOffset? lastSeen, SiteHealth? health, IReadOnlyDictionary<string, decimal>? today, DateTimeOffset now,
        AlertSettings s)
    {
        var list = new List<AlertFinding>();
        if (status != SiteStatus.Active) return list;
        if (lastSeen is null) { list.Add(new("NotLinked", AlertSeverity.Info, "This property's server has not connected yet. Enter the key on it under Settings → Cloud.")); return list; }
        if (!IsOnline(lastSeen, now, s.OfflineMinutes))
            list.Add(new("Offline", AlertSeverity.Critical, $"No contact for {Ago(now - lastSeen.Value)}: the server, its power or its internet may be down."));
        if (health is not null)
        {
            var b = health.Backup;
            if (b.LastError is not null) list.Add(new("BackupFailed", AlertSeverity.Critical, $"The last backup failed: {Cut(b.LastError, 180)}"));
            else if (b.LastRunAt is null || now - b.LastRunAt > TimeSpan.FromHours(s.BackupHours))
                list.Add(new("BackupStale", AlertSeverity.Warning, b.LastRunAt is null ? "No backup has been made since the server started." : $"No backup for {Ago(now - b.LastRunAt.Value)}."));
            if (b.OffsiteTarget is null) list.Add(new("NoOffsite", AlertSeverity.Info, "Backups stay on the property only; set up an encrypted off-site copy."));
            else if (b.OffsiteError is not null) list.Add(new("OffsiteFailed", AlertSeverity.Warning, $"Off-site backup failed: {Cut(b.OffsiteError, 180)}"));
            else if (b.LastOffsiteAt is { } at && now - at > TimeSpan.FromHours(s.BackupHours))
                list.Add(new("OffsiteStale", AlertSeverity.Warning, $"No off-site backup for {Ago(now - at)}."));
            var failed = Get(health.Now, "now.offline_failed");
            if (failed > 0) list.Add(new("SyncFailed", AlertSeverity.Warning, $"{failed:0} till operation(s) failed to sync; see Settings → Terminals."));
            var backlog = Get(health.Now, "now.outbox_backlog");
            if (backlog >= s.OutboxBacklog) list.Add(new("Backlog", AlertSeverity.Warning, $"{backlog:0} background tasks are waiting (journals, messages); the server may be overloaded."));
            var unapplied = Get(health.Now, "now.gateway_unapplied");
            if (unapplied > 0) list.Add(new("GatewayUnapplied", AlertSeverity.Warning, $"{unapplied:0} gateway payment(s) received but not recorded on any bill."));
            var overdue = Get(health.Now, "now.maint_overdue");
            if (overdue > 0) list.Add(new("MaintenanceOverdue", AlertSeverity.Info, $"{overdue:0} maintenance ticket(s) are overdue."));
        }
        if (today is not null)
        {
            var variance = Get(today, "cash.variance");
            if (variance <= -s.CashShort) list.Add(new("CashShort", AlertSeverity.Warning, $"Tills closed today are {-variance:N2} short."));
            var sales = Get(today, "sales.total");
            var voids = Get(today, "sales.void_total");
            if (voids > 0 && voids >= Math.Max(200m, sales * 0.1m)) list.Add(new("HighVoids", AlertSeverity.Warning, $"Bills worth {voids:N2} were voided today ({Get(today, "sales.voids"):0})."));
        }
        return list;
    }

    private static string Cut(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
}
