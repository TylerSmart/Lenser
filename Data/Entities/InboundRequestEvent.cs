using App.Core.Observability;

namespace App.Data.Entities;

public sealed class InboundRequestEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string TraceId { get; set; } = string.Empty;

    public string SpanId { get; set; } = string.Empty;

    public string? ParentSpanId { get; set; }

    public Guid ApplicationId { get; set; }

    public Application Application { get; set; } = null!;

    public Guid? HostNodeId { get; set; }

    public HostNode? HostNode { get; set; }

    public DateTimeOffset Timestamp { get; set; }

    public string Method { get; set; } = string.Empty;

    public string? RouteTemplate { get; set; }

    public string Path { get; set; } = string.Empty;

    public string? QueryString { get; set; }

    public int StatusCode { get; set; }

    public double DurationMs { get; set; }

    public string? ClientIp { get; set; }

    public string? UserAgent { get; set; }

    public string? AuthenticatedUserId { get; set; }

    public string? RequestHeadersJson { get; set; }

    public string? ResponseHeadersJson { get; set; }

    public string? RequestBody { get; set; }

    public string? ResponseBody { get; set; }

    public long? RequestSizeBytes { get; set; }

    public long? ResponseSizeBytes { get; set; }

    public bool IsBodyTruncated { get; set; }

    public ThreatTagFlags ThreatTags { get; set; } = ThreatTagFlags.None;

    public string? AppVersion { get; set; }
}
