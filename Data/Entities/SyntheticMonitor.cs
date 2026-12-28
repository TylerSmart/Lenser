using App.Core.Observability;

namespace App.Data.Entities;

public sealed class SyntheticMonitor : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? ApplicationId { get; set; }

    public Application? Application { get; set; }

    public string Name { get; set; } = string.Empty;

    public SyntheticMonitorType MonitorType { get; set; } = SyntheticMonitorType.Http;

    public string TargetUrlOrHost { get; set; } = string.Empty;

    public int ExpectedStatusCode { get; set; } = 200;

    public string? ExpectedBodySubstring { get; set; }

    public int IntervalSeconds { get; set; } = 60;

    public int TimeoutSeconds { get; set; } = 10;

    public int? SslWarningDays { get; set; } = 14;

    public bool IsEnabled { get; set; } = true;

    public SyntheticCheckStatus? LastStatus { get; set; }

    public DateTimeOffset? LastCheckedAt { get; set; }

    public double? LastLatencyMs { get; set; }

    public int? LastStatusCode { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset? SslExpiresAt { get; set; }

    public int ConsecutiveFailures { get; set; }

    public ICollection<SyntheticCheckResult> CheckResults { get; set; } =
        new List<SyntheticCheckResult>();

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
