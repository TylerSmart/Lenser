using App.Core.Retention;
using CoreSuppression = App.Core.Observability.LenserSuppressionScope;
using SdkSuppression = TylerSmart.Lenser.Protocol.LenserSuppressionScope;

namespace App.API.Hosting;

public sealed class RetentionPurgeBackgroundService(
    IServiceScopeFactory scopeFactory,
    ILogger<RetentionPurgeBackgroundService> logger,
    IRetentionPurgeSignal? purgeSignal = null
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextDelay = TimeSpan.FromMinutes(1);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (purgeSignal is not null)
                {
                    await purgeSignal.WaitForTriggerOrDelayAsync(nextDelay, stoppingToken);
                }
                else
                {
                    await Task.Delay(nextDelay, stoppingToken);
                }

                nextDelay = TimeSpan.FromHours(1);

                using var _1 = CoreSuppression.Begin();
                using var _2 = SdkSuppression.Begin();
                using var scope = scopeFactory.CreateScope();
                var retention = scope.ServiceProvider.GetRequiredService<IRetentionService>();
                await retention.PurgeExpiredAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Scheduled retention purge failed; will retry on next cycle."
                );
                nextDelay = TimeSpan.FromHours(1);
            }
        }
    }
}
