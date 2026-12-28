using App.Core.LiveTail;
using App.Core.Observability;
using App.Core.Rollups;
using CoreSuppression = App.Core.Observability.LenserSuppressionScope;
using SdkSuppression = TylerSmart.Lenser.Protocol.LenserSuppressionScope;

namespace App.API.Hosting;

public sealed class MetricRollupBackgroundService(
    IServiceScopeFactory scopeFactory,
    ITelemetryStreamBroadcaster broadcaster,
    ILogger<MetricRollupBackgroundService> logger
) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var isFirstCycle = true;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, stoppingToken);
                using var _1 = CoreSuppression.Begin();
                using var _2 = SdkSuppression.Begin();

                using var scope = scopeFactory.CreateScope();
                var rollupService =
                    scope.ServiceProvider.GetRequiredService<IMetricRollupService>();
                var now = DateTimeOffset.UtcNow;
                var lookback = isFirstCycle ? TimeSpan.FromHours(2) : TimeSpan.FromMinutes(10);
                var updated = await rollupService.RefreshRollupsAsync(
                    now - lookback,
                    now.AddMinutes(1),
                    stoppingToken
                );
                isFirstCycle = false;

                if (updated > 0)
                {
                    try
                    {
                        await broadcaster.PublishDashboardRefreshSignalAsync(
                            new LiveDashboardRefreshSignalDto(null, now),
                            stoppingToken
                        );
                    }
                    catch
                    {
                        // Live dashboard signal failures must never crash background rollup aggregation
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Metric rollup background aggregation cycle failed.");
            }
        }
    }
}
