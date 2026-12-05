using System.ComponentModel;
using System.Security.Claims;
using App.Core.Applications;
using App.Core.Exceptions;
using App.Core.Observability;
using App.Core.Telemetry;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.Mcp;

[McpServerToolType]
public sealed class LenserMcpTools(
    IApplicationService applicationService,
    ITelemetryQueryService telemetryQueryService
)
{
    [McpServerTool(Name = "list_applications", ReadOnly = true)]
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

    [McpServerTool(Name = "get_application_health", ReadOnly = true)]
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

    [McpServerTool(Name = "search_logs", ReadOnly = true)]
    [Description("Search structured log entries across monitored applications.")]
    public Task<CallToolResult> SearchLogsAsync(
        [Description("Optional application ID filter")] Guid? applicationId = null,
        [Description("Optional minimum level: Trace, Debug, Information, Warning, Error, Critical")]
            TelemetryLogLevel? minLevel = null,
        [Description("Optional W3C TraceId filter")] string? traceId = null,
        [Description("Optional text search across message and category")] string? search = null,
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
                        MinLevel: minLevel,
                        TraceId: traceId,
                        Search: search,
                        Page: 1,
                        PageSize: Math.Clamp(pageSize, 1, 100)
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(Name = "search_inbound_requests", ReadOnly = true)]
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

    [McpServerTool(Name = "get_trace_waterfall", ReadOnly = true)]
    [Description(
        "Retrieve the full distributed W3C trace waterfall and correlated logs for a TraceId."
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
}
