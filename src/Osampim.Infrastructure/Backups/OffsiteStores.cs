using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Osampim.Infrastructure.Backups;

/// <summary>Where encrypted backups go off the property: None, Folder (a NAS, USB disk or synced OneDrive/Google Drive folder) or S3 (any S3-compatible storage).</summary>
public sealed class OffsiteOptions
{
    public string Provider { get; set; } = "None";
    /// <summary>Folder: where to copy the files.</summary>
    public string? Path { get; set; }
    /// <summary>S3: https endpoint, e.g. https://s3.eu-central-003.backblazeb2.com, https://&lt;account&gt;.r2.cloudflarestorage.com, https://s3.af-south-1.amazonaws.com.</summary>
    public string? Endpoint { get; set; }
    public string Region { get; set; } = "us-east-1";
    public string? Bucket { get; set; }
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }
    /// <summary>Folder inside the bucket, e.g. the property's code, so several properties can share one bucket.</summary>
    public string Prefix { get; set; } = "osampim";
    public int KeepDays { get; set; } = 90;

    public bool Enabled => !string.Equals(Provider, "None", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(Provider);

    /// <summary>What is missing from the settings, or null.</summary>
    public string? Problem() => Provider.ToLowerInvariant() switch
    {
        "none" or "" => null,
        "folder" => string.IsNullOrWhiteSpace(Path) ? "Set Backups:Offsite:Path." : null,
        "s3" => string.IsNullOrWhiteSpace(Endpoint) || string.IsNullOrWhiteSpace(Bucket) || string.IsNullOrWhiteSpace(AccessKey) || string.IsNullOrWhiteSpace(SecretKey)
            ? "Set Backups:Offsite Endpoint, Bucket, AccessKey and SecretKey."
            : !Endpoint!.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !Endpoint.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase)
                ? "The storage endpoint must be an https address." : null,
        _ => $"Unknown off-site provider '{Provider}' (use None, Folder or S3)."
    };

    public string Describe() => Provider.ToLowerInvariant() switch
    {
        "folder" => $"folder {Path}",
        "s3" => $"{Bucket} at {(Uri.TryCreate(Endpoint, UriKind.Absolute, out var u) ? u.Host : Endpoint)}",
        _ => "none"
    };
}

public sealed record OffsiteObject(string Name, DateTimeOffset LastModified, long Size);

public interface IOffsiteStore
{
    Task PutAsync(string name, string localFile, CancellationToken ct);
    Task<IReadOnlyList<OffsiteObject>> ListAsync(CancellationToken ct);
    Task DeleteAsync(string name, CancellationToken ct);
}

public static class OffsiteStores
{
    public static IOffsiteStore Create(OffsiteOptions o, HttpClient http) => o.Provider.ToLowerInvariant() switch
    {
        "folder" => new FolderStore(o.Path!),
        "s3" => new S3Store(o, http),
        _ => throw new InvalidOperationException("No off-site store is set up.")
    };

    /// <summary>Old backups to delete: older than the keep period, but never the newest few (a stopped server must not wipe its last copies).</summary>
    public static IReadOnlyList<OffsiteObject> ToPrune(IEnumerable<OffsiteObject> all, DateTimeOffset now, int keepDays, int keepAtLeast = 3)
    {
        var ordered = all.Where(x => x.Name.EndsWith(BackupCrypto.Extension, StringComparison.Ordinal)).OrderByDescending(x => x.LastModified).ToList();
        return ordered.Skip(keepAtLeast).Where(x => now - x.LastModified > TimeSpan.FromDays(keepDays)).ToList();
    }
}

public sealed class FolderStore : IOffsiteStore
{
    private readonly string _path;
    public FolderStore(string path) { _path = path; }

    public async Task PutAsync(string name, string localFile, CancellationToken ct)
    {
        Directory.CreateDirectory(_path);
        var target = Path.Combine(_path, name);
        var partial = target + ".partial";
        await using (var src = File.OpenRead(localFile))
        await using (var dst = File.Create(partial))
            await src.CopyToAsync(dst, ct);
        File.Move(partial, target, overwrite: true);
    }

    public Task<IReadOnlyList<OffsiteObject>> ListAsync(CancellationToken ct)
    {
        if (!Directory.Exists(_path)) return Task.FromResult<IReadOnlyList<OffsiteObject>>(Array.Empty<OffsiteObject>());
        IReadOnlyList<OffsiteObject> list = new DirectoryInfo(_path).GetFiles("*" + BackupCrypto.Extension)
            .Select(f => new OffsiteObject(f.Name, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero), f.Length)).ToList();
        return Task.FromResult(list);
    }

    public Task DeleteAsync(string name, CancellationToken ct)
    {
        var f = Path.Combine(_path, Path.GetFileName(name));
        if (File.Exists(f)) File.Delete(f);
        return Task.CompletedTask;
    }
}

/// <summary>AWS Signature Version 4 for S3-compatible storage (AWS, Backblaze B2, Cloudflare R2, Wasabi, MinIO).</summary>
public static class S3Signer
{
    public const string EmptyHash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    public static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
    public static string Sha256Hex(byte[] data) => Hex(SHA256.HashData(data));
    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));

    /// <summary>RFC 3986 encoding as S3 expects (slashes kept in paths when <paramref name="keepSlash"/>).</summary>
    public static string Encode(string s, bool keepSlash)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(s))
        {
            var c = (char)b;
            if (c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.' or '~' || (keepSlash && c == '/')) sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2"));
        }
        return sb.ToString();
    }

    /// <summary>
    /// The Authorization header value. <paramref name="headers"/> are the headers to sign (lower-case names), including host, x-amz-date
    /// and x-amz-content-sha256; <paramref name="path"/> is the already-encoded path.
    /// </summary>
    public static string Authorization(string method, string path, IReadOnlyDictionary<string, string> query, IReadOnlyDictionary<string, string> headers, string payloadHash,
        DateTimeOffset now, string region, string accessKey, string secretKey, string service = "s3")
    {
        var amzDate = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var day = amzDate[..8];
        var canonicalQuery = string.Join("&", query.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{Encode(kv.Key, false)}={Encode(kv.Value, false)}"));
        var signed = headers.Keys.Select(k => k.ToLowerInvariant()).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var canonicalHeaders = string.Concat(signed.Select(k => $"{k}:{headers.First(h => h.Key.Equals(k, StringComparison.OrdinalIgnoreCase)).Value.Trim()}\n"));
        var signedHeaders = string.Join(";", signed);
        var canonical = $"{method}\n{path}\n{canonicalQuery}\n{canonicalHeaders}\n{signedHeaders}\n{payloadHash}";
        var scope = $"{day}/{region}/{service}/aws4_request";
        var toSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Sha256Hex(Encoding.UTF8.GetBytes(canonical))}";
        var key = Hmac(Hmac(Hmac(Hmac(Encoding.UTF8.GetBytes("AWS4" + secretKey), day), region), service), "aws4_request");
        return $"AWS4-HMAC-SHA256 Credential={accessKey}/{scope}, SignedHeaders={signedHeaders}, Signature={Hex(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(toSign)))}";
    }
}

public sealed class S3Store : IOffsiteStore
{
    private readonly OffsiteOptions _o;
    private readonly HttpClient _http;
    private readonly Uri _endpoint;

    public S3Store(OffsiteOptions o, HttpClient http) { _o = o; _http = http; _endpoint = new Uri(o.Endpoint!.TrimEnd('/') + "/"); }

    private string Prefix => string.IsNullOrWhiteSpace(_o.Prefix) ? "" : _o.Prefix.Trim('/') + "/";
    private string ObjectPath(string name) => "/" + S3Signer.Encode(_o.Bucket!, false) + "/" + S3Signer.Encode(Prefix + name, true);

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Dictionary<string, string> query, HttpContent? content, string payloadHash, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var host = _endpoint.IsDefaultPort ? _endpoint.Host : $"{_endpoint.Host}:{_endpoint.Port}";
        var headers = new Dictionary<string, string>
        {
            ["host"] = host, ["x-amz-content-sha256"] = payloadHash, ["x-amz-date"] = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)
        };
        var auth = S3Signer.Authorization(method.Method, path, query, headers, payloadHash, now, _o.Region, _o.AccessKey!, _o.SecretKey!);
        var qs = query.Count == 0 ? "" : "?" + string.Join("&", query.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{S3Signer.Encode(kv.Key, false)}={S3Signer.Encode(kv.Value, false)}"));
        var req = new HttpRequestMessage(method, new Uri($"{_endpoint.Scheme}://{host}{path}{qs}")) { Content = content };
        req.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        req.Headers.TryAddWithoutValidation("x-amz-date", headers["x-amz-date"]);
        req.Headers.TryAddWithoutValidation("Authorization", auth);
        var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode)
        {
            var body = await res.Content.ReadAsStringAsync(ct);
            var code = Between(body, "<Code>", "</Code>");
            var msg = Between(body, "<Message>", "</Message>");
            throw new InvalidOperationException($"Storage refused {method.Method} ({(int)res.StatusCode}{(code is null ? "" : " " + code)}){(msg is null ? "" : ": " + msg)}");
        }
        return res;
    }

    private static string? Between(string s, string a, string b)
    {
        var i = s.IndexOf(a, StringComparison.Ordinal);
        if (i < 0) return null;
        var j = s.IndexOf(b, i + a.Length, StringComparison.Ordinal);
        return j < 0 ? null : s[(i + a.Length)..j];
    }

    public async Task PutAsync(string name, string localFile, CancellationToken ct)
    {
        string hash;
        await using (var f = File.OpenRead(localFile)) hash = S3Signer.Hex(await SHA256.HashDataAsync(f, ct));
        await using var stream = File.OpenRead(localFile);
        var content = new StreamContent(stream);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Headers.ContentLength = stream.Length;
        using var _ = await SendAsync(HttpMethod.Put, ObjectPath(name), new(), content, hash, ct);
    }

    public async Task<IReadOnlyList<OffsiteObject>> ListAsync(CancellationToken ct)
    {
        var list = new List<OffsiteObject>();
        string? token = null;
        do
        {
            var q = new Dictionary<string, string> { ["list-type"] = "2", ["prefix"] = Prefix };
            if (token is not null) q["continuation-token"] = token;
            using var res = await SendAsync(HttpMethod.Get, "/" + S3Signer.Encode(_o.Bucket!, false), q, null, S3Signer.EmptyHash, ct);
            var (page, next) = ParseList(await res.Content.ReadAsStringAsync(ct), Prefix);
            list.AddRange(page);
            token = next;
        } while (token is not null && list.Count < 10_000);
        return list;
    }

    public static (IReadOnlyList<OffsiteObject> Items, string? Next) ParseList(string xml, string prefix)
    {
        var doc = XDocument.Parse(xml);
        XNamespace ns = doc.Root!.Name.Namespace;
        var items = doc.Root.Elements(ns + "Contents").Select(c => new OffsiteObject(
            ((string?)c.Element(ns + "Key") ?? "").StartsWith(prefix, StringComparison.Ordinal) ? ((string?)c.Element(ns + "Key") ?? "")[prefix.Length..] : (string?)c.Element(ns + "Key") ?? "",
            DateTimeOffset.Parse((string?)c.Element(ns + "LastModified") ?? "1970-01-01T00:00:00Z", CultureInfo.InvariantCulture),
            long.TryParse((string?)c.Element(ns + "Size"), out var size) ? size : 0)).ToList();
        var truncated = string.Equals((string?)doc.Root.Element(ns + "IsTruncated"), "true", StringComparison.OrdinalIgnoreCase);
        return (items, truncated ? (string?)doc.Root.Element(ns + "NextContinuationToken") : null);
    }

    public async Task DeleteAsync(string name, CancellationToken ct)
    {
        using var _ = await SendAsync(HttpMethod.Delete, ObjectPath(name), new(), null, S3Signer.EmptyHash, ct);
    }
}
