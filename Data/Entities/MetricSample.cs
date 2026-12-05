namespace App.Data.Entities;

public sealed class MetricSample
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? ApplicationId { get; set; }

    public Application? Application { get; set; }

    public Guid? HostNodeId { get; set; }

    public HostNode? HostNode { get; set; }

    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;

    public double CpuPercent { get; set; }

    public double? ProcessCpuPercent { get; set; }

    public double RamUsedMb { get; set; }

    public double RamTotalMb { get; set; }

    public double RamPercent { get; set; }

    public double? ContainerMemoryLimitMb { get; set; }

    public double? ContainerCpuLimitCores { get; set; }

    public double? GcHeapMb { get; set; }

    public long? Gen0Collections { get; set; }

    public long? Gen1Collections { get; set; }

    public long? Gen2Collections { get; set; }

    public long? ThreadPoolQueueLength { get; set; }

    public double? DiskUsedPercent { get; set; }

    public string? GpuMetricsJson { get; set; }
}
