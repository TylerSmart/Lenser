using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TylerSmart.Lenser.Protocol;

public sealed record ParsedStackFrame(
    string FunctionName,
    string? FileName,
    int? LineNumber,
    int? ColumnNumber,
    bool IsInApp,
    string RawLine
);

public static partial class LenserExceptionFingerprinter
{
    public static IReadOnlyList<ParsedStackFrame> ParseStackFrames(string? stackTrace)
    {
        if (string.IsNullOrWhiteSpace(stackTrace))
        {
            return [];
        }

        var frames = new List<ParsedStackFrame>();
        var lines = stackTrace.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (
                line.Length == 0
                || line.StartsWith("--- End of stack trace", StringComparison.Ordinal)
            )
            {
                continue;
            }

            var v8Named = V8NamedFrameRegex().Match(line);
            if (v8Named.Success)
            {
                var fn = v8Named.Groups["fn"].Value.Trim();
                var file = v8Named.Groups["file"].Value.Trim();
                var lineNo = int.Parse(v8Named.Groups["line"].Value);
                var colNo = int.Parse(v8Named.Groups["col"].Value);
                frames.Add(new ParsedStackFrame(fn, file, lineNo, colNo, IsInAppJs(file), line));
                continue;
            }

            var v8Anon = V8AnonFrameRegex().Match(line);
            if (v8Anon.Success)
            {
                var file = v8Anon.Groups["file"].Value.Trim();
                var lineNo = int.Parse(v8Anon.Groups["line"].Value);
                var colNo = int.Parse(v8Anon.Groups["col"].Value);
                frames.Add(
                    new ParsedStackFrame("<anonymous>", file, lineNo, colNo, IsInAppJs(file), line)
                );
                continue;
            }

            var ffMatch = FirefoxFrameRegex().Match(line);
            if (ffMatch.Success)
            {
                var fn = string.IsNullOrWhiteSpace(ffMatch.Groups["fn"].Value)
                    ? "<anonymous>"
                    : ffMatch.Groups["fn"].Value.Trim();
                var file = ffMatch.Groups["file"].Value.Trim();
                var lineNo = int.Parse(ffMatch.Groups["line"].Value);
                var colNo = int.Parse(ffMatch.Groups["col"].Value);
                frames.Add(new ParsedStackFrame(fn, file, lineNo, colNo, IsInAppJs(file), line));
                continue;
            }

            var dotnetMatch = DotNetFrameRegex().Match(line);
            if (dotnetMatch.Success)
            {
                var fn = dotnetMatch.Groups["fn"].Value.Trim();
                var file = dotnetMatch.Groups["file"].Success
                    ? dotnetMatch.Groups["file"].Value.Trim()
                    : null;
                int? lineNo =
                    dotnetMatch.Groups["line"].Success
                    && int.TryParse(dotnetMatch.Groups["line"].Value, out var ln)
                        ? ln
                        : null;
                var isInApp = IsInAppDotNet(fn);
                frames.Add(new ParsedStackFrame(fn, file, lineNo, null, isInApp, line));
                continue;
            }
        }

        return frames;
    }

    public static string ComputeFingerprint(
        string exceptionType,
        string? stackTrace,
        string? fallbackMessage = null,
        IReadOnlyList<ParsedStackFrame>? resolvedFrames = null
    )
    {
        var typeNorm = string.IsNullOrWhiteSpace(exceptionType)
            ? "Exception"
            : exceptionType.Trim();
        var frames = resolvedFrames ?? ParseStackFrames(stackTrace);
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
                sb.Append('|').Append(frame.FunctionName);
                if (!string.IsNullOrWhiteSpace(frame.FileName))
                {
                    sb.Append('@').Append(NormalizeFileForFingerprint(frame.FileName));
                    if (frame.LineNumber.HasValue && frame.FunctionName == "<anonymous>")
                    {
                        sb.Append(':').Append(frame.LineNumber.Value);
                    }
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(fallbackMessage))
        {
            var normalizedMsg = DigitSequenceRegex().Replace(fallbackMessage.Trim(), "#");
            sb.Append('|')
                .Append(normalizedMsg.Length > 200 ? normalizedMsg[..200] : normalizedMsg);
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexStringLower(hash);
    }

    public static string? ExtractCulprit(
        string? stackTrace,
        IReadOnlyList<ParsedStackFrame>? resolvedFrames = null
    )
    {
        var frames = resolvedFrames ?? ParseStackFrames(stackTrace);
        var top = frames.FirstOrDefault(f => f.IsInApp) ?? frames.FirstOrDefault();
        if (top is null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(top.FileName) && top.LineNumber.HasValue)
        {
            return $"{top.FunctionName} ({NormalizeFileForFingerprint(top.FileName)}:{top.LineNumber.Value})";
        }

        return top.FunctionName;
    }

    public static string NormalizeFileForFingerprint(string filePath)
    {
        var clean = filePath.Split('?', '#')[0];
        clean = ChunkHashRegex().Replace(clean, string.Empty);
        if (Uri.TryCreate(clean, UriKind.Absolute, out var uri))
        {
            clean = uri.AbsolutePath;
        }
        return clean.TrimStart('/');
    }

    private static bool IsInAppDotNet(string fn) =>
        !fn.StartsWith("System.", StringComparison.Ordinal)
        && !fn.StartsWith("Microsoft.", StringComparison.Ordinal);

    private static bool IsInAppJs(string file) =>
        !file.Contains("node_modules", StringComparison.OrdinalIgnoreCase)
        && !file.Contains("zone.js", StringComparison.OrdinalIgnoreCase)
        && !file.StartsWith("node:", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(
        "^at (?<fn>.+?)(?: in (?<file>.+?):line (?<line>\\d+))?$",
        RegexOptions.Compiled
    )]
    private static partial Regex DotNetFrameRegex();

    [GeneratedRegex(
        "^at (?<fn>[^(\\s]+) \\((?<file>.+?):(?<line>\\d+):(?<col>\\d+)\\)$",
        RegexOptions.Compiled
    )]
    private static partial Regex V8NamedFrameRegex();

    [GeneratedRegex(
        "^at (?:async )?(?<file>(?:https?://|webpack://|ng://|/|\\.).+?):(?<line>\\d+):(?<col>\\d+)$",
        RegexOptions.Compiled
    )]
    private static partial Regex V8AnonFrameRegex();

    [GeneratedRegex(
        "^(?<fn>[^@]*)@(?<file>.+?):(?<line>\\d+):(?<col>\\d+)$",
        RegexOptions.Compiled
    )]
    private static partial Regex FirefoxFrameRegex();

    [GeneratedRegex("\\d+", RegexOptions.Compiled)]
    private static partial Regex DigitSequenceRegex();

    [GeneratedRegex("(-[A-Za-z0-9]{6,16})(?=\\.(?:m?js|ts))", RegexOptions.Compiled)]
    private static partial Regex ChunkHashRegex();
}
