using System.Text.Json;

namespace Osampim.Shared;

/// <summary>What Tailscale on the server PC reports: used by Settings → System to show whether private remote access is on.</summary>
public sealed record TailscaleState(bool Installed, bool SignedIn, bool On, string? Address, string? Network);

public static class RemoteAccess
{
    /// <summary>
    /// Reads the output of <c>tailscale status --json</c> and <c>tailscale serve status --json</c>. Either may be missing or unreadable
    /// (not installed, not allowed, an older version): the answer then says less rather than guessing.
    /// </summary>
    public static TailscaleState Parse(bool installed, string? statusJson, string? serveJson, int port)
    {
        if (!installed) return new(false, false, false, null, null);
        string? name = null, network = null; var running = false;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(statusJson) ? "{}" : statusJson);
            var root = doc.RootElement;
            running = root.TryGetProperty("BackendState", out var b) && b.ValueKind == JsonValueKind.String && b.GetString() == "Running";
            if (root.TryGetProperty("Self", out var self) && self.ValueKind == JsonValueKind.Object
                && self.TryGetProperty("DNSName", out var dns) && dns.ValueKind == JsonValueKind.String)
                name = dns.GetString()?.TrimEnd('.');
            if (root.TryGetProperty("CurrentTailnet", out var net) && net.ValueKind == JsonValueKind.Object
                && net.TryGetProperty("Name", out var nn) && nn.ValueKind == JsonValueKind.String)
                network = nn.GetString();
        }
        catch (JsonException) { }
        if (string.IsNullOrWhiteSpace(name)) name = null;
        var on = running && name is not null && Proxies(serveJson, port);
        return new(true, running, on, running && name is not null ? $"https://{name}" : null, running ? network : null);
    }

    /// <summary>True when the serve settings pass web traffic on to this server's port.</summary>
    public static bool Proxies(string? serveJson, int port)
    {
        if (string.IsNullOrWhiteSpace(serveJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(serveJson);
            return Find(doc.RootElement, port, 0);
        }
        catch (JsonException) { return false; }
    }

    private static bool Find(JsonElement e, int port, int depth)
    {
        if (depth > 8) return false;
        if (e.ValueKind == JsonValueKind.Object)
            foreach (var p in e.EnumerateObject())
            {
                if (p.Name == "Proxy" && p.Value.ValueKind == JsonValueKind.String && Uri.TryCreate(p.Value.GetString(), UriKind.Absolute, out var u)
                    && u.Port == port && (u.IsLoopback || u.Host == "localhost")) return true;
                if (Find(p.Value, port, depth + 1)) return true;
            }
        else if (e.ValueKind == JsonValueKind.Array)
            foreach (var x in e.EnumerateArray()) if (Find(x, port, depth + 1)) return true;
        return false;
    }
}
