using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Osampim.Infrastructure.Backups;

/// <summary>
/// Sprint 4.5 — encryption of backups before they leave the property. AES-256-GCM in 1 MiB chunks with a key derived from a passphrase
/// (PBKDF2-SHA256), so any change, reordering or cut-off is detected and a wrong passphrase is refused rather than producing garbage.
/// Layout: "OSPBK" 0x01 | iterations (int32 BE) | salt (16) | nonce prefix (4) | chunks, each: final flag (1) | length (int32 BE) | ciphertext | tag (16).
/// Every chunk authenticates the header, its index and its final flag.
/// </summary>
public static class BackupCrypto
{
    public const string Extension = ".osenc";
    private static readonly byte[] Magic = { (byte)'O', (byte)'S', (byte)'P', (byte)'B', (byte)'K', 1 };
    private const int HeaderLength = 6 + 4 + 16 + 4;
    public const int ChunkSize = 1 << 20;
    public const int DefaultIterations = 210_000;

    private static byte[] Key(string passphrase, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, iterations, HashAlgorithmName.SHA256, 32);

    private static byte[] Aad(byte[] header, long index, bool final)
    {
        var aad = new byte[header.Length + 9];
        header.CopyTo(aad, 0);
        BinaryPrimitives.WriteInt64BigEndian(aad.AsSpan(header.Length), index);
        aad[^1] = final ? (byte)1 : (byte)0;
        return aad;
    }

    private static byte[] Nonce(byte[] prefix, long index)
    {
        var n = new byte[12];
        prefix.CopyTo(n, 0);
        BinaryPrimitives.WriteInt64BigEndian(n.AsSpan(4), index);
        return n;
    }

    /// <summary>Why a passphrase is not good enough to protect off-site backups, or null.</summary>
    public static string? CheckPassphrase(string? passphrase) =>
        string.IsNullOrWhiteSpace(passphrase) ? "Set Backups:EncryptionPassphrase; backups are never sent off-site unencrypted."
        : passphrase.Length < 16 ? "The backup passphrase must be at least 16 characters." : null;

    public static async Task EncryptAsync(Stream input, Stream output, string passphrase, CancellationToken ct, int iterations = DefaultIterations)
    {
        var header = new byte[HeaderLength];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(6), iterations);
        var salt = RandomNumberGenerator.GetBytes(16);
        var prefix = RandomNumberGenerator.GetBytes(4);
        salt.CopyTo(header, 10); prefix.CopyTo(header, 26);
        await output.WriteAsync(header, ct);
        using var gcm = new AesGcm(Key(passphrase, salt, iterations), 16);

        var current = new byte[ChunkSize];
        var next = new byte[ChunkSize];
        var currentLength = await FillAsync(input, current, ct);
        long index = 0;
        while (true)
        {
            var nextLength = currentLength == ChunkSize ? await FillAsync(input, next, ct) : 0;
            var final = nextLength == 0;
            var cipher = new byte[currentLength];
            var tag = new byte[16];
            gcm.Encrypt(Nonce(prefix, index), current.AsSpan(0, currentLength), cipher, tag, Aad(header, index, final));
            var head = new byte[5];
            head[0] = final ? (byte)1 : (byte)0;
            BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(1), currentLength);
            await output.WriteAsync(head, ct);
            await output.WriteAsync(cipher, ct);
            await output.WriteAsync(tag, ct);
            if (final) break;
            (current, next) = (next, current);
            currentLength = nextLength;
            index++;
        }
        await output.FlushAsync(ct);
    }

    public static async Task DecryptAsync(Stream input, Stream output, string passphrase, CancellationToken ct)
    {
        var header = new byte[HeaderLength];
        if (await FillAsync(input, header, ct) != HeaderLength || !header.AsSpan(0, 6).SequenceEqual(Magic))
            throw new InvalidDataException("This is not an Osampim encrypted backup.");
        var iterations = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(6));
        if (iterations is < 10_000 or > 10_000_000) throw new InvalidDataException("The backup header is damaged.");
        using var gcm = new AesGcm(Key(passphrase, header[10..26], iterations), 16);
        var prefix = header[26..30];
        long index = 0;
        var head = new byte[5];
        while (true)
        {
            if (await FillAsync(input, head, ct) != 5) throw new InvalidDataException("The backup is cut short (it was not copied completely).");
            var final = head[0] switch { 0 => false, 1 => true, _ => throw new InvalidDataException("The backup is damaged.") };
            var length = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(1));
            if (length < 0 || length > ChunkSize) throw new InvalidDataException("The backup is damaged.");
            var cipher = new byte[length];
            var tag = new byte[16];
            if (await FillAsync(input, cipher, ct) != length || await FillAsync(input, tag, ct) != 16)
                throw new InvalidDataException("The backup is cut short (it was not copied completely).");
            var plain = new byte[length];
            try { gcm.Decrypt(Nonce(prefix, index), cipher, tag, plain, Aad(header, index, final)); }
            catch (CryptographicException)
            {
                throw new InvalidDataException(index == 0 ? "Wrong passphrase, or the backup is damaged." : "The backup is damaged or was changed.");
            }
            await output.WriteAsync(plain, ct);
            if (final) break;
            index++;
        }
        if (input.ReadByte() != -1) throw new InvalidDataException("The backup has data after its end; it was changed.");
        await output.FlushAsync(ct);
    }

    private static async Task<int> FillAsync(Stream s, byte[] buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await s.ReadAsync(buffer.AsMemory(total), ct);
            if (n == 0) break;
            total += n;
        }
        return total;
    }

    /// <summary>Command line: <c>Osampim.Api decrypt-backup &lt;in.osenc&gt; &lt;out.dump&gt;</c> (passphrase from Backups__EncryptionPassphrase or typed in).</summary>
    public static async Task<int> DecryptFileAsync(string inPath, string outPath, string passphrase)
    {
        try
        {
            await using (var input = File.OpenRead(inPath))
            await using (var output = File.Create(outPath))
                await DecryptAsync(input, output, passphrase, CancellationToken.None);
            Console.WriteLine($"Decrypted to {outPath}. Restore it with pg_restore.");
            return 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            try { File.Delete(outPath); } catch { }
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
