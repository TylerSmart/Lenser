using App.Core.LiveTail;
using App.Core.Observability;
using Microsoft.AspNetCore.SignalR;
using CoreSuppression = App.Core.Observability.LenserSuppressionScope;
using SdkSuppression = TylerSmart.Lenser.Protocol.LenserSuppressionScope;

namespace App.API.Hubs;

public sealed class SignalRTelemetryStreamBroadcaster(IHubContext<TelemetryHub> hubContext)
    : ITelemetryStreamBroadcaster
{
    public async Task PublishBatchAsync(
        IReadOnlyList<LiveTelemetryEventDto> events,
        CancellationToken cancellationToken = default
    )
    {
        if (events.Count == 0)
        {
            return;
        }

        using var _1 = CoreSuppression.Begin();
        using var _2 = SdkSuppression.Begin();
        await hubContext.Clients.All.SendAsync("ReceiveTelemetryBatch", events, cancellationToken);
    }

    public async Task PublishDashboardRefreshSignalAsync(
        LiveDashboardRefreshSignalDto signal,
        CancellationToken cancellationToken = default
    )
    {
        using var _1 = CoreSuppression.Begin();
        using var _2 = SdkSuppression.Begin();
        await hubContext.Clients.All.SendAsync(
            "ReceiveDashboardRefreshSignal",
            signal,
            cancellationToken
        );
    }
}
