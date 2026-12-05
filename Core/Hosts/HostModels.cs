using App.Core.Observability;

namespace App.Core.Hosts;

public sealed record GpuDeviceDto(
    int Index,
    string Name,
    string Vendor,
    double UtilizationPercent,
    double VramUsedMb,
    double VramTotalMb,
    double VramPercent,
    double? TemperatureC = null,
    double? PowerDrawWatts = null
);

public sealed record HostMetricPointDto(
    DateTimeOffset Timestamp,
    double CpuPercent,
    double? ProcessCpuPercent,
    double RamUsedMb,
    double RamTotalMb,
    double RamPercent,
    double? ContainerMemoryLimitMb,
    double? ContainerCpuLimitCores,
    double? GcHeapMb,
    long? ThreadPoolQueueLength,
    double? DiskUsedPercent,
    IReadOnlyList<GpuDeviceDto> Gpus
);

public sealed record HostNodeSummaryDto(
    Guid Id,
    Guid? ApplicationId,
    string? ApplicationName,
    string HostName,
    string InstanceId,
    HostRole Role,
    string? OsDescription,
    string? Architecture,
    string? CpuModel,
    int? LogicalCores,
    long? TotalMemoryMb,
    string? SdkVersion,
    DateTimeOffset? LastHeartbeatAt,
    bool IsOnline,
    double? CpuPercent,
    double? RamPercent,
    double? DiskUsedPercent,
    int GpuCount,
    double? MaxGpuUtilizationPercent,
    double? MaxGpuVramPercent
);

public sealed record HostNodeDetailDto(
    HostNodeSummaryDto Summary,
    double? RamUsedMb,
    double? ContainerMemoryLimitMb,
    double? ContainerCpuLimitCores,
    double? GcHeapMb,
    long? Gen0Collections,
    long? Gen1Collections,
    long? Gen2Collections,
    long? ThreadPoolQueueLength,
    IReadOnlyList<GpuDeviceDto> Gpus,
    IReadOnlyList<HostMetricPointDto> RecentMetrics
);

public sealed record HostPruneResultDto(int DeletedCount);
