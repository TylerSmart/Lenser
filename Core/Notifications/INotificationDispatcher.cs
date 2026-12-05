namespace App.Core.Notifications;

public interface INotificationDispatcher
{
    Task<NotificationTransportOutcome> DispatchAsync(
        NotificationDispatchCommand command,
        CancellationToken cancellationToken = default
    );
}
