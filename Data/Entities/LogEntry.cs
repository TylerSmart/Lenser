using App.Core.Observability;

namespace App.Data.Entities;

public sealed class LogEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ApplicationId { get; set; }

    public Application Application { get; set; } = null!;

    public Guid? HostNodeId { get; set; }

    public HostNode? HostNode { get; set; }

    public TelemetrySourceRole SourceRole { get; set; }

    public TelemetryLogLevel Level { get; set; }

    public string Category { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public string? MessageTemplate { get; set; }

    public string? PropertiesJson { get; set; }

    public string? TraceId { get; set; }

    public string? SpanId { get; set; }

    public string? AppVersion { get; set; }

    public DateTimeOffset Timestamp { get; set; }
}
