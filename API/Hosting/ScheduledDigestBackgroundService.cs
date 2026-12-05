using App.Core.Notifications;
using App.Data;
using Microsoft.EntityFrameworkCore;
using CoreSuppression = App.Core.Observability.LenserSuppressionScope;
using SdkSuppression = TylerSmart.Lenser.Protocol.LenserSuppressionScope;

namespace App.API.Hosting;

public sealed class ScheduledDigestBackgroundService(
    IServiceScopeFactory scopeFactory,
    ILogger<ScheduledDigestBackgroundService> logger
) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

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
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var channelService =
                    scope.ServiceProvider.GetRequiredService<INotificationChannelService>();

                var now = DateTimeOffset.UtcNow;
                var cutoff = now.AddHours(-20);
                var dueChannelIds = await db
                    .NotificationChannels.AsNoTracking()
                    .Where(c =>
                        c.IsEnabled
                        && c.EnableScheduledDigest
                        && c.DigestDayOfWeek == now.DayOfWeek
                        && c.DigestHourUtc == now.Hour
                        && (c.LastTriggeredAt == null || c.LastTriggeredAt < cutoff)
                    )
                    .Select(c => c.Id)
                    .ToListAsync(stoppingToken);

                foreach (var channelId in dueChannelIds)
                {
                    await channelService.SendDigestAsync(
                        new SendNotificationDigestRequest(ChannelId: channelId, WindowHours: 24),
                        stoppingToken
                    );
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Scheduled notification digest check failed.");
            }
        }
    }
}
