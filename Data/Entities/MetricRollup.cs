using App.Core.Observability;

namespace App.Data.Entities;

public sealed class MetricRollup
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? ApplicationId { get; set; }

    public Application? Application { get; set; }

    public Guid? HostNodeId { get; set; }

    public HostNode? HostNode { get; set; }

    public MetricRollupGranularity Granularity { get; set; }

    public DateTimeOffset BucketStart { get; set; }

    public int SampleCount { get; set; }

    public double AvgCpuPercent { get; set; }

    public double MaxCpuPercent { get; set; }

    public double AvgProcessCpuPercent { get; set; }

    public double AvgRamUsedMb { get; set; }

    public double MaxRamUsedMb { get; set; }

    public double RamTotalMb { get; set; }

    public double AvgRamPercent { get; set; }

    public double MaxRamPercent { get; set; }

    public double AvgGcHeapMb { get; set; }

    public long MaxThreadPoolQueueLength { get; set; }

    public double AvgDiskUsedPercent { get; set; }

    public string? GpuMetricsJson { get; set; }

    public long RequestCount { get; set; }

    public long Http4xxCount { get; set; }

    public long Http5xxCount { get; set; }

    public double AvgDurationMs { get; set; }

    public double P50DurationMs { get; set; }

    public double P95DurationMs { get; set; }

    public double P99DurationMs { get; set; }

    public int WebVitalSampleCount { get; set; }

    public double? AvgLcpMs { get; set; }

    public double? AvgInpMs { get; set; }

    public double? AvgClsScore { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
