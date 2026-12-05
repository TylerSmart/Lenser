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
    DateTimeOffset ModifiedAt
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
    bool IsEnabled = true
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
    bool IsEnabled = true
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
    DateTimeOffset? ResolvedAt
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
    DateTimeOffset EvaluatedAt
);
