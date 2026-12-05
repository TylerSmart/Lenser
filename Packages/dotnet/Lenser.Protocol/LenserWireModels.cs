namespace TylerSmart.Lenser.Protocol;

public sealed record LenserHostPayload(
    string HostName,
    string InstanceId,
    LenserHostRole Role = LenserHostRole.DotNetApi,
    string? OsDescription = null,
    string? Architecture = null,
    string? CpuModel = null,
    int? LogicalCores = null,
    long? TotalMemoryMb = null,
    string? GpuSummaryJson = null,
    string? SdkVersion = null
);

public sealed record LenserRequestPayload(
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
    LenserThreatTags ThreatTags = LenserThreatTags.None
);

public sealed record LenserSpanPayload(
    string TraceId,
    string? SpanId,
    string? ParentSpanId,
    LenserSpanKind SpanKind,
    string Target,
    string OperationName,
    double DurationMs,
    int? StatusCode = null,
    bool Success = true,
    string? MetadataJson = null,
    DateTimeOffset? Timestamp = null
);

public sealed record LenserLogPayload(
    LenserSourceRole SourceRole,
    LenserLogLevel Level,
    string Category,
    string Message,
    string? MessageTemplate = null,
    string? PropertiesJson = null,
    string? TraceId = null,
    string? SpanId = null,
    DateTimeOffset? Timestamp = null
);

public sealed record LenserBreadcrumbPayload(
    DateTimeOffset Timestamp,
    string Category,
    string Level,
    string Message,
    string? DataJson = null
);

public sealed record LenserExceptionPayload(
    string ExceptionType,
    string Message,
    string? StackTrace = null,
    string? InnerExceptionsJson = null,
    string? BreadcrumbsJson = null,
    LenserSourceRole SourceRole = LenserSourceRole.DotNetApi,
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

public sealed record LenserWebVitalsPayload(
    double? LcpMs = null,
    double? InpMs = null,
    double? ClsScore = null,
    string? RoutePath = null,
    DateTimeOffset? Timestamp = null
);

public sealed record LenserGpuDeviceSnapshot(
    int Index,
    string Name,
    string Vendor,
    double UtilizationPercent,
    double VramUsedMb,
    double VramTotalMb,
    double VramPercent,
    double? TemperatureC = null,
    double? PowerDrawWatts = null
);

public sealed record LenserMetricSamplePayload(
    DateTimeOffset Timestamp,
    double CpuPercent,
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

public sealed record LenserBatchPayload(
    string? AppVersion = null,
    LenserHostPayload? Host = null,
    IReadOnlyList<LenserRequestPayload>? Requests = null,
    IReadOnlyList<LenserSpanPayload>? Spans = null,
    IReadOnlyList<LenserLogPayload>? Logs = null,
    IReadOnlyList<LenserExceptionPayload>? Exceptions = null,
    IReadOnlyList<LenserWebVitalsPayload>? WebVitals = null,
    IReadOnlyList<LenserMetricSamplePayload>? Metrics = null
);
