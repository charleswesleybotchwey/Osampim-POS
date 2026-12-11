using System.Diagnostics;
using Osampim.Shared;

namespace Osampim.Api.Onboarding;

/// <summary>
/// Asks Tailscale on this PC whether it is signed in and passing traffic to this server. Read-only: it never changes Tailscale's
/// settings (turning remote access on is done by the person at the server PC, with "Turn on remote access" in the Start menu).
/// The commands are fixed; nothing a caller sends reaches them. Answers are kept for a few seconds so a page cannot start a process per request.
/// </summary>
public sealed class TailscaleProbe
{
    private static readonly TimeSpan Keep = TimeSpan.FromSeconds(10);
    private readonly SemaphoreSlim _one = new(1, 1);
    private (DateTimeOffset At, int Port, TailscaleState State)? _last;

    public async Task<TailscaleState> StateAsync(int port, CancellationToken ct)
    {
        if (_last is { } l && l.Port == port && DateTimeOffset.UtcNow - l.At < Keep) return l.State;
        await _one.WaitAsync(ct);
        try
        {
            if (_last is { } again && again.Port == port && DateTimeOffset.UtcNow - again.At < Keep) return again.State;
            var exe = Find();
            var state = exe is null
                ? RemoteAccess.Parse(false, null, null, port)
                : RemoteAccess.Parse(true, await RunAsync(exe, "status --json", ct), await RunAsync(exe, "serve status --json", ct), port);
            _last = (DateTimeOffset.UtcNow, port, state);
            return state;
        }
        finally { _one.Release(); }
    }

    private static string? Find()
    {
        var names = OperatingSystem.IsWindows() ? new[] { "tailscale.exe" } : new[] { "tailscale" };
        var folders = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale"));
            folders.Add(@"C:\Program Files\Tailscale");
        }
        else folders.AddRange(new[] { "/usr/bin", "/usr/local/bin", "/usr/sbin" });
        foreach (var f in folders) foreach (var n in names) { var p = Path.Combine(f, n); if (File.Exists(p)) return p; }
        return null;
    }

    private static async Task<string?> RunAsync(string exe, string arguments, CancellationToken ct)
    {
        try
        {
            using var p = new Process { StartInfo = new ProcessStartInfo(exe, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true } };
            if (!p.Start()) return null;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                var read = p.StandardOutput.ReadToEndAsync(limit.Token);
                _ = p.StandardError.ReadToEndAsync(limit.Token);
                await p.WaitForExitAsync(limit.Token);
                var text = await read;
                return p.ExitCode == 0 ? text : null;
            }
            catch (OperationCanceledException) { try { p.Kill(true); } catch (InvalidOperationException) { } return null; }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return null; }
    }
}
