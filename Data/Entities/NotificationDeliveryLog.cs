using App.Core.Observability;

namespace App.Data.Entities;

public sealed class NotificationDeliveryLog
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ChannelId { get; set; }

    public NotificationChannel Channel { get; set; } = null!;

    public NotificationEventType EventType { get; set; }

    public string Subject { get; set; } = string.Empty;

    public string MessageBody { get; set; } = string.Empty;

    public bool Success { get; set; }

    public string? ResponseSummary { get; set; }

    public DateTimeOffset DeliveredAt { get; set; } = DateTimeOffset.UtcNow;
}
