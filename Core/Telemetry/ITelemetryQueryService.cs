using App.Core.Common;
using App.Core.Observability;

namespace App.Core.Telemetry;

public interface ITelemetryQueryService
{
    Task<ObservabilityOverviewDto> GetOverviewAsync(
        Guid? applicationId = null,
        ApplicationEnvironment? environment = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        CancellationToken cancellationToken = default
    );

    Task<PagedResultDto<InboundRequestSummaryDto>> SearchInboundRequestsAsync(
        InboundRequestQuery query,
        CancellationToken cancellationToken = default
    );

    Task<InboundRequestDetailDto?> GetInboundRequestByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<PagedResultDto<LogEntryDto>> SearchLogsAsync(
        LogEntryQuery query,
        CancellationToken cancellationToken = default
    );

    Task<PagedResultDto<TraceSummaryDto>> SearchTracesAsync(
        TraceSearchQuery query,
        CancellationToken cancellationToken = default
    );

    Task<TraceWaterfallDto?> GetTraceWaterfallAsync(
        string traceId,
        CancellationToken cancellationToken = default
    );
}
