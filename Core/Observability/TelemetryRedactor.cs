using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace App.Core.Observability;

public static partial class TelemetryRedactor
{
    public const int MaxBodyChars = 32_768;
    public const string RedactedValue = "[REDACTED]";

    private static readonly HashSet<string> SensitiveHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization",
        "Proxy-Authorization",
        "Cookie",
        "Set-Cookie",
        "X-Api-Key",
        "Api-Key",
        "X-Lenser-Key",
        "X-Auth-Token",
    };

    private static readonly HashSet<string> SensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password",
        "currentpassword",
        "newpassword",
        "confirmpassword",
        "secret",
        "clientsecret",
        "token",
        "accesstoken",
        "refreshtoken",
        "idtoken",
        "apikey",
        "plaintexttoken",
        "authorization",
        "connectionstring",
        "privatekey",
    };

    private static readonly string[] BinaryOrStreamingPrefixes =
    [
        "multipart/form-data",
        "application/octet-stream",
        "image/",
        "video/",
        "audio/",
        "application/pdf",
        "application/zip",
        "text/event-stream",
    ];

    public static bool IsSensitiveHeader(string? headerName) =>
        !string.IsNullOrWhiteSpace(headerName) && SensitiveHeaders.Contains(headerName.Trim());

    public static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var normalized = NormalizeKey(key);
        return SensitiveKeys.Contains(normalized);
    }

    public static string? RedactHeadersDictionary(IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is null || headers.Count == 0)
        {
            return null;
        }

        var redacted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in headers)
        {
            redacted[key] = IsSensitiveHeader(key) ? RedactedValue : value;
        }

        return JsonSerializer.Serialize(redacted);
    }

    public static string? RedactHeadersJson(string? headersJson)
    {
        if (string.IsNullOrWhiteSpace(headersJson))
        {
            return null;
        }

        try
        {
            var node = JsonNode.Parse(headersJson);
            if (node is JsonObject obj)
            {
                foreach (var prop in obj.ToList())
                {
                    if (IsSensitiveHeader(prop.Key))
                    {
                        obj[prop.Key] = RedactedValue;
                    }
                }

                return obj.ToJsonString();
            }
        }
        catch (JsonException)
        {
            // Fall through to regex redaction if malformed JSON was supplied.
        }

        return RedactWithRegex(headersJson);
    }

    public static string? RedactQueryString(string? queryString)
    {
        if (string.IsNullOrWhiteSpace(queryString))
        {
            return null;
        }

        var hasLeadingQuestionMark = queryString.StartsWith('?');
        var raw = hasLeadingQuestionMark ? queryString[1..] : queryString;
        if (string.IsNullOrEmpty(raw))
        {
            return queryString;
        }

        var parts = raw.Split('&');
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            var eqIdx = part.IndexOf('=');
            if (eqIdx <= 0)
            {
                continue;
            }

            var key = SafeUnescape(part[..eqIdx]);
            if (IsSensitiveKey(key))
            {
                parts[i] = $"{part[..eqIdx]}={RedactedValue}";
            }
        }

        var joined = string.Join('&', parts);
        return hasLeadingQuestionMark ? $"?{joined}" : joined;
    }

    public static (string? SanitizedBody, bool IsTruncated) SanitizeBody(
        string? body,
        string? contentType = null,
        bool alreadyTruncated = false
    )
    {
        if (string.IsNullOrEmpty(body))
        {
            return (null, alreadyTruncated);
        }

        if (IsBinaryOrStreamingContentType(contentType))
        {
            return (null, false);
        }

        string processed;
        var trimmed = body.TrimStart();
        if ((trimmed.StartsWith('{') || trimmed.StartsWith('[')) && body.Length <= MaxBodyChars * 4)
        {
            try
            {
                var node = JsonNode.Parse(body);
                if (node is not null)
                {
                    RedactJsonNode(node);
                    processed = node.ToJsonString();
                }
                else
                {
                    processed = RedactWithRegex(body);
                }
            }
            catch (JsonException)
            {
                processed = RedactWithRegex(body);
            }
        }
        else
        {
            processed = RedactWithRegex(body);
        }

        var truncated = alreadyTruncated;
        if (processed.Length > MaxBodyChars)
        {
            processed = processed[..MaxBodyChars];
            truncated = true;
        }

        return (processed, truncated);
    }

    public static bool IsBinaryOrStreamingContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var mediaType = contentType.Split(';', 2)[0].Trim();
        foreach (var prefix in BinaryOrStreamingPrefixes)
        {
            if (mediaType.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void RedactJsonNode(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var prop in obj.ToList())
                {
                    if (IsSensitiveKey(prop.Key))
                    {
                        obj[prop.Key] = RedactedValue;
                    }
                    else if (prop.Value is not null)
                    {
                        RedactJsonNode(prop.Value);
                    }
                }
                break;

            case JsonArray arr:
                foreach (var item in arr)
                {
                    if (item is not null)
                    {
                        RedactJsonNode(item);
                    }
                }
                break;
        }
    }

    private static string RedactWithRegex(string input)
    {
        var result = JsonKeyValueRegex()
            .Replace(input, match => $"\"{match.Groups["key"].Value}\":\"{RedactedValue}\"");

        result = FormKeyValueRegex()
            .Replace(
                result,
                match =>
                    $"{match.Groups["prefix"].Value}{match.Groups["key"].Value}={RedactedValue}"
            );

        return result;
    }

    private static string NormalizeKey(string key)
    {
        Span<char> buffer = stackalloc char[key.Length];
        var idx = 0;
        foreach (var c in key)
        {
            if (char.IsLetterOrDigit(c))
            {
                buffer[idx++] = char.ToLowerInvariant(c);
            }
        }

        return new string(buffer[..idx]);
    }

    private static string SafeUnescape(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value.Replace('+', ' '));
        }
        catch (UriFormatException)
        {
            return value;
        }
    }

    [GeneratedRegex(
        "\"(?<key>password|current[_-]?password|new[_-]?password|confirm[_-]?password|secret|client[_-]?secret|token|access[_-]?token|refresh[_-]?token|id[_-]?token|api[_-]?key|plaintext[_-]?token|authorization|connection[_-]?string|private[_-]?key)\"\\s*:\\s*\"[^\"]*\"",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    )]
    private static partial Regex JsonKeyValueRegex();

    [GeneratedRegex(
        "(?<prefix>^|[&?])(?<key>password|current[_-]?password|new[_-]?password|confirm[_-]?password|secret|client[_-]?secret|token|access[_-]?token|refresh[_-]?token|id[_-]?token|api[_-]?key|plaintext[_-]?token|authorization|connection[_-]?string|private[_-]?key)=([^&]*)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    )]
    private static partial Regex FormKeyValueRegex();
}
