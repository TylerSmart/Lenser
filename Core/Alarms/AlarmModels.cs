using System.ComponentModel.DataAnnotations;
using App.Core.Observability;

namespace App.Core.Alarms;

public sealed record AlarmRuleDto(
    Guid Id,
    Guid? ApplicationId,
    string? ApplicationName,
    Guid? HostNodeId,
    string? HostName,
    string Name,
    AlarmRuleType RuleType,
    AlarmSeverity Severity,
    double ThresholdValue,
    int WindowMinutes,
    int CooldownMinutes,
    bool IsBuiltInDefault,
    bool IsEnabled,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt,
    bool AutoResolve = true,
    int AutoResolveConsecutiveHealthyChecks = 2,
    int MinSampleCount = 1,
    bool UseMedianLatency = false,
    string? TargetPathPattern = null,
    string? ExcludedPathPatterns = null
);

public sealed record CreateAlarmRuleRequest(
    [Required, MaxLength(200)] string Name,
    AlarmRuleType RuleType,
    AlarmSeverity Severity = AlarmSeverity.Warning,
    [Range(0.1, 1_000_000)] double ThresholdValue = 5,
    [Range(1, 1440)] int WindowMinutes = 5,
    [Range(1, 10080)] int CooldownMinutes = 15,
    Guid? ApplicationId = null,
    Guid? HostNodeId = null,
    bool IsEnabled = true,
    bool AutoResolve = true,
    [Range(1, 30)] int AutoResolveConsecutiveHealthyChecks = 2,
    [Range(1, 10000)] int MinSampleCount = 1,
    bool UseMedianLatency = false,
    [MaxLength(500)] string? TargetPathPattern = null,
    [MaxLength(2000)] string? ExcludedPathPatterns = null
);

public sealed record UpdateAlarmRuleRequest(
    [Required, MaxLength(200)] string Name,
    AlarmRuleType RuleType,
    AlarmSeverity Severity = AlarmSeverity.Warning,
    [Range(0.1, 1_000_000)] double ThresholdValue = 5,
    [Range(1, 1440)] int WindowMinutes = 5,
    [Range(1, 10080)] int CooldownMinutes = 15,
    Guid? ApplicationId = null,
    Guid? HostNodeId = null,
    bool IsEnabled = true,
    bool AutoResolve = true,
    [Range(1, 30)] int AutoResolveConsecutiveHealthyChecks = 2,
    [Range(1, 10000)] int MinSampleCount = 1,
    bool UseMedianLatency = false,
    [MaxLength(500)] string? TargetPathPattern = null,
    [MaxLength(2000)] string? ExcludedPathPatterns = null
);

public sealed record ExcludeIncidentEndpointResultDto(
    AlarmIncidentDto Incident,
    AlarmRuleDto Rule,
    string ExcludedEndpoint
);

public sealed record AlarmIncidentDto(
    Guid Id,
    Guid AlarmRuleId,
    string RuleName,
    AlarmRuleType RuleType,
    Guid? ApplicationId,
    string? ApplicationName,
    Guid? HostNodeId,
    string? HostName,
    string DeduplicationKey,
    AlarmIncidentStatus Status,
    AlarmSeverity Severity,
    string Title,
    string Summary,
    string? EvidenceJson,
    DateTimeOffset TriggeredAt,
    DateTimeOffset? AcknowledgedAt,
    Guid? AcknowledgedByUserId,
    DateTimeOffset? ResolvedAt,
    bool IsAutoResolved = false,
    string? ResolutionNote = null
);

public sealed record AlarmIncidentQuery(
    Guid? ApplicationId = null,
    AlarmIncidentStatus? Status = null,
    AlarmSeverity? Severity = null,
    int Page = 1,
    int PageSize = 50,
    Guid[]? ApplicationIds = null
);

public sealed record AlarmEvaluationSummaryDto(
    int RulesEvaluated,
    int IncidentsTriggered,
    int NotificationsDispatched,
    DateTimeOffset EvaluatedAt,
    int IncidentsAutoResolved = 0
);

public sealed record BulkIncidentActionRequest(
    IReadOnlyList<Guid>? IncidentIds = null,
    AlarmIncidentStatus? StatusFilter = null,
    Guid[]? ApplicationIds = null
);

public sealed record BulkIncidentActionResultDto(int UpdatedCount);

public sealed record AlarmSilenceWindowDto(
    Guid Id,
    string Name,
    Guid? ApplicationId,
    string? ApplicationName,
    Guid? HostNodeId,
    string? HostName,
    Guid? AlarmRuleId,
    string? AlarmRuleName,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    string? Reason,
    bool IsActive,
    DateTimeOffset CreatedAt
);

public sealed record CreateAlarmSilenceWindowRequest(
    [Required, MaxLength(200)] string Name,
    [Range(1, 43200)] int DurationMinutes = 60,
    Guid? ApplicationId = null,
    Guid? HostNodeId = null,
    Guid? AlarmRuleId = null,
    DateTimeOffset? StartsAt = null,
    [MaxLength(500)] string? Reason = null
);
