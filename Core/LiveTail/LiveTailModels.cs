using App.Core.Hosts;
using App.Core.Observability;

namespace App.Core.LiveTail;

public enum LiveTelemetryEventKind
{
    Log = 0,
    Request = 1,
    Exception = 2,
    HostMetric = 3,
    Alarm = 4,
}

public sealed record LiveHostMetricUpdateDto(
    HostNodeSummaryDto Summary,
    HostMetricPointDto Point,
    long? Gen0Collections,
    long? Gen1Collections,
    long? Gen2Collections,
    IReadOnlyList<GpuDeviceDto> Gpus
);

public sealed record LiveTelemetryEventDto(
    string Id,
    LiveTelemetryEventKind Kind,
    Guid? ApplicationId,
    string ApplicationName,
    DateTimeOffset Timestamp,
    string Severity,
    string Title,
    string Summary,
    string? TraceId = null,
    Guid? IssueId = null,
    Guid? HostNodeId = null,
    Guid? IncidentId = null,
    TelemetryLogLevel? LogLevel = null,
    LiveHostMetricUpdateDto? HostMetric = null
);

public sealed record LiveDashboardRefreshSignalDto(
    Guid? ApplicationId,
    DateTimeOffset Timestamp,
    bool AffectsBadgeCounts = false
);
