using App.Core.Observability;

namespace App.Data.Entities;

public sealed class AlarmIncident : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid AlarmRuleId { get; set; }

    public AlarmRule AlarmRule { get; set; } = null!;

    public Guid? ApplicationId { get; set; }

    public Application? Application { get; set; }

    public Guid? HostNodeId { get; set; }

    public HostNode? HostNode { get; set; }

    public string DeduplicationKey { get; set; } = string.Empty;

    public AlarmIncidentStatus Status { get; set; } = AlarmIncidentStatus.Triggered;

    public AlarmSeverity Severity { get; set; } = AlarmSeverity.Warning;

    public string Title { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public string? EvidenceJson { get; set; }

    public DateTimeOffset TriggeredAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? AcknowledgedAt { get; set; }

    public Guid? AcknowledgedByUserId { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }

    public bool IsAutoResolved { get; set; }

    public string? ResolutionNote { get; set; }

    public int ConsecutiveHealthyChecks { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
