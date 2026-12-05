using App.Core.Observability;

namespace App.Core.Ingestion;

public sealed record IngestHostDescriptor(
    string HostName,
    string InstanceId,
    HostRole Role = HostRole.DotNetApi,
    string? OsDescription = null,
    string? Architecture = null,
    string? CpuModel = null,
    int? LogicalCores = null,
    long? TotalMemoryMb = null,
    string? GpuSummaryJson = null,
    string? SdkVersion = null
);

public sealed record IngestInboundRequestItem(
    string? TraceId,
    string? SpanId,
    string? ParentSpanId,
    DateTimeOffset? Timestamp,
    string Method,
    string? RouteTemplate,
    string Path,
    string? QueryString,
    int StatusCode,
    double DurationMs,
    string? ClientIp = null,
    string? UserAgent = null,
    string? AuthenticatedUserId = null,
    string? RequestHeadersJson = null,
    string? ResponseHeadersJson = null,
    string? RequestContentType = null,
    string? RequestBody = null,
    string? ResponseContentType = null,
    string? ResponseBody = null,
    long? RequestSizeBytes = null,
    long? ResponseSizeBytes = null,
    bool IsBodyTruncated = false,
    ThreatTagFlags ThreatTags = ThreatTagFlags.None
);

public sealed record IngestDependencySpanItem(
    string TraceId,
    string? SpanId,
    string? ParentSpanId,
    DependencySpanKind SpanKind,
    string Target,
    string OperationName,
    double DurationMs,
    int? StatusCode = null,
    bool Success = true,
    string? MetadataJson = null,
    DateTimeOffset? Timestamp = null
);

public sealed record IngestLogEntryItem(
    TelemetrySourceRole SourceRole,
    TelemetryLogLevel Level,
    string Category,
    string Message,
    string? MessageTemplate = null,
    string? PropertiesJson = null,
    string? TraceId = null,
    string? SpanId = null,
    DateTimeOffset? Timestamp = null
);

public sealed record IngestBatchRequest(
    string? AppVersion = null,
    IngestHostDescriptor? Host = null,
    IReadOnlyList<IngestInboundRequestItem>? Requests = null,
    IReadOnlyList<IngestDependencySpanItem>? Spans = null,
    IReadOnlyList<IngestLogEntryItem>? Logs = null
);

public sealed record IngestBatchResultDto(
    Guid ApplicationId,
    int AcceptedRequests,
    int AcceptedSpans,
    int AcceptedLogs,
    DateTimeOffset ProcessedAt
);
