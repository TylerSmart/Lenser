using App.Core.Common;
using App.Core.Observability;
using App.Core.Telemetry;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("telemetry")]
[Authorize]
public sealed class TelemetryController(ITelemetryQueryService telemetryQueryService)
    : ControllerBase
{
    [HttpGet("overview")]
    [ProducesResponseType(typeof(ObservabilityOverviewDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetOverview(
        [FromQuery] Guid? applicationId,
        [FromQuery] Guid[]? applicationIds,
        [FromQuery] ApplicationEnvironment? environment,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] int? windowMinutes,
        CancellationToken cancellationToken
    )
    {
        var resolvedTo = to;
        var resolvedFrom = from;
        if (!resolvedFrom.HasValue && windowMinutes is > 0)
        {
            var anchor = resolvedTo ?? DateTimeOffset.UtcNow;
            resolvedTo ??= anchor;
            resolvedFrom = anchor.AddMinutes(-windowMinutes.Value);
        }

        var overview = await telemetryQueryService.GetOverviewAsync(
            applicationId,
            environment,
            resolvedFrom,
            resolvedTo,
            applicationIds,
            cancellationToken
        );
        return Ok(overview);
    }

    [HttpGet("requests")]
    [ProducesResponseType(
        typeof(PagedResultDto<InboundRequestSummaryDto>),
        StatusCodes.Status200OK
    )]
    public async Task<IActionResult> SearchRequests(
        [FromQuery] InboundRequestQuery query,
        CancellationToken cancellationToken
    )
    {
        var result = await telemetryQueryService.SearchInboundRequestsAsync(
            query,
            cancellationToken
        );
        return Ok(result);
    }

    [HttpGet("requests/{id:guid}")]
    [ProducesResponseType(typeof(InboundRequestDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRequestById(Guid id, CancellationToken cancellationToken)
    {
        var detail = await telemetryQueryService.GetInboundRequestByIdAsync(id, cancellationToken);
        return detail is not null ? Ok(detail) : NotFound();
    }

    [HttpGet("logs")]
    [ProducesResponseType(typeof(PagedResultDto<LogEntryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchLogs(
        [FromQuery] LogEntryQuery query,
        CancellationToken cancellationToken
    )
    {
        var result = await telemetryQueryService.SearchLogsAsync(query, cancellationToken);
        return Ok(result);
    }

    [HttpGet("traces")]
    [ProducesResponseType(typeof(PagedResultDto<TraceSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchTraces(
        [FromQuery] TraceSearchQuery query,
        CancellationToken cancellationToken
    )
    {
        var result = await telemetryQueryService.SearchTracesAsync(query, cancellationToken);
        return Ok(result);
    }

    [HttpGet("traces/{traceId}")]
    [ProducesResponseType(typeof(TraceWaterfallDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTraceWaterfall(
        string traceId,
        CancellationToken cancellationToken
    )
    {
        var waterfall = await telemetryQueryService.GetTraceWaterfallAsync(
            traceId,
            cancellationToken
        );
        return waterfall is not null ? Ok(waterfall) : NotFound();
    }

    [HttpGet("timeseries")]
    [ProducesResponseType(typeof(TelemetryTimeSeriesDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTimeSeries(
        [FromQuery] Guid? applicationId,
        [FromQuery] Guid[]? applicationIds,
        [FromQuery] int windowMinutes = 60,
        [FromQuery] int? bucketMinutes = null,
        [FromQuery] ApplicationEnvironment? environment = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        CancellationToken cancellationToken = default
    )
    {
        var series = await telemetryQueryService.GetTimeSeriesAsync(
            applicationId,
            windowMinutes,
            applicationIds,
            bucketMinutes,
            cancellationToken,
            environment,
            from,
            to
        );
        return Ok(series);
    }

    [HttpGet("search")]
    [ProducesResponseType(typeof(GlobalSearchResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GlobalSearch(
        [FromQuery] string q = "",
        [FromQuery] int limit = 20,
        CancellationToken cancellationToken = default
    )
    {
        var result = await telemetryQueryService.GlobalSearchAsync(q, limit, cancellationToken);
        return Ok(result);
    }

    [HttpGet("endpoints")]
    [ProducesResponseType(typeof(PagedResultDto<EndpointPerformanceDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetEndpointLeaderboard(
        [FromQuery] EndpointPerformanceQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var result = await telemetryQueryService.GetEndpointLeaderboardAsync(
            query,
            cancellationToken
        );
        return Ok(result);
    }

    [HttpGet("releases")]
    [ProducesResponseType(typeof(IReadOnlyList<ApplicationReleaseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetReleases(
        [FromQuery] Guid? applicationId,
        [FromQuery] Guid[]? applicationIds,
        [FromQuery] ApplicationEnvironment? environment,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] int? windowMinutes,
        CancellationToken cancellationToken = default
    )
    {
        var resolvedTo = to;
        var resolvedFrom = from;
        if (!resolvedFrom.HasValue && windowMinutes is > 0)
        {
            var anchor = resolvedTo ?? DateTimeOffset.UtcNow;
            resolvedTo ??= anchor;
            resolvedFrom = anchor.AddMinutes(-windowMinutes.Value);
        }

        var result = await telemetryQueryService.GetReleasesAsync(
            applicationId,
            environment,
            resolvedFrom,
            resolvedTo,
            applicationIds,
            cancellationToken
        );
        return Ok(result);
    }
}
