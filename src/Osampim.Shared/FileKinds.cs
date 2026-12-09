namespace Osampim.Shared;

/// <summary>
/// What an uploaded file really is, read from its first bytes rather than taken from the browser's say-so.
/// Anything that could run in a browser (HTML, SVG, script) is never stored under a type that would let it run.
/// </summary>
public static class FileKinds
{
    /// <summary>JPEG, PNG, GIF or WebP; otherwise null.</summary>
    public static string? Image(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A) return "image/png";
        if (b.Length >= 6 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x38) return "image/gif";
        if (b.Length >= 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return "image/webp";
        return null;
    }

    /// <summary>A picture's type, PDF, or a plain download for anything else (Word, Excel and the like still open after saving).</summary>
    public static string Document(ReadOnlySpan<byte> b)
    {
        if (Image(b) is { } image) return image;
        if (b.Length >= 5 && b[0] == 0x25 && b[1] == 0x50 && b[2] == 0x44 && b[3] == 0x46 && b[4] == 0x2D) return "application/pdf";
        return "application/octet-stream";
    }
}
