using App.Core.Observability;

namespace App.Data.Entities;

public sealed class SyntheticCheckResult
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid SyntheticMonitorId { get; set; }

    public SyntheticMonitor SyntheticMonitor { get; set; } = null!;

    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;

    public SyntheticCheckStatus Status { get; set; }

    public int? StatusCode { get; set; }

    public double LatencyMs { get; set; }

    public string? ErrorMessage { get; set; }

    public DateTimeOffset? SslExpiresAt { get; set; }

    public int? SslDaysRemaining { get; set; }
}
