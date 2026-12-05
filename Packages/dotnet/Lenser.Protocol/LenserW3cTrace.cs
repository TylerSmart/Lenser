using System.Security.Cryptography;

namespace TylerSmart.Lenser.Protocol;

public static class LenserW3cTrace
{
    public static string NewTraceId() =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    public static string NewSpanId() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    public static string FormatTraceParent(string traceId, string spanId, bool sampled = true) =>
        $"00-{traceId}-{spanId}-{(sampled ? "01" : "00")}";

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

        var version = parts[0].ToLowerInvariant();
        var rawTraceId = parts[1].ToLowerInvariant();
        var rawSpanId = parts[2].ToLowerInvariant();

        if (
            !IsValidHex(version, 2)
            || version == "ff"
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
            var ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
            if (!ok)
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
