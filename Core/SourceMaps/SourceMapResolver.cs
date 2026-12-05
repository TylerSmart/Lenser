using System.Text.Json;
using System.Text.RegularExpressions;

namespace App.Core.SourceMaps;

public static partial class SourceMapResolver
{
    private const string Base64Alphabet =
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    public sealed record ParsedRawFrame(
        string RawLine,
        string FunctionName,
        string? FilePath,
        int? LineNumber,
        int? ColumnNumber,
        bool IsInApp
    );

    public sealed class ParsedSourceMap
    {
        public required IReadOnlyList<string> Sources { get; init; }
        public required IReadOnlyList<string?> SourcesContent { get; init; }
        public required IReadOnlyList<string> Names { get; init; }
        public required IReadOnlyList<List<MappingEntry>> Lines { get; init; }
    }

    public readonly record struct MappingEntry(
        int GeneratedColumn,
        int SourceIndex,
        int OriginalLine,
        int OriginalColumn,
        int NameIndex
    );

    public static ParsedSourceMap? ParseSourceMap(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("mappings", out var mappingsProp))
            {
                return null;
            }

            var sources = new List<string>();
            if (
                root.TryGetProperty("sources", out var sourcesProp)
                && sourcesProp.ValueKind == JsonValueKind.Array
            )
            {
                foreach (var item in sourcesProp.EnumerateArray())
                {
                    sources.Add(item.GetString() ?? string.Empty);
                }
            }

            var sourcesContent = new List<string?>();
            if (
                root.TryGetProperty("sourcesContent", out var contentProp)
                && contentProp.ValueKind == JsonValueKind.Array
            )
            {
                foreach (var item in contentProp.EnumerateArray())
                {
                    sourcesContent.Add(
                        item.ValueKind == JsonValueKind.String ? item.GetString() : null
                    );
                }
            }

            var names = new List<string>();
            if (
                root.TryGetProperty("names", out var namesProp)
                && namesProp.ValueKind == JsonValueKind.Array
            )
            {
                foreach (var item in namesProp.EnumerateArray())
                {
                    names.Add(item.GetString() ?? string.Empty);
                }
            }

            var mappings = mappingsProp.GetString() ?? string.Empty;
            var lines = DecodeMappings(mappings);

            return new ParsedSourceMap
            {
                Sources = sources,
                SourcesContent = sourcesContent,
                Names = names,
                Lines = lines,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static IReadOnlyList<ResolvedStackFrameDto> ResolveFrames(
        string? rawStackTrace,
        IReadOnlyDictionary<string, ParsedSourceMap> sourceMapsByNormalizedFile
    )
    {
        var rawFrames = ParseRawFrames(rawStackTrace);
        if (rawFrames.Count == 0)
        {
            return [];
        }

        var result = new List<ResolvedStackFrameDto>(rawFrames.Count);
        foreach (var frame in rawFrames)
        {
            if (
                string.IsNullOrWhiteSpace(frame.FilePath)
                || !frame.LineNumber.HasValue
                || !frame.ColumnNumber.HasValue
            )
            {
                result.Add(
                    new ResolvedStackFrameDto(
                        frame.RawLine,
                        frame.FunctionName,
                        frame.FilePath,
                        frame.LineNumber,
                        frame.ColumnNumber,
                        IsResolved: false,
                        IsInApp: frame.IsInApp
                    )
                );
                continue;
            }

            var normalizedFile = NormalizeMinifiedFileKey(frame.FilePath);
            if (
                !TryFindSourceMap(normalizedFile, sourceMapsByNormalizedFile, out var sourceMap)
                || sourceMap is null
            )
            {
                result.Add(
                    new ResolvedStackFrameDto(
                        frame.RawLine,
                        frame.FunctionName,
                        frame.FilePath,
                        frame.LineNumber,
                        frame.ColumnNumber,
                        IsResolved: false,
                        IsInApp: frame.IsInApp
                    )
                );
                continue;
            }

            var resolved = ResolvePosition(
                sourceMap,
                frame.LineNumber.Value,
                frame.ColumnNumber.Value,
                frame.FunctionName,
                frame.RawLine
            );
            result.Add(
                resolved
                    ?? new ResolvedStackFrameDto(
                        frame.RawLine,
                        frame.FunctionName,
                        frame.FilePath,
                        frame.LineNumber,
                        frame.ColumnNumber,
                        IsResolved: false,
                        IsInApp: frame.IsInApp
                    )
            );
        }

        return result;
    }

    public static string NormalizeMinifiedFileKey(string path)
    {
        var clean = path.Split('?', '#')[0].Trim().Replace('\\', '/');
        if (Uri.TryCreate(clean, UriKind.Absolute, out var uri))
        {
            clean = uri.AbsolutePath;
        }

        clean = clean.TrimStart('/');
        var lastSlash = clean.LastIndexOf('/');
        return lastSlash >= 0 ? clean[(lastSlash + 1)..] : clean;
    }

    public static IReadOnlyList<ParsedRawFrame> ParseRawFrames(string? stackTrace)
    {
        if (string.IsNullOrWhiteSpace(stackTrace))
        {
            return [];
        }

        var frames = new List<ParsedRawFrame>();
        foreach (var raw in stackTrace.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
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
                var ln = int.Parse(v8Named.Groups["line"].Value);
                var col = int.Parse(v8Named.Groups["col"].Value);
                frames.Add(new ParsedRawFrame(line, fn, file, ln, col, IsInAppJs(file)));
                continue;
            }

            var v8Anon = V8AnonFrameRegex().Match(line);
            if (v8Anon.Success)
            {
                var file = v8Anon.Groups["file"].Value.Trim();
                var ln = int.Parse(v8Anon.Groups["line"].Value);
                var col = int.Parse(v8Anon.Groups["col"].Value);
                frames.Add(new ParsedRawFrame(line, "<anonymous>", file, ln, col, IsInAppJs(file)));
                continue;
            }

            var ff = FirefoxFrameRegex().Match(line);
            if (ff.Success)
            {
                var fn = string.IsNullOrWhiteSpace(ff.Groups["fn"].Value)
                    ? "<anonymous>"
                    : ff.Groups["fn"].Value.Trim();
                var file = ff.Groups["file"].Value.Trim();
                var ln = int.Parse(ff.Groups["line"].Value);
                var col = int.Parse(ff.Groups["col"].Value);
                frames.Add(new ParsedRawFrame(line, fn, file, ln, col, IsInAppJs(file)));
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
                var inApp =
                    !fn.StartsWith("System.", StringComparison.Ordinal)
                    && !fn.StartsWith("Microsoft.", StringComparison.Ordinal);
                frames.Add(new ParsedRawFrame(line, fn, file, lineNo, null, inApp));
                continue;
            }
        }

        return frames;
    }

    private static bool TryFindSourceMap(
        string normalizedFile,
        IReadOnlyDictionary<string, ParsedSourceMap> maps,
        out ParsedSourceMap? map
    )
    {
        if (maps.TryGetValue(normalizedFile, out map))
        {
            return true;
        }

        foreach (var (key, val) in maps)
        {
            if (
                normalizedFile.EndsWith(key, StringComparison.OrdinalIgnoreCase)
                || key.EndsWith(normalizedFile, StringComparison.OrdinalIgnoreCase)
            )
            {
                map = val;
                return true;
            }
        }

        map = null;
        return false;
    }

    private static ResolvedStackFrameDto? ResolvePosition(
        ParsedSourceMap map,
        int oneBasedLine,
        int oneBasedColumn,
        string fallbackFn,
        string rawLine
    )
    {
        var lineIdx = oneBasedLine - 1;
        var colIdx = Math.Max(0, oneBasedColumn - 1);
        if (lineIdx < 0 || lineIdx >= map.Lines.Count)
        {
            return null;
        }

        var entries = map.Lines[lineIdx];
        if (entries.Count == 0)
        {
            return null;
        }

        MappingEntry? best = null;
        foreach (var entry in entries)
        {
            if (entry.GeneratedColumn <= colIdx)
            {
                best = entry;
            }
            else
            {
                break;
            }
        }

        best ??= entries[0];
        var chosen = best.Value;
        if (chosen.SourceIndex < 0 || chosen.SourceIndex >= map.Sources.Count)
        {
            return null;
        }

        var origFile = map.Sources[chosen.SourceIndex];
        var origLine = chosen.OriginalLine + 1;
        var origCol = chosen.OriginalColumn + 1;
        var origFn =
            chosen.NameIndex >= 0 && chosen.NameIndex < map.Names.Count
                ? map.Names[chosen.NameIndex]
                : fallbackFn;

        IReadOnlyList<string>? pre = null;
        string? ctx = null;
        IReadOnlyList<string>? post = null;

        if (
            chosen.SourceIndex < map.SourcesContent.Count
            && map.SourcesContent[chosen.SourceIndex] is { Length: > 0 } content
        )
        {
            var srcLines = content.Split(["\r\n", "\n"], StringSplitOptions.None);
            var zeroIdx = chosen.OriginalLine;
            if (zeroIdx >= 0 && zeroIdx < srcLines.Length)
            {
                ctx = srcLines[zeroIdx];
                var startPre = Math.Max(0, zeroIdx - 3);
                pre = srcLines[startPre..zeroIdx];
                var endPost = Math.Min(srcLines.Length, zeroIdx + 4);
                post = srcLines[(zeroIdx + 1)..endPost];
            }
        }

        return new ResolvedStackFrameDto(
            rawLine,
            origFn,
            origFile,
            origLine,
            origCol,
            IsResolved: true,
            IsInApp: IsInAppJs(origFile),
            PreContext: pre,
            ContextLine: ctx,
            PostContext: post
        );
    }

    private static List<List<MappingEntry>> DecodeMappings(string mappings)
    {
        var lines = new List<List<MappingEntry>>();
        var lineSegments = mappings.Split(';');

        var sourceIdx = 0;
        var origLine = 0;
        var origCol = 0;
        var nameIdx = 0;

        foreach (var lineStr in lineSegments)
        {
            var entries = new List<MappingEntry>();
            var genCol = 0;

            if (lineStr.Length > 0)
            {
                var segments = lineStr.Split(',');
                foreach (var seg in segments)
                {
                    if (seg.Length == 0)
                    {
                        continue;
                    }

                    var values = DecodeVlqValues(seg);
                    if (values.Count == 0)
                    {
                        continue;
                    }

                    genCol += values[0];
                    var segSourceIdx = -1;
                    var segOrigLine = 0;
                    var segOrigCol = 0;
                    var segNameIdx = -1;

                    if (values.Count >= 4)
                    {
                        sourceIdx += values[1];
                        origLine += values[2];
                        origCol += values[3];
                        segSourceIdx = sourceIdx;
                        segOrigLine = origLine;
                        segOrigCol = origCol;

                        if (values.Count >= 5)
                        {
                            nameIdx += values[4];
                            segNameIdx = nameIdx;
                        }
                    }

                    entries.Add(
                        new MappingEntry(genCol, segSourceIdx, segOrigLine, segOrigCol, segNameIdx)
                    );
                }
            }

            lines.Add(entries);
        }

        return lines;
    }

    private static List<int> DecodeVlqValues(string segment)
    {
        var result = new List<int>(5);
        var idx = 0;
        while (idx < segment.Length)
        {
            var value = 0;
            var shift = 0;
            bool continuation;
            do
            {
                if (idx >= segment.Length)
                {
                    return result;
                }

                var digit = Base64Alphabet.IndexOf(segment[idx++]);
                if (digit < 0)
                {
                    return result;
                }

                continuation = (digit & 32) != 0;
                var chunk = digit & 31;
                value += chunk << shift;
                shift += 5;
            } while (continuation);

            var isNegative = (value & 1) == 1;
            var shifted = value >> 1;
            result.Add(isNegative ? -shifted : shifted);
        }

        return result;
    }

    private static bool IsInAppJs(string file) =>
        !file.Contains("node_modules", StringComparison.OrdinalIgnoreCase)
        && !file.Contains("zone.js", StringComparison.OrdinalIgnoreCase);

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
}
