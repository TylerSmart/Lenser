using System.ComponentModel.DataAnnotations;
using App.Core.Observability;

namespace App.Core.Synthetics;

public sealed record SyntheticCheckPointDto(
    DateTimeOffset Timestamp,
    SyntheticCheckStatus Status,
    int? StatusCode,
    double LatencyMs,
    string? ErrorMessage,
    DateTimeOffset? SslExpiresAt,
    int? SslDaysRemaining
);

public sealed record SyntheticMonitorSummaryDto(
    Guid Id,
    Guid? ApplicationId,
    string? ApplicationName,
    string Name,
    SyntheticMonitorType MonitorType,
    string TargetUrlOrHost,
    int ExpectedStatusCode,
    string? ExpectedBodySubstring,
    int IntervalSeconds,
    int TimeoutSeconds,
    int? SslWarningDays,
    bool IsEnabled,
    SyntheticCheckStatus? LastStatus,
    DateTimeOffset? LastCheckedAt,
    double? LastLatencyMs,
    int? LastStatusCode,
    string? LastError,
    DateTimeOffset? SslExpiresAt,
    int? SslDaysRemaining,
    int ConsecutiveFailures,
    double? UptimePercent24h,
    IReadOnlyList<SyntheticCheckPointDto> RecentChecks,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt
);

public sealed record SyntheticMonitorDetailDto(
    SyntheticMonitorSummaryDto Monitor,
    IReadOnlyList<SyntheticCheckPointDto> CheckHistory
);

public sealed record CreateSyntheticMonitorRequest(
    [Required, MaxLength(200)] string Name,
    SyntheticMonitorType MonitorType = SyntheticMonitorType.Http,
    [Required, MaxLength(1000)] string TargetUrlOrHost = "",
    [Range(100, 599)] int ExpectedStatusCode = 200,
    [MaxLength(500)] string? ExpectedBodySubstring = null,
    [Range(15, 86400)] int IntervalSeconds = 60,
    [Range(1, 120)] int TimeoutSeconds = 10,
    [Range(1, 365)] int? SslWarningDays = 14,
    Guid? ApplicationId = null,
    bool IsEnabled = true
);

public sealed record UpdateSyntheticMonitorRequest(
    [Required, MaxLength(200)] string Name,
    SyntheticMonitorType MonitorType = SyntheticMonitorType.Http,
    [Required, MaxLength(1000)] string TargetUrlOrHost = "",
    [Range(100, 599)] int ExpectedStatusCode = 200,
    [MaxLength(500)] string? ExpectedBodySubstring = null,
    [Range(15, 86400)] int IntervalSeconds = 60,
    [Range(1, 120)] int TimeoutSeconds = 10,
    [Range(1, 365)] int? SslWarningDays = 14,
    Guid? ApplicationId = null,
    bool IsEnabled = true
);
