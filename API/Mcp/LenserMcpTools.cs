using System.ComponentModel;
using System.Security.Claims;
using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Exceptions;
using App.Core.Hosts;
using App.Core.Issues;
using App.Core.Observability;
using App.Core.Security;
using App.Core.Synthetics;
using App.Core.Telemetry;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.Mcp;

[McpServerToolType]
public sealed class LenserMcpTools(
    IApplicationService applicationService,
    ITelemetryQueryService telemetryQueryService,
    IIssueService issueService,
    IHostService hostService,
    IAlarmService alarmService,
    ISecurityRadarService securityRadarService,
    ISyntheticMonitorService syntheticMonitorService
)
{
    [McpServerTool(
        Name = "list_applications",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("List all monitored applications registered in Lenser with 24h health stats.")]
    public Task<CallToolResult> ListApplicationsAsync(
        [Description("Optional environment filter: Production, Staging, or Development")]
            ApplicationEnvironment? environment = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await applicationService.GetApplicationsAsync(environment, cancellationToken)
        );
    }

    [McpServerTool(
        Name = "get_application_health",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Get health summary and recent telemetry overview for an application.")]
    public Task<CallToolResult> GetApplicationHealthAsync(
        [Description("Application unique ID (Guid)")] Guid applicationId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var app =
                    await applicationService.GetApplicationByIdAsync(
                        applicationId,
                        cancellationToken
                    )
                    ?? throw new NotFoundException($"Application '{applicationId}' was not found.");
                var overview = await telemetryQueryService.GetOverviewAsync(
                    applicationId,
                    cancellationToken: cancellationToken
                );
                return new { application = app, overview };
            }
        );
    }

    [McpServerTool(
        Name = "list_exception_issues",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "List deduplicated exception issues with status, regression counts, and occurrence stats."
    )]
    public Task<CallToolResult> ListExceptionIssuesAsync(
        [Description("Optional application ID filter")] Guid? applicationId = null,
        [Description("Optional status filter: Open, Resolved, or Ignored")]
            ExceptionIssueStatus? status = null,
        [Description("When true, return only issues that regressed after resolution")]
            bool regressedOnly = false,
        [Description("Optional search term across exception type, title, or culprit")]
            string? search = null,
        [Description("Maximum results to return (1-100)")] int pageSize = 25,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await issueService.SearchIssuesAsync(
                    new IssueSearchQuery(
                        ApplicationId: applicationId,
                        Status: status,
                        RegressedOnly: regressedOnly,
                        Search: search,
                        Page: 1,
                        PageSize: Math.Clamp(pageSize, 1, 100)
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "get_exception_issue_detail",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Get full exception issue details including unminified TypeScript/.NET stack frames and breadcrumbs."
    )]
    public Task<CallToolResult> GetExceptionIssueDetailAsync(
        [Description("Exception issue unique ID (Guid)")] Guid issueId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await issueService.GetIssueDetailAsync(issueId, cancellationToken)
                ?? throw new NotFoundException($"Exception issue '{issueId}' was not found.")
        );
    }

    [McpServerTool(
        Name = "update_issue_status",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Update an exception issue status (Open, Resolved, Ignored) and optional ResolvedInVersion. Requires Operator or Admin role."
    )]
    public Task<CallToolResult> UpdateIssueStatusAsync(
        [Description("Exception issue unique ID (Guid)")] Guid issueId,
        [Description("Target status: Open, Resolved, or Ignored")] ExceptionIssueStatus status,
        [Description("Optional version string where the fix shipped")]
            string? resolvedInVersion = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                EnsureOperatorOrAdmin(user);
                return await issueService.UpdateIssueStatusAsync(
                    issueId,
                    new UpdateIssueStatusRequest(status, resolvedInVersion),
                    cancellationToken
                );
            }
        );
    }

    [McpServerTool(
        Name = "search_logs",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Search structured log entries across monitored applications.")]
    public Task<CallToolResult> SearchLogsAsync(
        [Description("Optional application ID filter")] Guid? applicationId = null,
        [Description("Optional minimum level: Trace, Debug, Information, Warning, Error, Critical")]
            TelemetryLogLevel? minLevel = null,
        [Description(
            "Optional source role filter: DotNetApi, AngularClient, BackgroundWorker, HostAgent"
        )]
            TelemetrySourceRole? sourceRole = null,
        [Description("Optional W3C TraceId filter")] string? traceId = null,
        [Description("Optional text search across message and category")] string? search = null,
        [Description("Optional ISO-8601 start timestamp")] DateTimeOffset? from = null,
        [Description("Optional ISO-8601 end timestamp")] DateTimeOffset? to = null,
        [Description("Maximum results to return (1-100)")] int pageSize = 25,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await telemetryQueryService.SearchLogsAsync(
                    new LogEntryQuery(
                        ApplicationId: applicationId,
                        From: from,
                        To: to,
                        MinLevel: minLevel,
                        SourceRole: sourceRole,
                        TraceId: traceId,
                        Search: search,
                        Page: 1,
                        PageSize: Math.Clamp(pageSize, 1, 100)
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "search_inbound_requests",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Search captured HTTP inbound request events across monitored applications.")]
    public Task<CallToolResult> SearchInboundRequestsAsync(
        [Description("Optional application ID filter")] Guid? applicationId = null,
        [Description("Optional status group filter: 2xx, 3xx, 4xx, 5xx")]
            string? statusGroup = null,
        [Description("Optional client IP filter")] string? clientIp = null,
        [Description("When true, return only requests with passive threat tags")]
            bool threatOnly = false,
        [Description("Optional search term across path, route, traceId, and IP")]
            string? search = null,
        [Description("Optional ISO-8601 start timestamp")] DateTimeOffset? from = null,
        [Description("Optional ISO-8601 end timestamp")] DateTimeOffset? to = null,
        [Description("Maximum results to return (1-100)")] int pageSize = 25,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await telemetryQueryService.SearchInboundRequestsAsync(
                    new InboundRequestQuery(
                        ApplicationId: applicationId,
                        From: from,
                        To: to,
                        StatusGroup: statusGroup,
                        ClientIp: clientIp,
                        ThreatOnly: threatOnly,
                        Search: search,
                        Page: 1,
                        PageSize: Math.Clamp(pageSize, 1, 100)
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "get_trace_waterfall",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Retrieve the full distributed W3C trace waterfall, N+1 SQL suspects, exceptions, and correlated logs for a TraceId."
    )]
    public Task<CallToolResult> GetTraceWaterfallAsync(
        [Description("W3C 32-hex TraceId")] string traceId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await telemetryQueryService.GetTraceWaterfallAsync(traceId, cancellationToken)
                ?? throw new NotFoundException($"Trace '{traceId}' was not found.")
        );
    }

    [McpServerTool(
        Name = "get_inbound_request_detail",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Get full captured details for an inbound HTTP request by ID, including User-Agent, redacted headers, query string, and sanitized request/response bodies."
    )]
    public Task<CallToolResult> GetInboundRequestDetailAsync(
        [Description("Inbound request event unique ID (Guid)")] Guid requestId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await telemetryQueryService.GetInboundRequestByIdAsync(requestId, cancellationToken)
                ?? throw new NotFoundException($"Inbound request '{requestId}' was not found.")
        );
    }

    [McpServerTool(
        Name = "search_traces",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Search distributed traces across monitored applications, optionally filtering to traces with inbound, dependency-span, or log errors."
    )]
    public Task<CallToolResult> SearchTracesAsync(
        [Description("Optional application ID filter")] Guid? applicationId = null,
        [Description(
            "When true, return only traces with >=400 status, failed dependency spans, or Error/Critical logs"
        )]
            bool errorsOnly = false,
        [Description("Optional minimum trace duration filter in milliseconds")]
            double? minDurationMs = null,
        [Description("Optional search term across path, route template, or traceId")]
            string? search = null,
        [Description(
            "Optional ISO-8601 start timestamp (defaults to 24 hours ago when from, to, and search are omitted)"
        )]
            DateTimeOffset? from = null,
        [Description("Optional ISO-8601 end timestamp")] DateTimeOffset? to = null,
        [Description("Maximum results to return (1-100)")] int pageSize = 25,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        var effectiveFrom =
            from is null && to is null && string.IsNullOrWhiteSpace(search)
                ? DateTimeOffset.UtcNow.AddHours(-24)
                : from;

        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await telemetryQueryService.SearchTracesAsync(
                    new TraceSearchQuery(
                        ApplicationId: applicationId,
                        From: effectiveFrom,
                        To: to,
                        ErrorsOnly: errorsOnly,
                        MinDurationMs: minDurationMs,
                        Search: search,
                        Page: 1,
                        PageSize: Math.Clamp(pageSize, 1, 100)
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "get_host_metrics",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Retrieve CPU, RAM, container cgroup, .NET GC, Disk, and GPU telemetry across monitored hosts or for a specific host ID."
    )]
    public Task<CallToolResult> GetHostMetricsAsync(
        [Description("Optional host node ID (Guid) for detailed metrics history")]
            Guid? hostId = null,
        [Description("Optional application ID filter")] Guid? applicationId = null,
        [Description("Metric history window in minutes when hostId is provided (default 60)")]
            int windowMinutes = 60,
        [Description(
            "Optional metric bucket granularity in minutes (1, 5, 15, 60, 360, 1440) when hostId is provided"
        )]
            int? bucketMinutes = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                if (hostId.HasValue)
                {
                    return (object)(
                        await hostService.GetHostDetailAsync(
                            hostId.Value,
                            windowMinutes,
                            bucketMinutes,
                            cancellationToken
                        ) ?? throw new NotFoundException($"Host '{hostId}' was not found.")
                    );
                }

                return await hostService.GetHostsAsync(
                    applicationId,
                    onlineOnly: false,
                    cancellationToken: cancellationToken
                );
            }
        );
    }

    [McpServerTool(
        Name = "list_alarm_incidents",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "List triggered, acknowledged, and resolved alarm incidents with severity and evidence details."
    )]
    public Task<CallToolResult> ListAlarmIncidentsAsync(
        [Description("Optional application ID filter")] Guid? applicationId = null,
        [Description("Optional status filter: Triggered, Acknowledged, or Resolved")]
            AlarmIncidentStatus? status = null,
        [Description("Optional minimum severity filter: Info, Warning, or Critical")]
            AlarmSeverity? severity = null,
        [Description("Maximum results to return (1-100)")] int pageSize = 25,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await alarmService.SearchIncidentsAsync(
                    new AlarmIncidentQuery(
                        ApplicationId: applicationId,
                        Status: status,
                        Severity: severity,
                        Page: 1,
                        PageSize: Math.Clamp(pageSize, 1, 100)
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "get_security_radar",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Get passive Security Radar threat probe counts, offending IPs, targeted paths, and recent threat requests."
    )]
    public Task<CallToolResult> GetSecurityRadarAsync(
        [Description("Optional application ID filter")] Guid? applicationId = null,
        [Description("Lookback window in minutes (default 1440 = 24h)")] int windowMinutes = 1440,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await securityRadarService.GetRadarOverviewAsync(
                    applicationId,
                    Math.Clamp(windowMinutes, 5, 43200),
                    cancellationToken: cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "get_application_timeseries",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Get rolled-up request throughput, HTTP errors, P50/P95/P99 latency, CPU/RAM/GC, and Core Web Vitals time-series buckets."
    )]
    public Task<CallToolResult> GetApplicationTimeseriesAsync(
        [Description("Optional application ID filter")] Guid? applicationId = null,
        [Description("Window in minutes (default 60)")] int windowMinutes = 60,
        [Description("Optional bucket granularity in minutes (1, 5, 15, 60, 360, 1440)")]
            int? bucketMinutes = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await telemetryQueryService.GetTimeSeriesAsync(
                    applicationId,
                    Math.Clamp(windowMinutes, 5, 43200),
                    bucketMinutes: bucketMinutes,
                    cancellationToken: cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "get_endpoint_leaderboard",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Get slowest and highest-impact HTTP endpoints ranked by impact, p95 latency, errors, or volume."
    )]
    public Task<CallToolResult> GetEndpointLeaderboardAsync(
        [Description("Optional application ID filter")] Guid? applicationId = null,
        [Description("Sort order: impact (default), p95, errors, or volume")] string? sortBy = null,
        [Description("Optional ISO-8601 start timestamp")] DateTimeOffset? from = null,
        [Description("Optional ISO-8601 end timestamp")] DateTimeOffset? to = null,
        [Description("Maximum results to return (1-50)")] int pageSize = 20,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await telemetryQueryService.GetEndpointLeaderboardAsync(
                    new EndpointPerformanceQuery(
                        ApplicationId: applicationId,
                        From: from,
                        To: to,
                        SortBy: sortBy,
                        Page: 1,
                        PageSize: Math.Clamp(pageSize, 1, 50)
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "list_synthetic_monitors",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "List synthetic HTTP/TCP uptime monitors with status, latency, 24h uptime percentage, and TLS certificate expiry."
    )]
    public Task<CallToolResult> ListSyntheticMonitorsAsync(
        [Description("Optional linked application ID filter")] Guid? applicationId = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await syntheticMonitorService.GetMonitorsAsync(
                    applicationId,
                    cancellationToken: cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "acknowledge_alarm_incident",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Acknowledge an active alarm incident by ID. Requires Operator or Admin role.")]
    public Task<CallToolResult> AcknowledgeAlarmIncidentAsync(
        [Description("Alarm incident unique ID (Guid)")] Guid incidentId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                EnsureOperatorOrAdmin(user);
                return await alarmService.AcknowledgeIncidentAsync(incidentId, cancellationToken);
            }
        );
    }

    [McpServerTool(
        Name = "resolve_alarm_incident",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Resolve an alarm incident by ID. Requires Operator or Admin role.")]
    public Task<CallToolResult> ResolveAlarmIncidentAsync(
        [Description("Alarm incident unique ID (Guid)")] Guid incidentId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                EnsureOperatorOrAdmin(user);
                return await alarmService.ResolveIncidentAsync(incidentId, cancellationToken);
            }
        );
    }

    private static void EnsureOperatorOrAdmin(ClaimsPrincipal? user)
    {
        if (user is null)
        {
            return;
        }

        var roleClaims = user.FindAll(ClaimTypes.Role)
            .Concat(user.FindAll("role"))
            .Select(c => c.Value)
            .ToList();

        if (roleClaims.Count == 0)
        {
            throw new ForbiddenException("Operator or Admin role is required for this MCP tool.");
        }

        var isAllowed = roleClaims.Any(r =>
            string.Equals(r, AppRoles.User, StringComparison.OrdinalIgnoreCase)
            || string.Equals(r, AppRoles.Admin, StringComparison.OrdinalIgnoreCase)
        );

        if (!isAllowed)
        {
            throw new ForbiddenException("Operator or Admin role is required for this MCP tool.");
        }
    }
}
