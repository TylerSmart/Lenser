using App.Core.Observability;

namespace App.Data.Entities;

public sealed class AlarmRule : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? ApplicationId { get; set; }

    public Application? Application { get; set; }

    public Guid? HostNodeId { get; set; }

    public HostNode? HostNode { get; set; }

    public string Name { get; set; } = string.Empty;

    public AlarmRuleType RuleType { get; set; }

    public AlarmSeverity Severity { get; set; } = AlarmSeverity.Warning;

    public double ThresholdValue { get; set; } = 5;

    public int WindowMinutes { get; set; } = 5;

    public int CooldownMinutes { get; set; } = 15;

    public bool IsBuiltInDefault { get; set; }

    public bool IsEnabled { get; set; } = true;

    public bool AutoResolve { get; set; } = true;

    public int AutoResolveConsecutiveHealthyChecks { get; set; } = 2;

    public int MinSampleCount { get; set; } = 1;

    public bool UseMedianLatency { get; set; }

    public string? TargetPathPattern { get; set; }

    public string? ExcludedPathPatterns { get; set; }

    public ICollection<AlarmIncident> Incidents { get; set; } = new List<AlarmIncident>();

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
