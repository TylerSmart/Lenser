using App.Core.Observability;

namespace App.Data.Entities;

public sealed class DependencySpan
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string TraceId { get; set; } = string.Empty;

    public string SpanId { get; set; } = string.Empty;

    public string? ParentSpanId { get; set; }

    public Guid ApplicationId { get; set; }

    public Application Application { get; set; } = null!;

    public DependencySpanKind SpanKind { get; set; }

    public string Target { get; set; } = string.Empty;

    public string OperationName { get; set; } = string.Empty;

    public double DurationMs { get; set; }

    public int? StatusCode { get; set; }

    public bool Success { get; set; } = true;

    public string? MetadataJson { get; set; }

    public DateTimeOffset Timestamp { get; set; }
}
