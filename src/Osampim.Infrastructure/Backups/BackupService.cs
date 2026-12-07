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
}

/// <summary>Runs pg_dump once a day (custom format, compressed) and prunes old files. Status is exposed through /api/system/backups.</summary>
public sealed class BackupService : BackgroundService
{
    private readonly BackupOptions _options;
    private readonly string _connectionString;
    private readonly ILogger<BackupService> _log;
    private readonly BackupStatus _status;

    public BackupService(IConfiguration configuration, ILogger<BackupService> log, BackupStatus status)
    {
        _options = configuration.GetSection(BackupOptions.Section).Get<BackupOptions>() ?? new BackupOptions();
        _connectionString = configuration.GetConnectionString("Default") ?? throw new InvalidOperationException("ConnectionStrings:Default missing");
        _log = log;
        _status = status;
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
            return file;
        }
        catch (Exception ex)
        {
            _status.LastError = ex.Message;
            _log.LogError(ex, "Backup failed");
            return null;
        }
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
    public bool IsStale => LastRunAt is null || DateTimeOffset.Now - LastRunAt > TimeSpan.FromHours(26);
}
