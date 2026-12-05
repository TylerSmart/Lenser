using System.ComponentModel.DataAnnotations;
using App.Core.Observability;
using App.Core.SourceMaps;

namespace App.Core.Issues;

public sealed record ExceptionIssueSummaryDto(
    Guid Id,
    Guid ApplicationId,
    string ApplicationName,
    string FingerprintHash,
    string ExceptionType,
    string Title,
    string? Culprit,
    TelemetrySourceRole SourceRole,
    ExceptionIssueStatus Status,
    bool IsRegressed,
    int RegressionCount,
    long OccurrenceCount,
    string? ResolvedInVersion,
    string? LastSeenVersion,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt
);

public sealed record ExceptionOccurrenceDto(
    Guid Id,
    Guid ExceptionIssueId,
    string? TraceId,
    Guid? InboundRequestId,
    TelemetrySourceRole SourceRole,
    string ExceptionType,
    string Message,
    string? StackTrace,
    IReadOnlyList<ResolvedStackFrameDto> Frames,
    string? InnerExceptionsJson,
    string? BreadcrumbsJson,
    string? RequestPath,
    string? BrowserUrl,
    string? ClientIp,
    string? UserAgent,
    string? AppVersion,
    DateTimeOffset Timestamp
);

public sealed record ExceptionIssueDetailDto(
    ExceptionIssueSummaryDto Issue,
    ExceptionOccurrenceDto? LatestOccurrence,
    IReadOnlyList<ExceptionOccurrenceDto> RecentOccurrences
);

public sealed record IssueSearchQuery(
    Guid? ApplicationId = null,
    ApplicationEnvironment? Environment = null,
    ExceptionIssueStatus? Status = null,
    bool RegressedOnly = false,
    string? Search = null,
    int Page = 1,
    int PageSize = 50,
    Guid[]? ApplicationIds = null
);

public sealed record UpdateIssueStatusRequest(
    ExceptionIssueStatus Status,
    [MaxLength(100)] string? ResolvedInVersion = null
);
