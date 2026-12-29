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
    double? MaxGpuVramPercent,
    string? PhysicalHostName = null,
    double? ProcessCpuPercent = null,
    double? GcHeapMb = null,
    double? ContainerMemoryLimitMb = null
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
    IReadOnlyList<HostMetricPointDto> RecentMetrics,
    IReadOnlyList<HostNodeSummaryDto>? SiblingInstances = null
);

public sealed record HostPruneResultDto(int DeletedCount);

public sealed record AssignPhysicalHostRequest(
    IReadOnlyList<Guid> HostIds,
    string? PhysicalHostName
);

public sealed record AssignPhysicalHostResultDto(int UpdatedCount, string? PhysicalHostName);

public static class HostGroupingHelper
{
    public static string ResolveEffectiveHostName(string? hostName, string? physicalHostName)
    {
        if (!string.IsNullOrWhiteSpace(physicalHostName))
        {
            return physicalHostName.Trim();
        }

        return string.IsNullOrWhiteSpace(hostName) ? "unknown-host" : hostName.Trim();
    }

    public static string NormalizeGroupKey(string? hostName, string? physicalHostName) =>
        ResolveEffectiveHostName(hostName, physicalHostName).ToLowerInvariant();
}
