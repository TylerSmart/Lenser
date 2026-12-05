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

public sealed record IngestExceptionItem(
    string ExceptionType,
    string Message,
    string? StackTrace = null,
    string? InnerExceptionsJson = null,
    string? BreadcrumbsJson = null,
    TelemetrySourceRole SourceRole = TelemetrySourceRole.DotNetApi,
    string? TraceId = null,
    string? SpanId = null,
    string? InboundRequestSpanId = null,
    string? RequestPath = null,
    string? BrowserUrl = null,
    string? ClientIp = null,
    string? UserAgent = null,
    string? AppVersion = null,
    DateTimeOffset? Timestamp = null
);

public sealed record IngestWebVitalsItem(
    double? LcpMs = null,
    double? InpMs = null,
    double? ClsScore = null,
    string? RoutePath = null,
    DateTimeOffset? Timestamp = null
);

public sealed record IngestMetricSampleItem(
    DateTimeOffset? Timestamp = null,
    double CpuPercent = 0,
    double? ProcessCpuPercent = null,
    double RamUsedMb = 0,
    double RamTotalMb = 0,
    double RamPercent = 0,
    double? ContainerMemoryLimitMb = null,
    double? ContainerCpuLimitCores = null,
    double? GcHeapMb = null,
    long? Gen0Collections = null,
    long? Gen1Collections = null,
    long? Gen2Collections = null,
    long? ThreadPoolQueueLength = null,
    double? DiskUsedPercent = null,
    string? GpuMetricsJson = null
);

public sealed record IngestBatchRequest(
    string? AppVersion = null,
    IngestHostDescriptor? Host = null,
    IReadOnlyList<IngestInboundRequestItem>? Requests = null,
    IReadOnlyList<IngestDependencySpanItem>? Spans = null,
    IReadOnlyList<IngestLogEntryItem>? Logs = null,
    IReadOnlyList<IngestExceptionItem>? Exceptions = null,
    IReadOnlyList<IngestWebVitalsItem>? WebVitals = null,
    IReadOnlyList<IngestMetricSampleItem>? Metrics = null
);

public sealed record IngestBatchResultDto(
    Guid ApplicationId,
    int AcceptedRequests,
    int AcceptedSpans,
    int AcceptedLogs,
    DateTimeOffset ProcessedAt,
    int AcceptedExceptions = 0,
    int AcceptedMetrics = 0
);
