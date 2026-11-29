using System.Security.Cryptography;

namespace G19Control.Core.ProfileContainer;

/// <summary>
/// Canonical RFC 4122 byte order. <see cref="Guid.ToByteArray"/> uses a mixed-endian layout and
/// must never be written directly into a container.
/// </summary>
public static class UuidUtil
{
    public static byte[] ParseCanonical(string canonical)
    {
        if (!Guid.TryParseExact(canonical, "D", out var guid))
            throw new FormatException("Not a canonical UUID: " + canonical);

        return ToBytes(guid);
    }

    public static bool TryParseCanonical(string? canonical, out byte[] bytes, out string? error)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(canonical) || !Guid.TryParseExact(canonical, "D", out var guid))
        {
            error = "Expected a canonical UUID string";
            return false;
        }

        bytes = ToBytes(guid);
        error = null;
        return true;
    }

    public static string ToCanonical(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 16)
            throw new ArgumentException("A UUID needs exactly 16 bytes", nameof(bytes));

        var hex = Convert.ToHexString(bytes);
        return hex.Substring(0, 8) + "-"
            + hex.Substring(8, 4) + "-"
            + hex.Substring(12, 4) + "-"
            + hex.Substring(16, 4) + "-"
            + hex.Substring(20, 12);
    }

    /// <summary>
    /// Derives a deterministic version-5 UUID from a namespace and a host-side string ID, so
    /// profiles.json can keep its stable "M1"/"P4" identifiers without a format migration.
    /// </summary>
    public static byte[] DeriveFromString(string namespaceCanonical, string value)
    {
        var namespaceBytes = ParseCanonical(namespaceCanonical);
        var valueBytes = System.Text.Encoding.UTF8.GetBytes(value);

        using var sha1 = SHA1.Create();
        sha1.TransformBlock(namespaceBytes, 0, namespaceBytes.Length, null, 0);
        sha1.TransformFinalBlock(valueBytes, 0, valueBytes.Length);
        var hash = sha1.Hash ?? throw new InvalidOperationException("SHA-1 returned no hash");

        var result = new byte[16];
        Array.Copy(hash, result, 16);
        result[6] = (byte)((result[6] & 0x0F) | 0x50); // version 5
        result[8] = (byte)((result[8] & 0x3F) | 0x80); // RFC 4122 variant
        return result;
    }

    private static byte[] ToBytes(Guid guid)
    {
        var mixed = guid.ToByteArray();
        return
        [
            mixed[3], mixed[2], mixed[1], mixed[0],
            mixed[5], mixed[4], mixed[7], mixed[6],
            mixed[8], mixed[9], mixed[10], mixed[11], mixed[12], mixed[13], mixed[14], mixed[15]
        ];
    }
}
