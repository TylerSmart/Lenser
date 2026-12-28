using App.Core.Applications;
using App.Core.Observability;

namespace App.Core.Telemetry;

public sealed record ObservabilityOverviewDto(
    int TotalApplications,
    int HealthyApplications,
    int OnlineHostNodes,
    long TotalRequests,
    long ClientErrorRequests,
    long ServerErrorRequests,
    double ErrorRatePercent,
    double AvgLatencyMs,
    double P95LatencyMs,
    long ThreatTaggedRequests,
    long WarningAndErrorLogs,
    IReadOnlyList<ApplicationDto> Applications,
    IReadOnlyList<InboundRequestSummaryDto> RecentRequests,
    IReadOnlyList<LogEntryDto> RecentLogs
);

public sealed record InboundRequestQuery(
    Guid? ApplicationId = null,
    ApplicationEnvironment? Environment = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    string? StatusGroup = null,
    int? StatusCode = null,
    string? Method = null,
    string? ClientIp = null,
    string? TraceId = null,
    bool ThreatOnly = false,
    string? Search = null,
    int Page = 1,
    int PageSize = 50,
    Guid[]? ApplicationIds = null
);

public sealed record InboundRequestSummaryDto(
    Guid Id,
    string TraceId,
    string SpanId,
    Guid ApplicationId,
    string ApplicationName,
    DateTimeOffset Timestamp,
    string Method,
    string? RouteTemplate,
    string Path,
    string? QueryString,
    int StatusCode,
    double DurationMs,
    string? ClientIp,
    ThreatTagFlags ThreatTags,
    IReadOnlyList<string> ThreatTagNames
);

public sealed record InboundRequestDetailDto(
    Guid Id,
    string TraceId,
    string SpanId,
    string? ParentSpanId,
    Guid ApplicationId,
    string ApplicationName,
    Guid? HostNodeId,
    string? HostName,
    DateTimeOffset Timestamp,
    string Method,
    string? RouteTemplate,
    string Path,
    string? QueryString,
    int StatusCode,
    double DurationMs,
    string? ClientIp,
    string? UserAgent,
    string? AuthenticatedUserId,
    string? RequestHeadersJson,
    string? ResponseHeadersJson,
    string? RequestBody,
    string? ResponseBody,
    long? RequestSizeBytes,
    long? ResponseSizeBytes,
    bool IsBodyTruncated,
    ThreatTagFlags ThreatTags,
    IReadOnlyList<string> ThreatTagNames,
    string? AppVersion
);

public sealed record LogEntryQuery(
    Guid? ApplicationId = null,
    ApplicationEnvironment? Environment = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    TelemetryLogLevel? MinLevel = null,
    TelemetrySourceRole? SourceRole = null,
    string? TraceId = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 50,
    Guid[]? ApplicationIds = null
);

public sealed record LogEntryDto(
    Guid Id,
    Guid ApplicationId,
    string ApplicationName,
    TelemetrySourceRole SourceRole,
    TelemetryLogLevel Level,
    string Category,
    string Message,
    string? MessageTemplate,
    string? PropertiesJson,
    string? TraceId,
    string? SpanId,
    string? AppVersion,
    DateTimeOffset Timestamp
);

public sealed record TraceSearchQuery(
    Guid? ApplicationId = null,
    ApplicationEnvironment? Environment = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    bool ErrorsOnly = false,
    double? MinDurationMs = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 50,
    Guid[]? ApplicationIds = null
);

public sealed record TraceSummaryDto(
    string TraceId,
    Guid ApplicationId,
    string ApplicationName,
    string RootOperation,
    string? Method,
    int? StatusCode,
    double TotalDurationMs,
    int SpanCount,
    int SqlSpanCount,
    int HttpSpanCount,
    int LogCount,
    bool HasErrors,
    DateTimeOffset StartedAt,
    int DuplicateSqlSpanCount = 0,
    bool HasNPlusOneSuspect = false
);

public sealed record TraceExceptionSummaryDto(
    Guid OccurrenceId,
    Guid IssueId,
    string ExceptionType,
    string Message,
    string? SpanId,
    string? Culprit,
    DateTimeOffset Timestamp
);

public sealed record TraceNPlusOneSuspectDto(
    string NormalizedSql,
    int ExecutionCount,
    double TotalDurationMs,
    IReadOnlyList<string> SpanIds
);

public sealed record TraceWaterfallNodeDto(
    string SpanId,
    string? ParentSpanId,
    int Depth,
    string Kind,
    Guid ApplicationId,
    string ApplicationName,
    string OperationName,
    string? Target,
    string? Method,
    int? StatusCode,
    bool Success,
    DateTimeOffset Timestamp,
    double StartOffsetMs,
    double DurationMs,
    string? MetadataJson,
    Guid? InboundRequestId
);

public sealed record TraceWaterfallDto(
    string TraceId,
    DateTimeOffset StartedAt,
    double TotalDurationMs,
    int SpanCount,
    int ErrorCount,
    IReadOnlyList<TraceWaterfallNodeDto> Nodes,
    IReadOnlyList<LogEntryDto> Logs,
    IReadOnlyList<TraceExceptionSummaryDto>? Exceptions = null,
    IReadOnlyList<TraceNPlusOneSuspectDto>? NPlusOneSuspects = null
);

public sealed record EndpointPerformanceQuery(
    Guid? ApplicationId = null,
    ApplicationEnvironment? Environment = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    string? Search = null,
    string? SortBy = null,
    int Page = 1,
    int PageSize = 50,
    Guid[]? ApplicationIds = null
);

public sealed record EndpointPerformanceDto(
    Guid ApplicationId,
    string ApplicationName,
    string Method,
    string Endpoint,
    long RequestCount,
    long Error4xxCount,
    long Error5xxCount,
    double ErrorRatePercent,
    double AvgDurationMs,
    double P50DurationMs,
    double P95DurationMs,
    double TotalDurationMs,
    double AvgSqlSpansPerReq
);

public sealed record ApplicationReleaseDto(
    Guid Id,
    Guid ApplicationId,
    string ApplicationName,
    string AppVersion,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt,
    string? Notes
);

public sealed record TimeSeriesPointDto(
    DateTimeOffset BucketStart,
    long RequestCount,
    long Http4xxCount,
    long Http5xxCount,
    double AvgDurationMs,
    double P50DurationMs,
    double P95DurationMs,
    double P99DurationMs,
    double AvgCpuPercent,
    double AvgRamPercent,
    double AvgGcHeapMb,
    double? AvgLcpMs,
    double? AvgInpMs,
    double? AvgClsScore
);

public sealed record TelemetryTimeSeriesDto(
    MetricRollupGranularity Granularity,
    int WindowMinutes,
    IReadOnlyList<TimeSeriesPointDto> Points,
    int BucketMinutes = 1
);

public sealed record DashboardLiveSnapshotDto(
    ObservabilityOverviewDto Overview,
    TelemetryTimeSeriesDto TimeSeries
);

public sealed record GlobalSearchHitDto(
    string Kind,
    string Id,
    string Title,
    string Subtitle,
    string Route
);

public sealed record GlobalSearchResultDto(string Query, IReadOnlyList<GlobalSearchHitDto> Hits);
