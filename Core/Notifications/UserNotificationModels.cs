using System.ComponentModel.DataAnnotations;
using App.Core.Push;

namespace App.Core.Notifications;

public enum NotificationType
{
    General = 0,
    AlarmCritical = 1,
    AlarmWarning = 2,
    AlarmInfo = 3,
    ObservabilityDigest = 4,
}

public sealed record UserNotificationDto(
    Guid Id,
    NotificationType Type,
    string Title,
    string Body,
    string? ActionUrl,
    bool IsRead,
    DateTimeOffset? ReadAt,
    DateTimeOffset CreatedAt
);

public sealed record NotificationFeedDto(int UnreadCount, IReadOnlyList<UserNotificationDto> Items);

public sealed record UserNotificationPreferenceDto(
    bool NotifyOnGeneral,
    bool NotifyOnAlarmCritical,
    bool NotifyOnAlarmWarning,
    bool NotifyOnAlarmInfo,
    bool NotifyOnDigest,
    bool EnableWebPush,
    int? QuietHoursStartUtc,
    int? QuietHoursEndUtc,
    string? TimeZoneId = null
);

public sealed record UpdateNotificationPreferencesRequest(
    bool NotifyOnGeneral = true,
    bool NotifyOnAlarmCritical = true,
    bool NotifyOnAlarmWarning = true,
    bool NotifyOnAlarmInfo = true,
    bool NotifyOnDigest = true,
    bool EnableWebPush = true,
    [Range(0, 23)] int? QuietHoursStartUtc = null,
    [Range(0, 23)] int? QuietHoursEndUtc = null,
    [MaxLength(100)] string? TimeZoneId = null
);

public sealed record SyncTimeZoneRequest([Required, MaxLength(100)] string TimeZoneId);

public sealed record CreateNotificationInput(
    Guid UserId,
    NotificationType Type,
    string Title,
    string Body,
    string? ActionUrl = null,
    string? DeduplicationKey = null,
    bool BridgeToWebPush = true,
    string? PushTag = null,
    PushNotificationUrgency Urgency = PushNotificationUrgency.Normal
);

public sealed record BroadcastNotificationInput(
    NotificationType Type,
    string Title,
    string Body,
    string? ActionUrl = null,
    string? DeduplicationKey = null,
    bool BridgeToWebPush = true,
    string? PushTag = null,
    PushNotificationUrgency Urgency = PushNotificationUrgency.Normal
);
