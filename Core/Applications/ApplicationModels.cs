using System.ComponentModel.DataAnnotations;
using App.Core.Observability;

namespace App.Core.Applications;

public sealed record ApplicationHealthSignalDto(
    string Code,
    string Severity,
    string Label,
    string Detail,
    string ActionRoute,
    IReadOnlyDictionary<string, string>? ActionQueryParams = null
);

public sealed record ApplicationDto(
    Guid Id,
    string Name,
    string Slug,
    ApplicationEnvironment Environment,
    string? Description,
    bool IsSystemSelfMonitor,
    int? LogRetentionDays,
    int? RequestRetentionDays,
    int? IssueRetentionDays,
    DateTimeOffset? LastSeenAt,
    ApplicationHealthStatus HealthStatus,
    int ActiveKeyCount,
    long RequestCount24h,
    long ErrorCount24h,
    double AvgLatencyMs24h,
    double P95LatencyMs24h,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt,
    int OpenIssueCount = 0,
    int ActiveIncidentCount = 0,
    long ErrorLogCount24h = 0,
    string? HealthSummary = null,
    IReadOnlyList<ApplicationHealthSignalDto>? HealthSignals = null
);

public sealed record CreateApplicationRequest(
    [Required, MaxLength(120)] string Name,
    ApplicationEnvironment Environment = ApplicationEnvironment.Production,
    [MaxLength(500)] string? Description = null,
    [Range(1, 3650)] int? LogRetentionDays = null,
    [Range(1, 3650)] int? RequestRetentionDays = null,
    [Range(1, 3650)] int? IssueRetentionDays = null
);

public sealed record UpdateApplicationRequest(
    [Required, MaxLength(120)] string Name,
    ApplicationEnvironment Environment = ApplicationEnvironment.Production,
    [MaxLength(500)] string? Description = null,
    [Range(1, 3650)] int? LogRetentionDays = null,
    [Range(1, 3650)] int? RequestRetentionDays = null,
    [Range(1, 3650)] int? IssueRetentionDays = null
);

public sealed record IngestionKeyDto(
    Guid Id,
    Guid ApplicationId,
    string Name,
    IngestionKeyType KeyType,
    string KeyPrefix,
    string? AllowedOrigins,
    int RateLimitRps,
    DateTimeOffset? RevokedAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset CreatedAt
);

public sealed record CreatedIngestionKeyDto(IngestionKeyDto Key, string PlaintextKey);

public sealed record CreateIngestionKeyRequest(
    [Required, MaxLength(120)] string Name,
    IngestionKeyType KeyType = IngestionKeyType.BackendOrRelay,
    [MaxLength(1000)] string? AllowedOrigins = null,
    [Range(1, 10000)] int RateLimitRps = 200
);

public sealed record TestTelemetryResultDto(
    Guid ApplicationId,
    string TraceId,
    int AcceptedRequests,
    int AcceptedSpans,
    int AcceptedLogs
);
