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
    TelemetryLogLevel? LogLevel = null
);
