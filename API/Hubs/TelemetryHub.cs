using App.Core.Observability;
using App.Core.Telemetry;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using CoreSuppression = App.Core.Observability.LenserSuppressionScope;
using SdkSuppression = TylerSmart.Lenser.Protocol.LenserSuppressionScope;

namespace App.API.Hubs;

[Authorize]
public sealed class TelemetryHub(ITelemetryQueryService telemetryQueryService) : Hub
{
    public async Task<DashboardLiveSnapshotDto> GetDashboardSnapshot(
        Guid[]? applicationIds = null,
        ApplicationEnvironment? environment = null,
        int windowMinutes = 1440,
        int? bucketMinutes = null
    )
    {
        using var _1 = CoreSuppression.Begin();
        using var _2 = SdkSuppression.Begin();

        var clampedWindow = Math.Clamp(windowMinutes, 5, 60 * 24 * 90);
        var now = DateTimeOffset.UtcNow;
        var from = now.AddMinutes(-clampedWindow);

        // Execute sequentially on the scoped AppDbContext (never Task.WhenAll on EF DbContext).
        var overview = await telemetryQueryService.GetOverviewAsync(
            applicationId: null,
            environment: environment,
            from: from,
            to: now,
            applicationIds: applicationIds,
            cancellationToken: Context.ConnectionAborted
        );
        var timeSeries = await telemetryQueryService.GetTimeSeriesAsync(
            applicationId: null,
            windowMinutes: clampedWindow,
            applicationIds: applicationIds,
            bucketMinutes: bucketMinutes,
            cancellationToken: Context.ConnectionAborted,
            environment: environment
        );

        return new DashboardLiveSnapshotDto(overview, timeSeries);
    }
}
