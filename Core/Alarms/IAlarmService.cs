using App.Core.Common;

namespace App.Core.Alarms;

public interface IAlarmService
{
    Task EnsureDefaultAlarmPackSeededAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AlarmRuleDto>> GetRulesAsync(
        Guid? applicationId = null,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    );

    Task<AlarmRuleDto> CreateRuleAsync(
        CreateAlarmRuleRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AlarmRuleDto> UpdateRuleAsync(
        Guid id,
        UpdateAlarmRuleRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteRuleAsync(Guid id, CancellationToken cancellationToken = default);

    Task<PagedResultDto<AlarmIncidentDto>> SearchIncidentsAsync(
        AlarmIncidentQuery query,
        CancellationToken cancellationToken = default
    );

    Task<AlarmIncidentDto?> GetIncidentByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<AlarmIncidentDto> AcknowledgeIncidentAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<AlarmIncidentDto> ResolveIncidentAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<ExcludeIncidentEndpointResultDto> ExcludeIncidentEndpointAsync(
        Guid incidentId,
        CancellationToken cancellationToken = default
    );

    Task<AlarmEvaluationSummaryDto> EvaluateRulesAsync(
        CancellationToken cancellationToken = default
    );

    Task NotifyNewOrRegressedIssueAsync(
        Guid applicationId,
        string applicationName,
        Guid issueId,
        string title,
        bool isRegressed,
        string? traceId,
        CancellationToken cancellationToken = default
    );

    Task<BulkIncidentActionResultDto> BulkAcknowledgeIncidentsAsync(
        BulkIncidentActionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<BulkIncidentActionResultDto> BulkResolveIncidentsAsync(
        BulkIncidentActionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AlarmSilenceWindowDto>> GetSilenceWindowsAsync(
        bool activeOnly = false,
        CancellationToken cancellationToken = default
    );

    Task<AlarmSilenceWindowDto> CreateSilenceWindowAsync(
        CreateAlarmSilenceWindowRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteSilenceWindowAsync(Guid id, CancellationToken cancellationToken = default);
}
