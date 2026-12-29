using App.Core.Retention;
using CoreSuppression = App.Core.Observability.LenserSuppressionScope;
using SdkSuppression = TylerSmart.Lenser.Protocol.LenserSuppressionScope;

namespace App.API.Hosting;

public sealed class RetentionPurgeBackgroundService(IServiceScopeFactory scopeFactory)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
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
            catch
            {
                // Transient DB failure should not crash the worker
            }
        }
    }
}
