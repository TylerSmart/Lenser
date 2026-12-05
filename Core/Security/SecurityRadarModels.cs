using App.Core.Telemetry;

namespace App.Core.Security;

public sealed record SecurityTagBreakdownDto(string TagName, long Count);

public sealed record SecurityOffendingIpDto(
    string ClientIp,
    long ProbeCount,
    long AuthFailureCount,
    IReadOnlyList<string> ThreatTags,
    DateTimeOffset LastSeenAt,
    string SamplePath,
    string? SampleTraceId
);

public sealed record SecurityTargetedPathDto(
    string Path,
    long HitCount,
    int LastStatusCode,
    IReadOnlyList<string> ThreatTags
);

public sealed record SecurityRadarOverviewDto(
    int WindowMinutes,
    long TotalThreatEvents,
    long ExploitProbeEvents,
    long AuthFailureEvents,
    int DistinctOffendingIps,
    IReadOnlyList<SecurityTagBreakdownDto> TagBreakdown,
    IReadOnlyList<SecurityOffendingIpDto> TopOffendingIps,
    IReadOnlyList<SecurityTargetedPathDto> TargetedPaths,
    IReadOnlyList<InboundRequestSummaryDto> RecentThreatRequests
);
