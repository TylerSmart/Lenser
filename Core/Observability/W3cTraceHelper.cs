using System.Security.Cryptography;
using System.Text;

namespace App.Core.Observability;

public static class W3cTraceHelper
{
    public static string NewTraceId() =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    public static string NewSpanId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    public static string NormalizeTraceId(string? traceId)
    {
        if (string.IsNullOrWhiteSpace(traceId))
        {
            return NewTraceId();
        }

        var trimmed = traceId.Trim().ToLowerInvariant();
        if (IsValidHex(trimmed, 32) && !IsAllZero(trimmed))
        {
            return trimmed;
        }

        // Deterministic 32-hex mapping if a caller passed a non-W3C correlation string
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(trimmed));
        return Convert.ToHexStringLower(hash.AsSpan(0, 16));
    }

    public static string NormalizeSpanId(string? spanId)
    {
        if (string.IsNullOrWhiteSpace(spanId))
        {
            return NewSpanId();
        }

        var trimmed = spanId.Trim().ToLowerInvariant();
        if (IsValidHex(trimmed, 16) && !IsAllZero(trimmed))
        {
            return trimmed;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(trimmed));
        return Convert.ToHexStringLower(hash.AsSpan(0, 8));
    }

    public static string? NormalizeOptionalSpanId(string? spanId)
    {
        if (string.IsNullOrWhiteSpace(spanId))
        {
            return null;
        }

        return NormalizeSpanId(spanId);
    }

    public static bool TryParseTraceParent(
        string? traceParent,
        out string traceId,
        out string parentSpanId
    )
    {
        traceId = string.Empty;
        parentSpanId = string.Empty;

        if (string.IsNullOrWhiteSpace(traceParent))
        {
            return false;
        }

        var parts = traceParent.Trim().Split('-');
        if (parts.Length < 4)
        {
            return false;
        }

        var rawTraceId = parts[1].ToLowerInvariant();
        var rawSpanId = parts[2].ToLowerInvariant();

        if (
            !IsValidHex(parts[0], 2)
            || parts[0] == "ff"
            || !IsValidHex(rawTraceId, 32)
            || IsAllZero(rawTraceId)
            || !IsValidHex(rawSpanId, 16)
            || IsAllZero(rawSpanId)
        )
        {
            return false;
        }

        traceId = rawTraceId;
        parentSpanId = rawSpanId;
        return true;
    }

    private static bool IsValidHex(string value, int expectedLength)
    {
        if (value.Length != expectedLength)
        {
            return false;
        }

        foreach (var c in value)
        {
            var isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAllZero(string value)
    {
        foreach (var c in value)
        {
            if (c != '0')
            {
                return false;
            }
        }

        return true;
    }
}
