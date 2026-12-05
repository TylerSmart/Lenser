using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using App.Core.SourceMaps;

namespace App.Core.Issues;

public static partial class ExceptionFingerprinter
{
    public static string ComputeFingerprint(
        string exceptionType,
        string? rawStackTrace,
        string? fallbackMessage,
        IReadOnlyList<ResolvedStackFrameDto>? resolvedFrames
    )
    {
        var typeNorm = string.IsNullOrWhiteSpace(exceptionType)
            ? "Exception"
            : exceptionType.Trim();
        var frames = resolvedFrames is { Count: > 0 }
            ? resolvedFrames
            : SourceMapResolver
                .ParseRawFrames(rawStackTrace)
                .Select(f => new ResolvedStackFrameDto(
                    f.RawLine,
                    f.FunctionName,
                    f.FilePath,
                    f.LineNumber,
                    f.ColumnNumber,
                    false,
                    f.IsInApp
                ))
                .ToList();

        var inApp = frames.Where(f => f.IsInApp).Take(5).ToList();
        if (inApp.Count == 0)
        {
            inApp = frames.Take(5).ToList();
        }

        var sb = new StringBuilder();
        sb.Append(typeNorm);

        if (inApp.Count > 0)
        {
            foreach (var frame in inApp)
            {
                sb.Append('|').Append(frame.FunctionName ?? "<anonymous>");
                if (!string.IsNullOrWhiteSpace(frame.FilePath))
                {
                    sb.Append('@').Append(NormalizeFileForFingerprint(frame.FilePath));
                    if (
                        frame.LineNumber.HasValue
                        && (frame.FunctionName ?? "<anonymous>") == "<anonymous>"
                    )
                    {
                        sb.Append(':').Append(frame.LineNumber.Value);
                    }
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(fallbackMessage))
        {
            var normMsg = DigitRegex().Replace(fallbackMessage.Trim(), "#");
            sb.Append('|').Append(normMsg.Length > 200 ? normMsg[..200] : normMsg);
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexStringLower(hash);
    }

    public static string? ExtractCulprit(IReadOnlyList<ResolvedStackFrameDto> frames)
    {
        var top = frames.FirstOrDefault(f => f.IsInApp) ?? frames.FirstOrDefault();
        if (top is null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(top.FilePath) && top.LineNumber.HasValue)
        {
            return $"{top.FunctionName ?? "<anonymous>"} ({NormalizeFileForFingerprint(top.FilePath)}:{top.LineNumber.Value})";
        }

        return top.FunctionName;
    }

    public static bool IsVersionRegression(string? resolvedInVersion, string? seenVersion)
    {
        if (string.IsNullOrWhiteSpace(resolvedInVersion) || string.IsNullOrWhiteSpace(seenVersion))
        {
            return true;
        }

        var rClean = resolvedInVersion.Trim().TrimStart('v', 'V').Split('+', '-')[0];
        var sClean = seenVersion.Trim().TrimStart('v', 'V').Split('+', '-')[0];

        if (Version.TryParse(rClean, out var rVer) && Version.TryParse(sClean, out var sVer))
        {
            return sVer > rVer;
        }

        return !string.Equals(
            resolvedInVersion.Trim(),
            seenVersion.Trim(),
            StringComparison.OrdinalIgnoreCase
        );
    }

    private static string NormalizeFileForFingerprint(string filePath)
    {
        var clean = filePath.Split('?', '#')[0];
        clean = ChunkHashRegex().Replace(clean, string.Empty);
        if (Uri.TryCreate(clean, UriKind.Absolute, out var uri))
        {
            clean = uri.AbsolutePath;
        }
        return clean.TrimStart('/');
    }

    [GeneratedRegex("\\d+", RegexOptions.Compiled)]
    private static partial Regex DigitRegex();

    [GeneratedRegex("(-[A-Za-z0-9]{6,16})(?=\\.(?:m?js|ts))", RegexOptions.Compiled)]
    private static partial Regex ChunkHashRegex();
}
