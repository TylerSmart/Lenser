using App.Core.Observability;

namespace App.Data.Entities;

public sealed class HostNode : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? ApplicationId { get; set; }

    public Application? Application { get; set; }

    public string HostName { get; set; } = string.Empty;

    public string? PhysicalHostName { get; set; }

    public string InstanceId { get; set; } = string.Empty;

    public HostRole Role { get; set; } = HostRole.DotNetApi;

    public string? OsDescription { get; set; }

    public string? Architecture { get; set; }

    public string? CpuModel { get; set; }

    public int? LogicalCores { get; set; }

    public long? TotalMemoryMb { get; set; }

    public string? GpuSummaryJson { get; set; }

    public string? SdkVersion { get; set; }

    public DateTimeOffset? LastHeartbeatAt { get; set; }

    public bool IsOnline { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
