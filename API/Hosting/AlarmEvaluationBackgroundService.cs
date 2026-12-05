using App.Core.Alarms;
using CoreSuppression = App.Core.Observability.LenserSuppressionScope;
using SdkSuppression = TylerSmart.Lenser.Protocol.LenserSuppressionScope;

namespace App.API.Hosting;

public sealed class AlarmEvaluationBackgroundService(
    IServiceScopeFactory scopeFactory,
    ILogger<AlarmEvaluationBackgroundService> logger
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
                var alarmService = scope.ServiceProvider.GetRequiredService<IAlarmService>();
                await alarmService.EvaluateRulesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Alarm rule background evaluation cycle failed.");
            }
        }
    }
}
