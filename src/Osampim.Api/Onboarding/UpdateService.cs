using System.Diagnostics;
using Osampim.Infrastructure.Backups;
using Osampim.Infrastructure.Onboarding;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Security;

namespace Osampim.Api.Onboarding;

public sealed record UpdateState(
    string Current, string? Feed, DateTimeOffset? CheckedAt, UpdateManifest? Available, string? Error,
    string Phase, string? Message, bool CanInstall, string? CannotInstallReason);

/// <summary>
/// Sprint 5.4 — the Update button. Checks the release feed (daily and on demand), and on request downloads the new installer, checks its
/// SHA-256 against the feed, takes a backup and then runs the installer on its own (as a one-off Windows task, so it outlives this
/// process, which the installer stops). The installer keeps the settings and data and restarts the server.
/// </summary>
public sealed class UpdateService(IConfiguration config, IHostEnvironment env, IHttpClientFactory http, BackupService backups, IServiceProvider services, ILogger<UpdateService> log)
    : BackgroundService
{
    private readonly object _gate = new();
    private DateTimeOffset? _checkedAt;
    private UpdateManifest? _available;
    private string? _error;
    private string _phase = "idle";
    private string? _message;
    private string? _announced;

    private string? Feed => config["Updates:FeedUrl"] is { Length: > 0 } f ? f : ServerVersion.BuiltInFeed;
    private IReadOnlyCollection<string> Hosts => config.GetSection("Updates:AllowedHosts").Get<string[]>() is { Length: > 0 } h ? h : UpdateMath.DefaultHosts;
    private string Folder => Path.GetFullPath(config["Updates:Directory"] ?? Path.Combine(env.ContentRootPath, "updates"));

    private string? CannotInstall =>
        !OperatingSystem.IsWindows() ? "Automatic install works on the Windows server. For Docker, pull the new image and restart."
        : !config.GetValue("Updates:AllowInstall", true) ? "Automatic install is turned off in the server settings (Updates:AllowInstall)."
        : null;

    public UpdateState State()
    {
        lock (_gate) return new(ServerVersion.Current, Feed, _checkedAt, _available, _error, _phase, _message, CannotInstall is null, CannotInstall);
    }

    public async Task<UpdateState> CheckAsync(CancellationToken ct)
    {
        if (Feed is not { } feed || !Uri.TryCreate(feed, UriKind.Absolute, out var feedUri) || !UpdateMath.Allowed(feedUri, Hosts))
        {
            lock (_gate) { _error = Feed is null ? "This build has no update source. Set Updates:FeedUrl in the server settings." : "The update source address is not allowed."; _checkedAt = DateTimeOffset.UtcNow; }
            return State();
        }
        try
        {
            using var client = http.CreateClient("updates");
            using var quick = CancellationTokenSource.CreateLinkedTokenSource(ct);
            quick.CancelAfter(TimeSpan.FromSeconds(30));
            using var res = await client.GetAsync(feedUri, quick.Token);
            if (!UpdateMath.Allowed(res.RequestMessage?.RequestUri, Hosts)) throw new InvalidOperationException("The update source redirected to an address that is not allowed.");
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException(res.StatusCode == System.Net.HttpStatusCode.NotFound
                ? "No release is published yet (or the release page is private)." : $"The update source answered {(int)res.StatusCode}.");
            var (m, error) = UpdateMath.Read(await res.Content.ReadAsStringAsync(quick.Token), Hosts);
            if (m is null) throw new InvalidOperationException(error);
            lock (_gate) { _available = UpdateMath.IsNewer(m.Version, ServerVersion.Current) ? m : null; _error = null; _checkedAt = DateTimeOffset.UtcNow; }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            lock (_gate) { _error = e is HttpRequestException or TaskCanceledException ? "Could not reach the update source. Is the server online?" : e.Message; _checkedAt = DateTimeOffset.UtcNow; }
        }
        return State();
    }

    /// <summary>Starts installing the available update in the background. Returns a reason when it cannot start.</summary>
    public string? Start(string? by)
    {
        if (CannotInstall is { } no) return no;
        UpdateManifest m;
        lock (_gate)
        {
            if (_available is null) return "There is no newer version to install. Check again first.";
            if (_phase is not ("idle" or "failed")) return "An update is already in progress.";
            m = _available; _phase = "downloading"; _message = $"Downloading version {m.Version}…";
        }
        log.LogWarning("Update to {Version} started by {User}.", m.Version, by);
        _ = Task.Run(() => InstallAsync(m));
        return null;
    }

    private void Set(string phase, string message) { lock (_gate) { _phase = phase; _message = message; } }

    private async Task InstallAsync(UpdateManifest m)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var file = Path.Combine(Folder, $"Osampim-Setup-{UpdateMath.Parse(m.Version)}.exe");
            using (var client = http.CreateClient("updates"))
            using (var res = await client.GetAsync(m.Url, HttpCompletionOption.ResponseHeadersRead))
            {
                if (!UpdateMath.Allowed(res.RequestMessage?.RequestUri, Hosts)) throw new InvalidOperationException("The download was redirected to an address that is not allowed.");
                res.EnsureSuccessStatusCode();
                if (res.Content.Headers.ContentLength > 1_500_000_000) throw new InvalidOperationException("The download is larger than expected.");
                await using var src = await res.Content.ReadAsStreamAsync();
                await using var dst = File.Create(file);
                await src.CopyToAsync(dst);
            }
            if (await UpdateMath.Sha256Async(file, CancellationToken.None) != m.Sha256)
            {
                File.Delete(file);
                throw new InvalidOperationException("The downloaded file did not match its checksum, so it was deleted. Try again later.");
            }

            Set("backing-up", "Backing up the data before installing…");
            if (await backups.RunBackupAsync(CancellationToken.None) is null) throw new InvalidOperationException("The backup before the update failed, so nothing was installed. See Settings → System → Backups.");

            Set("installing", $"Installing version {m.Version}. The server restarts in a minute or two; tills reconnect by themselves.");
            var logFile = Path.Combine(Folder, $"install-{UpdateMath.Parse(m.Version)}.log");
            var command = $"\"{file}\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=\"{logFile}\"";
            if (command.Length > 260) command = $"\"{file}\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
            Run("schtasks.exe", ["/Create", "/TN", "OsampimUpdate", "/TR", command, "/SC", "ONCE", "/ST", "00:00", "/RU", "SYSTEM", "/RL", "HIGHEST", "/F"]);
            Run("schtasks.exe", ["/Run", "/TN", "OsampimUpdate"]);
        }
        catch (Exception e)
        {
            log.LogError(e, "Update to {Version} failed", m.Version);
            Set("failed", e is InvalidOperationException or HttpRequestException ? e.Message : "The update failed. See the server log.");
        }
    }

    private static void Run(string exe, string[] args)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        var p = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {exe}.");
        p.WaitForExit(30_000);
        if (p.ExitCode != 0) throw new InvalidOperationException($"Windows did not accept the install task: {p.StandardError.ReadToEnd().Trim()}");
    }

    // Checks once a day; tells the owners once per new version.
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Updates:AutoCheck", true)) return;
        try { await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            var s = await CheckAsync(stoppingToken);
            if (s.Available is { } m && _announced != m.Version)
            {
                _announced = m.Version;
                try
                {
                    using var scope = services.CreateScope();
                    var company = scope.ServiceProvider.GetRequiredService<Osampim.Modules.Organisation.Persistence.OrganisationDbContext>().Companies.OrderBy(x => x.Id).Select(c => (Guid?)c.Id).FirstOrDefault();
                    if (company is { } id)
                        await scope.ServiceProvider.GetRequiredService<IInbox>().SendToPermissionAsync(id, null, Permissions.SystemUpdate,
                            new InboxItem($"Osampim {m.Version} is available", "You are on " + s.Current + ". Install it under Settings → System → Updates (it backs up first).", "/settings/system", "info", "updates"), stoppingToken);
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogDebug(e, "Update notice failed"); }
            }
            try { await Task.Delay(TimeSpan.FromHours(24), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
