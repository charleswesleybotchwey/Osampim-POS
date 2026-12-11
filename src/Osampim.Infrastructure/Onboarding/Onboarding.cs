using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Osampim.Infrastructure.Onboarding;

// Sprint 5.4 — simpler set-up: the first-run wizard, devices that find the server and ask to join, and server updates.

/// <summary>What the first-run wizard sends.</summary>
public sealed record SetupRequest(string BusinessName, string? PropertyName, string FullName, string Username, string Password, string? Pin, string? SetupCode);

/// <summary>
/// Guards the first-run wizard. Until someone has made the owner account, anyone who can reach the server could otherwise claim it, so
/// the wizard is open without a code only on the server PC itself (loopback). From another device it needs the set-up code, which the
/// server writes to its log and to setup-code.txt beside the program (where only someone at the server, or its host, can read it).
/// </summary>
public sealed class SetupGate
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"; // no 0/O, 1/I/L
    public string Code { get; }

    public SetupGate() : this(null) { }

    /// <summary>
    /// A new code every start, unless the install script chose one (Setup:Code): an online server has nobody sitting at it to read
    /// setup-code.txt, so its script makes a random code, keeps it in the server's private settings and shows it to the installer.
    /// A code that is short or has other characters is ignored, so a weak one cannot be configured by mistake.
    /// </summary>
    public SetupGate(string? configured)
    {
        var c = (configured ?? "").Trim().ToUpperInvariant().Replace("-", "").Replace(" ", "");
        Code = c.Length is >= 8 and <= 32 && c.All(ch => ch is (>= 'A' and <= 'Z') or (>= '0' and <= '9')) ? c : NewCode(8);
    }

    public static string NewCode(int length) => string.Concat(Enumerable.Range(0, length).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]));

    public bool Allows(IPAddress? remote, string? code)
    {
        if (remote is not null && IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote)) return true;
        if (string.IsNullOrWhiteSpace(code)) return false;
        var given = Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant().Replace("-", "").Replace(" ", ""));
        return CryptographicOperations.FixedTimeEquals(given, Encoding.UTF8.GetBytes(Code));
    }
}

public static partial class SetupRules
{
    [GeneratedRegex("^[a-z0-9._-]{3,32}$")] private static partial Regex UsernamePattern();
    [GeneratedRegex("^[0-9]{4,6}$")] private static partial Regex PinPattern();

    /// <summary>
    /// False when a browser says the request came from another site. Our own page, the desktop app and tools
    /// without a browser (no Origin header) pass.
    /// </summary>
    public static bool SameSite(string? origin, string? fetchSite, string? host)
    {
        if (string.IsNullOrWhiteSpace(origin)) return !string.Equals(fetchSite, "cross-site", StringComparison.OrdinalIgnoreCase);
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var o)) return false;
        if (o.Scheme == "tauri" || o.Host is "tauri.localhost") return true;
        if (o.IsLoopback || o.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return !string.IsNullOrEmpty(host) && string.Equals(o.Authority, host, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The guests' pages (booking site, QR menus, stay pages) and the public API they call.</summary>
    public static bool IsGuestPage(string? path) =>
        path is not null && (path == "/book" || path.StartsWith("/book/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/m/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/stay/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/api/public", StringComparison.OrdinalIgnoreCase));

    /// <summary>Null when the request can be used; otherwise what to fix, in words for the person filling the form.</summary>
    public static string? Check(SetupRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.BusinessName) || r.BusinessName.Trim().Length is < 2 or > 120) return "Enter the business name (2 to 120 characters).";
        if (r.PropertyName is { } p && p.Trim().Length > 80) return "The property name can be at most 80 characters.";
        if (string.IsNullOrWhiteSpace(r.FullName) || r.FullName.Trim().Length is < 2 or > 100) return "Enter your name.";
        var user = (r.Username ?? "").Trim().ToLowerInvariant();
        if (!UsernamePattern().IsMatch(user)) return "The username needs 3 to 32 letters, digits, dots, dashes or underscores, without spaces.";
        var pw = r.Password ?? "";
        if (pw.Length < 8) return "The password needs at least 8 characters.";
        if (!pw.Any(char.IsLetter) || !pw.Any(char.IsDigit)) return "The password needs at least one letter and one digit.";
        if (pw.Contains(user, StringComparison.OrdinalIgnoreCase)) return "The password must not contain the username.";
        if (!string.IsNullOrWhiteSpace(r.Pin) && !PinPattern().IsMatch(r.Pin.Trim())) return "The PIN is 4 to 6 digits.";
        return null;
    }
}

// ---------------- devices asking to join ----------------

public enum JoinStatus { Pending, Approved, Declined }

public sealed class JoinRequest
{
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>Four characters shown on the device and on the manager's screen, so the manager approves the right one.</summary>
    public string Code { get; init; } = "";
    public string DeviceName { get; init; } = "";
    public string Platform { get; init; } = "";
    public string? IpAddress { get; init; }
    public DateTimeOffset RequestedAt { get; init; }
    /// <summary>Hash of the device key the device made for itself; the key never leaves the device except as its own credential.</summary>
    public string KeyHash { get; init; } = "";
    public JoinStatus Status { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecidedBy { get; set; }
    public string? TerminalLabel { get; set; }
}

/// <summary>
/// Join requests live in memory: they last minutes, and a request lost to a restart is simply asked again. The device makes its own key
/// and sends it once; the server keeps only its hash, and on approval puts that hash on the terminal, so no key is ever stored or shown.
/// </summary>
public sealed class JoinRequestStore
{
    public static readonly TimeSpan PendingFor = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan KeptAfterDecision = TimeSpan.FromMinutes(15);
    public const int MaxPending = 30, MaxPendingPerAddress = 5;

    private readonly ConcurrentDictionary<Guid, JoinRequest> _items = new();
    private readonly object _gate = new();

    public (JoinRequest? Request, string? Error) Create(string deviceName, string platform, string? ip, string keyHash, DateTimeOffset now)
    {
        var name = (deviceName ?? "").Trim();
        if (name.Length is < 2 or > 60) return (null, "Give this device a name (2 to 60 characters), such as \"Bar till\".");
        if (string.IsNullOrWhiteSpace(keyHash)) return (null, "The device did not send its key.");
        lock (_gate)
        {
            Sweep(now);
            var pending = _items.Values.Where(x => x.Status == JoinStatus.Pending).ToList();
            if (pending.Any(x => x.KeyHash == keyHash)) return (pending.First(x => x.KeyHash == keyHash), null);
            if (pending.Count >= MaxPending) return (null, "Too many devices are waiting. Ask a manager to approve or decline them first.");
            if (ip is not null && pending.Count(x => x.IpAddress == ip) >= MaxPendingPerAddress) return (null, "This device already has requests waiting.");
            string code;
            do code = SetupGate.NewCode(4); while (pending.Any(x => x.Code == code));
            var r = new JoinRequest { Code = code, DeviceName = name, Platform = Clip(platform, 16) ?? "", IpAddress = ip, RequestedAt = now, KeyHash = keyHash };
            _items[r.Id] = r;
            return (r, null);
        }
    }

    /// <summary>The device reads its own request back; it proves it is the asker with the key whose hash it sent.</summary>
    public JoinRequest? Find(Guid id, string keyHash, DateTimeOffset now)
    {
        lock (_gate) Sweep(now);
        return _items.TryGetValue(id, out var r) && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(r.KeyHash), Encoding.ASCII.GetBytes(keyHash)) ? r : null;
    }

    public IReadOnlyList<JoinRequest> Pending(DateTimeOffset now)
    {
        lock (_gate) { Sweep(now); return _items.Values.Where(x => x.Status == JoinStatus.Pending).OrderBy(x => x.RequestedAt).ToList(); }
    }

    /// <summary>Marks a pending request decided. Returns null when it is gone, expired or already decided.</summary>
    public JoinRequest? Decide(Guid id, bool approve, string? by, string? terminalLabel, DateTimeOffset now)
    {
        lock (_gate)
        {
            Sweep(now);
            if (!_items.TryGetValue(id, out var r) || r.Status != JoinStatus.Pending) return null;
            r.Status = approve ? JoinStatus.Approved : JoinStatus.Declined;
            r.DecidedAt = now; r.DecidedBy = by; r.TerminalLabel = terminalLabel;
            return r;
        }
    }

    /// <summary>Puts a request back to waiting (used when approving failed after it was marked, e.g. the licence is full).</summary>
    public void Reopen(Guid id) { lock (_gate) if (_items.TryGetValue(id, out var r)) { r.Status = JoinStatus.Pending; r.DecidedAt = null; r.DecidedBy = null; r.TerminalLabel = null; } }

    private void Sweep(DateTimeOffset now)
    {
        foreach (var r in _items.Values)
            if ((r.Status == JoinStatus.Pending && now - r.RequestedAt > PendingFor) || (r.DecidedAt is { } d && now - d > KeptAfterDecision))
                _items.TryRemove(r.Id, out _);
    }

    private static string? Clip(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > n ? s.Trim()[..n] : s.Trim();
}

// ---------------- finding the server on the network ----------------

/// <summary>
/// The desktop app broadcasts <see cref="Probe"/> on UDP <see cref="DefaultPort"/>; servers on the network answer with who they are and
/// their web port. The answer names the business and the server's id, nothing more.
/// </summary>
public static class Discovery
{
    public const int DefaultPort = 5001;
    public const string Probe = "OSAMPIM-DISCOVER-1";

    /// <summary>
    /// Only devices on the property's own network get an answer: a probe with a forged internet address would otherwise
    /// make the server send its reply to a stranger (and could be used to flood someone).
    /// </summary>
    public static bool FromLocalNetwork(IPAddress? ip)
    {
        if (ip is null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
    }

    public static bool IsProbe(ReadOnlySpan<byte> data) => data.Length < 64 && Encoding.ASCII.GetString(data).Trim() == Probe;

    public static byte[] Reply(string name, Guid serverId, int port, string version) =>
        JsonSerializer.SerializeToUtf8Bytes(new { app = "osampim", name, id = serverId, port, version }, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    /// <summary>The web port from a Kestrel URL such as http://0.0.0.0:5000 (5000 when there is none).</summary>
    public static int PortFrom(string? url)
    {
        var m = Regex.Match(url ?? "", @"^[a-z]+://[^/]*:(\d{1,5})(/|$)", RegexOptions.IgnoreCase);
        return m.Success && int.TryParse(m.Groups[1].Value, out var p) && p is > 0 and < 65536 ? p : 5000;
    }
}

// ---------------- server updates ----------------

/// <summary>The update feed: a small JSON file published with each release, next to the installer it names.</summary>
public sealed record UpdateManifest(string Version, string Url, string Sha256, string? Notes, DateTimeOffset? Published, long? Size);

public static class UpdateMath
{
    public static readonly string[] DefaultHosts = { "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com" };

    /// <summary>True when <paramref name="candidate"/> is a later version than <paramref name="current"/> (1.2.10 &gt; 1.2.9; a leading v is ignored).</summary>
    public static bool IsNewer(string? candidate, string? current) => Parse(candidate) is { } c && Parse(current) is { } n && c > n;

    public static Version? Parse(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var core = v.Trim().TrimStart('v', 'V').Split('-', '+')[0];
        var parts = core.Split('.');
        if (parts.Length is < 2 or > 4 || parts.Any(p => !int.TryParse(p, out var n) || n < 0)) return null;
        while (parts.Length < 3) parts = parts.Append("0").ToArray();
        return Version.Parse(string.Join('.', parts));
    }

    /// <summary>Only https addresses on the allowed hosts may be fetched, so a changed feed cannot point the server at any download.</summary>
    public static bool Allowed(Uri? url, IReadOnlyCollection<string> hosts) =>
        url is not null && url.Scheme == Uri.UriSchemeHttps && hosts.Any(h => string.Equals(url.Host, h, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads and checks a feed. Returns the manifest or what is wrong with it.</summary>
    public static (UpdateManifest? Manifest, string? Error) Read(string json, IReadOnlyCollection<string> hosts)
    {
        UpdateManifest? m;
        try { m = JsonSerializer.Deserialize<UpdateManifest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { return (null, "The update information could not be read."); }
        if (m is null || Parse(m.Version) is null) return (null, "The update information has no valid version.");
        if (!Uri.TryCreate(m.Url, UriKind.Absolute, out var u) || !Allowed(u, hosts)) return (null, "The update points to a download address that is not allowed.");
        if (m.Sha256 is not { Length: 64 } || !m.Sha256.All(Uri.IsHexDigit)) return (null, "The update has no valid checksum.");
        return (m with { Sha256 = m.Sha256.ToLowerInvariant(), Notes = m.Notes is { Length: > 4000 } n ? n[..4000] : m.Notes }, null);
    }

    public static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var f = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(f, ct)).ToLowerInvariant();
    }
}
