using System.Text.Json;
using System.Text.RegularExpressions;
using Osampim.Modules.Organisation.Contracts;

namespace Osampim.Modules.Organisation.Services;

/// <summary>Sprint 5.3 — checks a till's hardware settings and stores them.</summary>
public static class TerminalHardwareRules
{
    public static readonly int[] Bauds = { 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200 };
    public static readonly string[] ScaleProtocols = { "continuous", "request-w", "request-enq" };
    public static readonly string[] LabelLanguages = { "zpl", "tspl" };
    private static readonly Regex Port = new(@"^[A-Za-z0-9/_.\-]{1,64}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string? Check(TerminalHardware? h)
    {
        if (h is null) return null;
        if (h.LabelPrinter is { Length: > 128 }) return "The label printer is at most 128 characters.";
        if (!string.IsNullOrWhiteSpace(h.LabelPrinter) && !LabelLanguages.Contains(h.LabelLanguage)) return "Choose the label printer's language: ZPL or TSPL.";
        if (h.LabelWidthMm is { } w && w is < 20 or > 120) return "Label width is from 20 to 120 mm.";
        if (h.LabelHeightMm is { } ht && ht is < 10 or > 200) return "Label height is from 10 to 200 mm.";
        if (!string.IsNullOrWhiteSpace(h.ScalePort))
        {
            if (!Port.IsMatch(h.ScalePort.Trim())) return "The scale's port looks wrong (for example COM3 or /dev/ttyUSB0).";
            if (h.ScaleBaud is not { } sb || !Bauds.Contains(sb)) return "Choose the scale's speed (baud).";
            if (!ScaleProtocols.Contains(h.ScaleProtocol)) return "Choose how the scale sends its weight.";
        }
        if (!string.IsNullOrWhiteSpace(h.PolePort))
        {
            if (!Port.IsMatch(h.PolePort.Trim())) return "The pole display's port looks wrong (for example COM4).";
            if (h.PoleBaud is not { } pb || !Bauds.Contains(pb)) return "Choose the pole display's speed (baud).";
        }
        return null;
    }

    public static string? Store(TerminalHardware? h)
    {
        if (h is null) return null;
        var clean = h with
        {
            LabelPrinter = string.IsNullOrWhiteSpace(h.LabelPrinter) ? null : h.LabelPrinter.Trim(),
            LabelLanguage = string.IsNullOrWhiteSpace(h.LabelPrinter) ? null : h.LabelLanguage,
            ScalePort = string.IsNullOrWhiteSpace(h.ScalePort) ? null : h.ScalePort.Trim(),
            ScaleBaud = string.IsNullOrWhiteSpace(h.ScalePort) ? null : h.ScaleBaud,
            ScaleProtocol = string.IsNullOrWhiteSpace(h.ScalePort) ? null : h.ScaleProtocol,
            PolePort = string.IsNullOrWhiteSpace(h.PolePort) ? null : h.PolePort.Trim(),
            PoleBaud = string.IsNullOrWhiteSpace(h.PolePort) ? null : h.PoleBaud,
        };
        return JsonSerializer.Serialize(clean, Json);
    }

    public static TerminalHardware? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<TerminalHardware>(json, Json); }
        catch (JsonException) { return null; }
    }
}
