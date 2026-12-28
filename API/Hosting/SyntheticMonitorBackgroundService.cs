using App.Core.Synthetics;
using CoreSuppression = App.Core.Observability.LenserSuppressionScope;
using SdkSuppression = TylerSmart.Lenser.Protocol.LenserSuppressionScope;

namespace App.API.Hosting;

public sealed class SyntheticMonitorBackgroundService(
    IServiceScopeFactory scopeFactory,
    ILogger<SyntheticMonitorBackgroundService> logger
) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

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
                var syntheticService =
                    scope.ServiceProvider.GetRequiredService<ISyntheticMonitorService>();
                await syntheticService.RunDueChecksAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Synthetic monitor background check cycle failed.");
            }
        }
    }
}
