using App.Core.Observability;

namespace App.Core.Notifications;

public interface INotificationChannelService
{
    Task<IReadOnlyList<NotificationChannelDto>> GetChannelsAsync(
        CancellationToken cancellationToken = default
    );

    Task<NotificationChannelDto> CreateChannelAsync(
        CreateNotificationChannelRequest request,
        CancellationToken cancellationToken = default
    );

    Task<NotificationChannelDto> UpdateChannelAsync(
        Guid id,
        UpdateNotificationChannelRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteChannelAsync(Guid id, CancellationToken cancellationToken = default);

    Task<NotificationDispatchResultDto> SendTestNotificationAsync(
        Guid channelId,
        CancellationToken cancellationToken = default
    );

    Task<NotificationDispatchResultDto> SendDigestAsync(
        SendNotificationDigestRequest request,
        CancellationToken cancellationToken = default
    );

    Task<int> DispatchAlarmIncidentAsync(
        AlarmSeverity severity,
        string subject,
        string messageBody,
        CancellationToken cancellationToken = default
    );

    Task<int> DispatchAlarmIncidentResolvedAsync(
        AlarmSeverity severity,
        string subject,
        string messageBody,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<NotificationDeliveryLogDto>> GetDeliveryLogsAsync(
        Guid? channelId = null,
        int limit = 50,
        CancellationToken cancellationToken = default
    );
}
