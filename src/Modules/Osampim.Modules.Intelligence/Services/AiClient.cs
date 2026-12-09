using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace Osampim.Modules.Intelligence.Services;

/// <summary>Reads the text a computer-made PDF carries (not photos or scans: those need the AI service). Handles plain and Flate-compressed content streams.</summary>
public static class PdfText
{
    public static string Extract(byte[] pdf)
    {
        var latin = Encoding.Latin1.GetString(pdf);
        if (!latin.StartsWith("%PDF", StringComparison.Ordinal)) return "";
        var sb = new StringBuilder();
        var at = 0;
        while (true)
        {
            var s = latin.IndexOf("stream", at, StringComparison.Ordinal);
            if (s < 0) break;
            var dictStart = latin.LastIndexOf("<<", s, StringComparison.Ordinal);
            var dict = dictStart >= 0 && s - dictStart < 2000 ? latin[dictStart..s] : "";
            var start = s + 6;
            if (start < latin.Length && latin[start] == '\r') start++;
            if (start < latin.Length && latin[start] == '\n') start++;
            var end = latin.IndexOf("endstream", start, StringComparison.Ordinal);
            if (end < 0) break;
            at = end + 9;
            if (dict.Contains("/Image") || dict.Contains("/XObject") || dict.Contains("/FontFile") || dict.Contains("/Length1")) continue;
            var data = pdf.AsSpan(start, Math.Max(0, end - start)).ToArray();
            string content;
            if (dict.Contains("/FlateDecode"))
            {
                try
                {
                    using var z = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
                    using var o = new MemoryStream();
                    z.CopyTo(o);
                    content = Encoding.Latin1.GetString(o.ToArray());
                }
                catch (InvalidDataException) { continue; }
            }
            else if (dict.Contains("/Filter")) continue;
            else content = Encoding.Latin1.GetString(data);
            if (!content.Contains("BT")) continue;
            ReadContent(content, sb);
        }
        return sb.ToString().Trim();
    }

    private static void ReadContent(string c, StringBuilder sb)
    {
        var line = new StringBuilder();
        void Flush() { if (line.Length > 0) { sb.AppendLine(line.ToString().Trim()); line.Clear(); } }
        var i = 0;
        var pending = new List<string>();
        while (i < c.Length)
        {
            var ch = c[i];
            if (ch == '(') { pending.Add(ReadString(c, ref i)); continue; }
            if (ch == '[')
            {
                var close = c.IndexOf(']', i);
                if (close < 0) break;
                var arr = c[(i + 1)..close];
                var parts = new StringBuilder();
                var j = 0;
                while (j < arr.Length)
                {
                    if (arr[j] == '(') { parts.Append(ReadString(arr, ref j)); continue; }
                    var m = Regex.Match(arr[j..], @"^-?\d+(\.\d+)?");
                    if (m.Success) { if (double.TryParse(m.Value, System.Globalization.CultureInfo.InvariantCulture, out var k) && k < -200) parts.Append(' '); j += m.Length; continue; }
                    j++;
                }
                pending.Add(parts.ToString());
                i = close + 1;
                continue;
            }
            if (char.IsLetter(ch) || ch == '\'' || ch == '"' || ch == '*')
            {
                var m = Regex.Match(c[i..Math.Min(c.Length, i + 3)], @"^(Tj|TJ|Td|TD|T\*|ET|'|"")");
                if (m.Success)
                {
                    var op = m.Value;
                    if (op is "Tj" or "TJ") { line.Append(string.Join("", pending)).Append(' '); pending.Clear(); }
                    else if (op is "'" or "\"") { Flush(); line.Append(string.Join("", pending)).Append(' '); pending.Clear(); }
                    else if (op is "Td" or "TD")
                    {
                        // A move with a vertical change starts a new line; a sideways move is a column gap.
                        var before = c[Math.Max(0, i - 40)..i];
                        var nums = Regex.Matches(before, @"-?\d+(\.\d+)?").Select(x => x.Value).TakeLast(2).ToList();
                        if (nums.Count == 2 && double.TryParse(nums[1], System.Globalization.CultureInfo.InvariantCulture, out var dy) && Math.Abs(dy) > 0.01) Flush();
                        else line.Append(' ');
                    }
                    else Flush();
                    i += op.Length;
                    continue;
                }
            }
            i++;
        }
        Flush();
    }

    private static string ReadString(string c, ref int i)
    {
        var sb = new StringBuilder();
        var depth = 0;
        i++;
        while (i < c.Length)
        {
            var ch = c[i];
            if (ch == '\\' && i + 1 < c.Length)
            {
                var n = c[i + 1];
                if (n >= '0' && n <= '7')
                {
                    var len = 1;
                    while (len < 3 && i + 1 + len < c.Length && c[i + 1 + len] >= '0' && c[i + 1 + len] <= '7') len++;
                    sb.Append((char)Convert.ToInt32(c.Substring(i + 1, len), 8));
                    i += 1 + len;
                    continue;
                }
                sb.Append(n switch { 'n' => '\n', 'r' => ' ', 't' => ' ', 'b' => ' ', 'f' => ' ', _ => n });
                i += 2;
                continue;
            }
            if (ch == '(') depth++;
            if (ch == ')') { if (depth == 0) { i++; break; } depth--; }
            sb.Append(ch);
            i++;
        }
        return sb.ToString();
    }
}

/// <summary>Encrypts the AI service key at rest (AES-GCM, key derived from the server's own secret Jwt:Key). Changing Jwt:Key means entering the AI key again.</summary>
public sealed class SecretBox
{
    private readonly byte[] _key;
    public SecretBox(IConfiguration config)
    {
        var secret = config["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key is not set.");
        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(secret), 32, Encoding.UTF8.GetBytes("osampim-intelligence"), Encoding.UTF8.GetBytes("ai-key"));
    }
    public SecretBox(byte[] key) { _key = key; }

    public string Seal(string plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var data = Encoding.UTF8.GetBytes(plain);
        var cipher = new byte[data.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(_key, 16)) aes.Encrypt(nonce, data, cipher, tag);
        return Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
    }

    public string? Open(string? sealedText)
    {
        if (string.IsNullOrEmpty(sealedText)) return null;
        try
        {
            var all = Convert.FromBase64String(sealedText);
            var plain = new byte[all.Length - 28];
            using var aes = new AesGcm(_key, 16);
            aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception e) when (e is CryptographicException or FormatException or ArgumentException) { return null; }
    }
}

public sealed record AiAttachment(byte[] Bytes, string ContentType);
public sealed record AiRequest(string System, string Prompt, AiAttachment? Attachment = null, int MaxTokens = 1200);
public sealed record AiAnswer(bool Ok, string Text, string? Error);
public sealed record AiConfig(string Provider, string ApiKey, string? Model, string? BaseUrl);

/// <summary>
/// The optional AI service: Anthropic (Claude) or OpenAI (or an OpenAI-compatible service). Sent only what the request contains
/// (figures, or the invoice being read), never stored by us beyond the answer. Failures come back as a message; callers fall back to the built-in answer.
/// </summary>
public sealed class AiClient
{
    public const string DefaultAnthropicModel = "claude-sonnet-5-5";
    public const string DefaultOpenAiModel = "gpt-4.1-mini";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };
    private readonly bool _allowLocal;
    public AiClient(IConfiguration config) { _allowLocal = config.GetValue("Intelligence:AllowLocalAi", false); }

    /// <summary>Null when the address may be used: https, or http to this machine only for testing.</summary>
    public static string? CheckBaseUrl(string? url, bool allowLocal)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.UserInfo.Length > 0) return "Enter the service's full address, starting with https://.";
        if (u.Scheme == Uri.UriSchemeHttps) return null;
        return allowLocal && u.Scheme == Uri.UriSchemeHttp && (u.IsLoopback || u.Host == "localhost") ? null : "The AI service must be reached over https.";
    }

    public async Task<AiAnswer> AskAsync(AiConfig cfg, AiRequest r, CancellationToken ct)
    {
        if (CheckBaseUrl(cfg.BaseUrl, _allowLocal) is { } bad) return new(false, "", bad);
        try
        {
            return cfg.Provider switch
            {
                "Anthropic" => await AnthropicAsync(cfg, r, ct),
                "OpenAI" => await OpenAiAsync(cfg, r, ct),
                _ => new(false, "", "No AI service is set up."),
            };
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            if (e is TaskCanceledException && ct.IsCancellationRequested) throw;
            return new(false, "", e is TaskCanceledException ? "The AI service did not answer in time." : "The AI service could not be reached: " + e.Message);
        }
    }

    private static async Task<AiAnswer> AnthropicAsync(AiConfig cfg, AiRequest r, CancellationToken ct)
    {
        var content = new JsonArray();
        if (r.Attachment is { } a)
            content.Add(a.ContentType == "application/pdf"
                ? new JsonObject { ["type"] = "document", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "application/pdf", ["data"] = Convert.ToBase64String(a.Bytes) } }
                : new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = a.ContentType, ["data"] = Convert.ToBase64String(a.Bytes) } });
        content.Add(new JsonObject { ["type"] = "text", ["text"] = r.Prompt });
        var body = new JsonObject
        {
            ["model"] = string.IsNullOrWhiteSpace(cfg.Model) ? DefaultAnthropicModel : cfg.Model, ["max_tokens"] = r.MaxTokens, ["system"] = r.System,
            ["messages"] = new JsonArray { new JsonObject { ["role"] = "user", ["content"] = content } }
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, (string.IsNullOrWhiteSpace(cfg.BaseUrl) ? "https://api.anthropic.com" : cfg.BaseUrl.TrimEnd('/')) + "/v1/messages")
        { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        req.Headers.Add("x-api-key", cfg.ApiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        using var res = await Http.SendAsync(req, ct);
        var json = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) return new(false, "", Explain((int)res.StatusCode, json));
        var text = string.Concat((JsonNode.Parse(json)?["content"]?.AsArray() ?? new JsonArray()).Where(x => x?["type"]?.GetValue<string>() == "text").Select(x => x!["text"]!.GetValue<string>()));
        return string.IsNullOrWhiteSpace(text) ? new(false, "", "The AI service gave an empty answer.") : new(true, text.Trim(), null);
    }

    private static async Task<AiAnswer> OpenAiAsync(AiConfig cfg, AiRequest r, CancellationToken ct)
    {
        var user = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = r.Prompt } };
        if (r.Attachment is { } a)
            user.Add(a.ContentType == "application/pdf"
                ? new JsonObject { ["type"] = "file", ["file"] = new JsonObject { ["filename"] = "invoice.pdf", ["file_data"] = $"data:application/pdf;base64,{Convert.ToBase64String(a.Bytes)}" } }
                : new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = $"data:{a.ContentType};base64,{Convert.ToBase64String(a.Bytes)}" } });
        var body = new JsonObject
        {
            ["model"] = string.IsNullOrWhiteSpace(cfg.Model) ? DefaultOpenAiModel : cfg.Model, ["max_tokens"] = r.MaxTokens,
            ["messages"] = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = r.System }, new JsonObject { ["role"] = "user", ["content"] = user } }
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, (string.IsNullOrWhiteSpace(cfg.BaseUrl) ? "https://api.openai.com" : cfg.BaseUrl.TrimEnd('/')) + "/v1/chat/completions")
        { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
        using var res = await Http.SendAsync(req, ct);
        var json = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) return new(false, "", Explain((int)res.StatusCode, json));
        var text = JsonNode.Parse(json)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
        return string.IsNullOrWhiteSpace(text) ? new(false, "", "The AI service gave an empty answer.") : new(true, text.Trim(), null);
    }

    private static string Explain(int status, string body) => status switch
    {
        401 or 403 => "The AI service refused the key. Check it under Settings → AI.",
        404 => "The AI service does not know that model. Check the model name under Settings → AI.",
        429 => "The AI service is busy or the account's limit is reached. Try again later.",
        _ => $"The AI service answered {status}.",
    };

    /// <summary>The first JSON object in a reply (services sometimes wrap it in ```json fences).</summary>
    public static JsonObject? JsonIn(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try { return JsonNode.Parse(text[start..(end + 1)]) as JsonObject; } catch (JsonException) { return null; }
    }
}
