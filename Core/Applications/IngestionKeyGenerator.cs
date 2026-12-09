using System.Security.Cryptography;
using System.Text;

namespace App.Core.Applications;

public readonly record struct GeneratedIngestionKey(
    string PlaintextKey,
    string KeyPrefix,
    string KeyHash
);

public static class IngestionKeyGenerator
{
    public const string Prefix = "lns_in_";
    public const int SecretByteLength = 20;
    public const int DisplayPrefixLength = 15;

    public static GeneratedIngestionKey Generate()
    {
        Span<byte> bytes = stackalloc byte[SecretByteLength];
        RandomNumberGenerator.Fill(bytes);
        var plaintextKey = $"{Prefix}{Convert.ToHexStringLower(bytes)}";
        var keyPrefix = plaintextKey[..Math.Min(DisplayPrefixLength, plaintextKey.Length)];
        var keyHash = ComputeSha256Hex(plaintextKey);

        return new GeneratedIngestionKey(plaintextKey, keyPrefix, keyHash);
    }

    public static string ComputeSha256Hex(string plaintextKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plaintextKey);
        var trimmed = plaintextKey.Trim();
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(trimmed));
        return Convert.ToHexStringLower(hashBytes);
    }

    public static bool IsWellFormedKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var trimmed = key.Trim();
        if (
            !trimmed.StartsWith(Prefix, StringComparison.Ordinal) || trimmed.Length is < 24 or > 128
        )
        {
            return false;
        }

        for (var i = Prefix.Length; i < trimmed.Length; i++)
        {
            if (!char.IsAsciiHexDigit(trimmed[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static bool FixedTimeHashEquals(string expectedHex, string actualHex)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(expectedHex);
        var actualBytes = Encoding.UTF8.GetBytes(actualHex);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }
}
