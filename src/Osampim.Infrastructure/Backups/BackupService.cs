using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Osampim.Infrastructure.Backups;

public sealed class BackupOptions
{
    public const string Section = "Backups";
    public bool Enabled { get; set; } = true;
    /// <summary>Local time (HH:mm) to run the daily dump.</summary>
    public string DailyAt { get; set; } = "02:30";
    public string Directory { get; set; } = "backups";
    public int KeepDays { get; set; } = 30;
    /// <summary>Full path to pg_dump; if empty, assumes it is on PATH.</summary>
    public string PgDumpPath { get; set; } = "pg_dump";
    /// <summary>
    /// Sprint 4.5: the passphrase that encrypts backups sent off-site (Backups__EncryptionPassphrase). Keep it outside this server too —
    /// without it an off-site backup cannot be restored. Not stored in the database, because the database is what is being backed up.
    /// </summary>
    public string? EncryptionPassphrase { get; set; }
    public OffsiteOptions Offsite { get; set; } = new();
}

/// <summary>Runs pg_dump once a day (custom format, compressed) and prunes old files. Status is exposed through /api/system/backups.</summary>
public sealed class BackupService : BackgroundService
{
    private readonly BackupOptions _options;
    private readonly string _connectionString;
    private readonly ILogger<BackupService> _log;
    private readonly BackupStatus _status;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromHours(3) };
    private readonly SemaphoreSlim _running = new(1, 1);

    public BackupService(IConfiguration configuration, ILogger<BackupService> log, BackupStatus status)
    {
        _options = configuration.GetSection(BackupOptions.Section).Get<BackupOptions>() ?? new BackupOptions();
        _connectionString = configuration.GetConnectionString("Default") ?? throw new InvalidOperationException("ConnectionStrings:Default missing");
        _log = log;
        _status = status;
        _status.OffsiteTarget = _options.Offsite.Enabled ? _options.Offsite.Describe() : null;
        _status.Encrypted = _options.Offsite.Enabled && BackupCrypto.CheckPassphrase(_options.EncryptionPassphrase) is null;
        if (_options.Offsite.Enabled && (_options.Offsite.Problem() ?? BackupCrypto.CheckPassphrase(_options.EncryptionPassphrase)) is { } why) _status.OffsiteError = why;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = DelayUntilNextRun();
            _status.NextRunAt = DateTimeOffset.Now.Add(delay);
            try { await Task.Delay(delay, stoppingToken); } catch (OperationCanceledException) { break; }
            await RunBackupAsync(stoppingToken);
        }
    }

    public async Task<string?> RunBackupAsync(CancellationToken ct)
    {
        await _running.WaitAsync(ct);
        try { return await RunCoreAsync(ct); }
        finally { _running.Release(); }
    }

    private async Task<string?> RunCoreAsync(CancellationToken ct)
    {
        try
        {
            System.IO.Directory.CreateDirectory(_options.Directory);
            var cs = new NpgsqlConnectionStringBuilder(_connectionString);
            var file = Path.Combine(_options.Directory, $"osampim_{DateTime.Now:yyyyMMdd_HHmmss}.dump");

            var psi = new ProcessStartInfo(_options.PgDumpPath)
            {
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-h"); psi.ArgumentList.Add(cs.Host ?? "localhost");
            psi.ArgumentList.Add("-p"); psi.ArgumentList.Add(cs.Port.ToString());
            psi.ArgumentList.Add("-U"); psi.ArgumentList.Add(cs.Username ?? "postgres");
            psi.ArgumentList.Add("-F"); psi.ArgumentList.Add("c");
            psi.ArgumentList.Add("-f"); psi.ArgumentList.Add(file);
            psi.ArgumentList.Add(cs.Database ?? "osampim");
            psi.Environment["PGPASSWORD"] = cs.Password ?? string.Empty;

            using var proc = Process.Start(psi)!;
            var err = await proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            if (proc.ExitCode != 0) throw new InvalidOperationException($"pg_dump exited {proc.ExitCode}: {err}");

            _status.LastRunAt = DateTimeOffset.Now;
            _status.LastFile = file;
            _status.LastError = null;
            Prune();
            _log.LogInformation("Backup written to {File}", file);
            if (_options.Offsite.Enabled) await SendOffsiteAsync(file, ct);
            return file;
        }
        catch (Exception ex)
        {
            _status.LastError = ex.Message;
            _log.LogError(ex, "Backup failed");
            return null;
        }
    }

    /// <summary>Encrypts the dump and copies it off the property, then removes off-site copies past the keep period. A failure is recorded, not thrown: the local backup stands.</summary>
    private async Task SendOffsiteAsync(string file, CancellationToken ct)
    {
        var why = _options.Offsite.Problem() ?? BackupCrypto.CheckPassphrase(_options.EncryptionPassphrase);
        if (why is not null) { _status.OffsiteError = why; _log.LogWarning("Off-site backup skipped: {Why}", why); return; }
        var encrypted = file + BackupCrypto.Extension;
        try
        {
            await using (var input = File.OpenRead(file))
            await using (var output = File.Create(encrypted))
                await BackupCrypto.EncryptAsync(input, output, _options.EncryptionPassphrase!, ct);
            var store = OffsiteStores.Create(_options.Offsite, Http);
            var name = Path.GetFileName(encrypted);
            await store.PutAsync(name, encrypted, ct);
            _status.LastOffsiteAt = DateTimeOffset.Now; _status.LastOffsiteFile = name; _status.OffsiteError = null;
            _status.LastOffsiteBytes = new FileInfo(encrypted).Length;
            _log.LogInformation("Encrypted backup sent off-site to {Target} as {Name}", _options.Offsite.Describe(), name);
            try
            {
                foreach (var old in OffsiteStores.ToPrune(await store.ListAsync(ct), DateTimeOffset.UtcNow, _options.Offsite.KeepDays))
                    await store.DeleteAsync(old.Name, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Could not remove old off-site backups"); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _status.OffsiteError = ex.Message;
            _log.LogError(ex, "Off-site backup failed");
        }
        finally
        {
            try { File.Delete(encrypted); } catch { }
        }
    }

    /// <summary>Writes, lists and deletes a small encrypted test file at the off-site destination.</summary>
    public async Task<string?> TestOffsiteAsync(CancellationToken ct)
    {
        if (!_options.Offsite.Enabled) return "No off-site destination is set (Backups:Offsite:Provider).";
        if ((_options.Offsite.Problem() ?? BackupCrypto.CheckPassphrase(_options.EncryptionPassphrase)) is { } why) return why;
        var dir = System.IO.Directory.CreateDirectory(_options.Directory).FullName;
        var plain = Path.Combine(dir, $"osampim_test_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
        var enc = plain + BackupCrypto.Extension;
        try
        {
            await File.WriteAllTextAsync(plain, "Osampim off-site backup test", ct);
            await using (var i = File.OpenRead(plain)) await using (var o = File.Create(enc)) await BackupCrypto.EncryptAsync(i, o, _options.EncryptionPassphrase!, ct);
            var store = OffsiteStores.Create(_options.Offsite, Http);
            var name = Path.GetFileName(enc);
            await store.PutAsync(name, enc, ct);
            var found = (await store.ListAsync(ct)).Any(x => x.Name == name);
            await store.DeleteAsync(name, ct);
            return found ? null : "The test file was written but could not be listed back.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return ex.Message; }
        finally { try { File.Delete(plain); File.Delete(enc); } catch { } }
    }

    private void Prune()
    {
        var cutoff = DateTime.Now.AddDays(-_options.KeepDays);
        foreach (var f in new DirectoryInfo(_options.Directory).GetFiles("osampim_*.dump"))
            if (f.CreationTime < cutoff) f.Delete();
    }

    private TimeSpan DelayUntilNextRun()
    {
        var parts = _options.DailyAt.Split(':');
        var hour = int.Parse(parts[0]); var minute = parts.Length > 1 ? int.Parse(parts[1]) : 0;
        var now = DateTime.Now;
        var next = new DateTime(now.Year, now.Month, now.Day, hour, minute, 0);
        if (next <= now) next = next.AddDays(1);
        return next - now;
    }
}

public sealed class BackupStatus
{
    public DateTimeOffset? LastRunAt { get; set; }
    public DateTimeOffset? NextRunAt { get; set; }
    public string? LastFile { get; set; }
    public string? LastError { get; set; }
    // Sprint 4.5: the encrypted copy off the property
    public string? OffsiteTarget { get; set; }
    public bool Encrypted { get; set; }
    public DateTimeOffset? LastOffsiteAt { get; set; }
    public string? LastOffsiteFile { get; set; }
    public long? LastOffsiteBytes { get; set; }
    public string? OffsiteError { get; set; }
    public bool IsStale => LastRunAt is null || DateTimeOffset.Now - LastRunAt > TimeSpan.FromHours(26);
}
