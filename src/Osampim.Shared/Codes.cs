using System.Globalization;
using System.Text;

namespace Osampim.Shared;

/// <summary>
/// Codes the system makes up so nobody has to type them: a short readable code from a name ("Deluxe King Suite" → DELUKS),
/// made unique with a number when it is taken (DELUKS2), and the next free number in a run (rooms, account numbers).
/// </summary>
public static class Codes
{
    /// <summary>One word: its first letters. Several words: the start of the first and the initials of the rest. Letters and digits only.</summary>
    public static string FromName(string? name, int max = 8)
    {
        var words = new List<string>();
        var sb = new StringBuilder();
        foreach (var ch in (name ?? "").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;   // é → e
            if (ch < 128 && char.IsLetterOrDigit(ch)) sb.Append(char.ToUpperInvariant(ch));
            else if (sb.Length > 0) { words.Add(sb.ToString()); sb.Clear(); }
        }
        if (sb.Length > 0) words.Add(sb.ToString());
        if (words.Count == 0) return "ITEM";
        var code = words.Count == 1 ? words[0] : words[0][..Math.Min(4, words[0].Length)] + string.Concat(words.Skip(1).Select(w => char.IsDigit(w[0]) ? w : w[..1]));
        return code.Length > max ? code[..max] : code;
    }

    /// <summary>The typed code when there is one (trimmed, upper case); otherwise a code made from the name that <paramref name="taken"/> does not know yet.</summary>
    public static async Task<string> PickAsync(string? typed, string? name, Func<string, Task<bool>> taken, int max = 10)
    {
        var mine = (typed ?? "").Trim().ToUpperInvariant();
        if (mine.Length > 0) return mine;
        var stem = FromName(name, max - 2);
        if (!await taken(stem)) return stem;
        for (var n = 2; n < 10_000; n++)
        {
            var tail = n.ToString(CultureInfo.InvariantCulture);
            var code = stem[..Math.Min(stem.Length, max - tail.Length)] + tail;
            if (!await taken(code)) return code;
        }
        throw new InvalidOperationException("No free code could be made.");
    }

    /// <summary>The first number from <paramref name="start"/> up that is not in <paramref name="used"/>, as text with at least <paramref name="digits"/> digits.</summary>
    public static string NextNumber(IEnumerable<string> used, int start, int digits = 1, string prefix = "")
    {
        var set = new HashSet<string>(used.Select(u => u.Trim()), StringComparer.OrdinalIgnoreCase);
        for (var n = start; ; n++)
        {
            var s = prefix + n.ToString(new string('0', Math.Max(1, digits)), CultureInfo.InvariantCulture);
            if (!set.Contains(s)) return s;
        }
    }

    /// <summary>Room numbers follow the floor: 101, 102… on the first floor, 201… on the second, G01… on the ground floor.</summary>
    public static string NextRoom(IEnumerable<string> used, int floor) =>
        floor <= 0 ? NextNumber(used, 1, 2, "G") : NextNumber(used, floor * 100 + 1);
}
