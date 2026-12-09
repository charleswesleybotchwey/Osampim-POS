using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Osampim.Modules.Devices.Services;

/// <summary>A punch line from a clock: the person's clock number, the clock's local time, the in/out state key pressed and how they were verified.</summary>
public sealed record ZkPunch(int Pin, DateTime LocalTime, int State, int Verify);

/// <summary>
/// Sprint 5.3 — the ZKTeco push protocol (ADMS, "iclock"), as spoken by ZKTeco and compatible fingerprint/face clocks:
/// the clock asks for its options (GET /iclock/cdata), posts punch lines (POST /iclock/cdata?table=ATTLOG), collects commands (GET /iclock/getrequest)
/// and reports how they went (POST /iclock/devicecmd). Pure functions only; the endpoints do the storage.
/// </summary>
public static class ZkMath
{
    private static readonly Regex SerialRx = new(@"^[A-Za-z0-9\-]{4,32}$", RegexOptions.Compiled);

    public static bool ValidSerial(string? sn) => sn is not null && SerialRx.IsMatch(sn);

    /// <summary>The answer to a clock's first call: where its logs stand and how to send them (straight away, as they happen).</summary>
    public static string Options(string serial, string? attStamp, string? operStamp, double tzHours) =>
        string.Join("\n",
            $"GET OPTION FROM: {serial}",
            $"ATTLOGStamp={(string.IsNullOrEmpty(attStamp) ? "None" : attStamp)}",
            $"OPERLOGStamp={(string.IsNullOrEmpty(operStamp) ? "None" : operStamp)}",
            "ATTPHOTOStamp=None",
            "ErrorDelay=30",
            "Delay=10",
            "TransTimes=00:00;14:05",
            "TransInterval=1",
            "TransFlag=TransData AttLog\tOpLog",
            $"TimeZone={tzHours.ToString("0.##", CultureInfo.InvariantCulture)}",
            "Realtime=1",
            "Encrypt=None") + "\n";

    /// <summary>
    /// Reads ATTLOG lines: <c>PIN \t yyyy-MM-dd HH:mm:ss \t state \t verify \t workcode …</c> (some firmware uses spaces). Lines that cannot be read are counted as bad.
    /// Clock numbers are whole numbers on ZKTeco clocks; anything else is bad.
    /// </summary>
    public static (IReadOnlyList<ZkPunch> Punches, int Bad) ParseAttLog(string body)
    {
        var list = new List<ZkPunch>();
        var bad = 0;
        foreach (var raw in body.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var parts = line.Contains('\t') ? line.Split('\t').Select(p => p.Trim()).ToArray() : Regex.Split(line, @"\s+");
            // "1  2026-12-17 08:01:22  0  1" split on spaces gives the date and the time apart.
            if (!line.Contains('\t') && parts.Length >= 3) parts = new[] { parts[0], parts[1] + " " + parts[2] }.Concat(parts.Skip(3)).ToArray();
            if (parts.Length < 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var pin) || pin <= 0
                || !DateTime.TryParseExact(parts[1], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) { bad++; continue; }
            var state = parts.Length > 2 && int.TryParse(parts[2], out var s) ? s : 0;
            var verify = parts.Length > 3 && int.TryParse(parts[3], out var v) ? v : 0;
            list.Add(new ZkPunch(pin, at, state, verify));
        }
        return (list, bad);
    }

    /// <summary>Counts the non-empty lines of another log the clock sends (operations, photos) — taken and ignored.</summary>
    public static int CountLines(string body) => body.Replace("\r", "").Split('\n').Count(l => l.Trim().Length > 0);

    /// <summary>A name as the clock can show it: no tabs or line breaks, at most 24 characters.</summary>
    public static string ClockName(string name)
    {
        var clean = new string(name.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        clean = Regex.Replace(clean, @"\s+", " ");
        return clean.Length > 24 ? clean[..24].TrimEnd() : clean;
    }

    public static string AddUser(int pin, string name) => $"DATA UPDATE USERINFO PIN={pin}\tName={ClockName(name)}\tPri=0";
    public static string RemoveUser(int pin) => $"DATA DELETE USERINFO PIN={pin}";

    /// <summary>Commands for the clock to collect: <c>C:seq:command</c> per line, or OK when there are none.</summary>
    public static string Commands(IEnumerable<(int Seq, string Command)> commands)
    {
        var sb = new StringBuilder();
        foreach (var (seq, cmd) in commands) sb.Append("C:").Append(seq).Append(':').Append(cmd).Append('\n');
        return sb.Length == 0 ? "OK" : sb.ToString();
    }

    /// <summary>Reads a clock's report on commands: lines like <c>ID=12&amp;Return=0&amp;CMD=DATA</c>. Return 0 or more means done.</summary>
    public static IReadOnlyList<(int Seq, int Return)> ParseResults(string body)
    {
        var list = new List<(int, int)>();
        foreach (var raw in body.Replace("\r", "").Split('\n'))
        {
            var pairs = raw.Trim().Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                .GroupBy(p => p[0].Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First()[1].Trim(), StringComparer.OrdinalIgnoreCase);
            if (pairs.TryGetValue("ID", out var id) && int.TryParse(id, out var seq) && pairs.TryGetValue("Return", out var r) && int.TryParse(r, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var ret))
                list.Add((seq, ret));
        }
        return list;
    }

    /// <summary>
    /// The clock number for a staff member: the digits of their staff number when free (EMP0012 → 12, easy to type on a clock), otherwise the next free number.
    /// </summary>
    public static int PickPin(string employeeNumber, ISet<int> taken)
    {
        var digits = new string(employeeNumber.Where(char.IsDigit).ToArray()).TrimStart('0');
        if (digits.Length is > 0 and <= 8 && int.TryParse(digits, out var n) && n > 0 && !taken.Contains(n)) return n;
        var next = 1;
        while (taken.Contains(next)) next++;
        return next;
    }

    /// <summary>A clock is offline when it has not called in for this long (they call every few seconds when idle).</summary>
    public static readonly TimeSpan OfflineAfter = TimeSpan.FromMinutes(30);

    public static bool IsOnline(DateTimeOffset? lastSeen, DateTimeOffset now) => lastSeen is { } s && now - s < OfflineAfter;

    /// <summary>Whether to tell managers a clock went offline: offline, and not already told since it was last seen.</summary>
    public static bool ShouldAlert(DateTimeOffset? lastSeen, DateTimeOffset? alertedAt, DateTimeOffset now) =>
        lastSeen is { } s && now - s >= OfflineAfter && (alertedAt is null || alertedAt < s);
}

/// <summary>Sprint 5.3 — room key rules.</summary>
public static class KeyMath
{
    public const int MaxActivePerStay = 8;

    /// <summary>A key works until the usual check-out time on the departure day (local time).</summary>
    public static DateTime ValidUntilLocal(DateOnly departure, TimeOnly checkOut) => departure.ToDateTime(checkOut);

    /// <summary>A key needs cutting again when the stay now runs past what it was cut for (the guest extended).</summary>
    public static bool NeedsRecut(DateTimeOffset validUntil, DateTimeOffset stayEnds) => validUntil < stayEnds;

    /// <summary>How the desktop app's encoder bridge wants times: local, to the minute.</summary>
    public static string EncoderTime(DateTime local) => local.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

    /// <summary>A name the lock encoder can take: letters, digits, spaces and . ' - only, at most 24 characters.</summary>
    public static string EncoderGuest(string name)
    {
        // Accents are dropped rather than the letters (Adébáyọ̀ → Adebayo): lock encoders take plain ASCII.
        var plain = new string(name.Normalize(System.Text.NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        var clean = new string(plain.Where(c => char.IsLetterOrDigit(c) && c < 128 || c is ' ' or '.' or '\'' or '-').ToArray());
        clean = Regex.Replace(clean, @"\s+", " ").Trim();
        return clean.Length > 24 ? clean[..24].TrimEnd() : clean;
    }

    public static string? CleanCard(string? card)
    {
        var c = card?.Trim();
        if (string.IsNullOrEmpty(c)) return null;
        return c.Length > 64 ? c[..64] : c;
    }
}
