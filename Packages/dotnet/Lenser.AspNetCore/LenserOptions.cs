using TylerSmart.Lenser.Protocol;

namespace TylerSmart.Lenser.AspNetCore;

public sealed class LenserOptions
{
    public const string SectionName = "Lenser";

    public string? Endpoint { get; set; }

    public string? IngestionKey { get; set; }

    public string? AppVersion { get; set; }

    public string? HostName { get; set; }

    public string? InstanceId { get; set; }

    public bool CaptureRequestBodies { get; set; } = true;

    public bool CaptureErrorResponseBodies { get; set; } = true;

    public int MaxBodyChars { get; set; } = LenserRedactor.MaxBodyChars;

    public bool EnableBrowserRelay { get; set; } = true;

    public string BrowserRelayPath { get; set; } = "/api/_lenser/ingest";

    public int QueueCapacity { get; set; } = 2000;

    public int BatchSize { get; set; } = 50;

    public int FlushIntervalMs { get; set; } = 1000;

    public bool EnableHardwareMetrics { get; set; } = true;

    public int MetricsSampleIntervalSeconds { get; set; } = 15;

    public bool UseCustomTransport { get; set; }

    public List<string> IncludedPathPrefixes { get; set; } = ["/api/"];

    public bool CaptureThreatProbesOutsideIncludedPaths { get; set; } = true;

    public List<string> AllowedBrowserRelayOrigins { get; set; } = [];

    public List<string> ExcludedPathPrefixes { get; set; } =
    [
        "/api/ingest",
        "/api/_lenser",
        "/api/hubs",
        "/api/openapi",
        "/api/scalar",
        "/version",
        "/favicon",
        "/icons",
        "/assets",
    ];

    public bool IsConfigured =>
        UseCustomTransport
        || (!string.IsNullOrWhiteSpace(Endpoint) && !string.IsNullOrWhiteSpace(IngestionKey));
}
