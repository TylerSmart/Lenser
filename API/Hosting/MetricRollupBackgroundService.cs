using App.Core.Observability;
using App.Core.Rollups;
using CoreSuppression = App.Core.Observability.LenserSuppressionScope;
using SdkSuppression = TylerSmart.Lenser.Protocol.LenserSuppressionScope;

namespace App.API.Hosting;

public sealed class MetricRollupBackgroundService(
    IServiceScopeFactory scopeFactory,
    ILogger<MetricRollupBackgroundService> logger
) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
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
                await rollupService.RefreshRollupsAsync(
                    now.AddMinutes(-10),
                    now.AddMinutes(1),
                    stoppingToken
                );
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
