using System.Text.Json;
using System.Text.RegularExpressions;
using App.Core.Observability;

namespace App.Core.Telemetry;

public static partial class SqlNPlusOneDetector
{
    public sealed record SqlSpanInput(
        string SpanId,
        DependencySpanKind SpanKind,
        string OperationName,
        double DurationMs,
        string? MetadataJson
    );

    public static string NormalizeSql(string? rawSql)
    {
        if (string.IsNullOrWhiteSpace(rawSql))
        {
            return string.Empty;
        }

        var normalized = SqlStringLiteralRegex().Replace(rawSql.Trim(), "?");
        normalized = SqlParamRegex().Replace(normalized, "?");
        normalized = SqlNumberRegex().Replace(normalized, "?");
        normalized = WhitespaceRegex().Replace(normalized, " ").Trim();
        return normalized;
    }

    public static IReadOnlyList<TraceNPlusOneSuspectDto> Detect(
        IEnumerable<SqlSpanInput> spans,
        int minimumExecutions = 3
    )
    {
        return spans
            .Where(s => s.SpanKind == DependencySpanKind.EfCoreSql)
            .Select(s =>
            {
                var sql = ExtractCommandOrOperation(s.MetadataJson, s.OperationName);
                var norm = NormalizeSql(sql);
                return (Span: s, NormalizedSql: norm);
            })
            .Where(x => !string.IsNullOrWhiteSpace(x.NormalizedSql))
            .GroupBy(x => x.NormalizedSql, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() >= minimumExecutions)
            .OrderByDescending(g => g.Sum(x => x.Span.DurationMs))
            .ThenByDescending(g => g.Count())
            .Select(g => new TraceNPlusOneSuspectDto(
                NormalizedSql: g.Key.Length <= 240 ? g.Key : g.Key[..240],
                ExecutionCount: g.Count(),
                TotalDurationMs: Math.Round(g.Sum(x => x.Span.DurationMs), 2),
                SpanIds: g.Select(x => x.Span.SpanId).ToList()
            ))
            .ToList();
    }

    private static string ExtractCommandOrOperation(string? metadataJson, string fallbackOperation)
    {
        if (!string.IsNullOrWhiteSpace(metadataJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(metadataJson);
                if (
                    doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("command", out var cmdProp)
                    && cmdProp.ValueKind == JsonValueKind.String
                )
                {
                    var cmd = cmdProp.GetString();
                    if (!string.IsNullOrWhiteSpace(cmd))
                    {
                        return cmd;
                    }
                }
            }
            catch (JsonException)
            {
                // Fall back to operation name
            }
        }

        return fallbackOperation;
    }

    [GeneratedRegex("'(?:''|[^'])*'", RegexOptions.Compiled)]
    private static partial Regex SqlStringLiteralRegex();

    [GeneratedRegex("@(?:__[A-Za-z0-9_]+|p\\d+|[A-Za-z0-9_]+)", RegexOptions.Compiled)]
    private static partial Regex SqlParamRegex();

    [GeneratedRegex("\\b\\d+(?:\\.\\d+)?\\b", RegexOptions.Compiled)]
    private static partial Regex SqlNumberRegex();

    [GeneratedRegex("\\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();
}
