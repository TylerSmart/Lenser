using System.ComponentModel.DataAnnotations;
using App.Core.Observability;

namespace App.Core.Notifications;

public sealed record NotificationChannelDto(
    Guid Id,
    string Name,
    NotificationChannelType ChannelType,
    bool IsEnabled,
    string? EndpointUrl,
    bool HasAccessTokenOrKey,
    string? RecipientOrUserKey,
    string? SmtpHost,
    int? SmtpPort,
    string? SmtpUsername,
    string? SmtpFromAddress,
    bool SmtpUseSsl,
    AlarmSeverity MinSeverity,
    bool EnableScheduledDigest,
    DayOfWeek DigestDayOfWeek,
    int DigestHourUtc,
    DateTimeOffset? LastTriggeredAt,
    string? LastDeliveryStatus,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt
);

public sealed record CreateNotificationChannelRequest(
    [Required, MaxLength(150)] string Name,
    NotificationChannelType ChannelType = NotificationChannelType.Ntfy,
    bool IsEnabled = true,
    [MaxLength(1000)] string? EndpointUrl = null,
    [MaxLength(500)] string? AccessTokenOrKey = null,
    [MaxLength(320)] string? RecipientOrUserKey = null,
    [MaxLength(255)] string? SmtpHost = null,
    [Range(1, 65535)] int? SmtpPort = 587,
    [MaxLength(255)] string? SmtpUsername = null,
    [MaxLength(320)] string? SmtpFromAddress = null,
    bool SmtpUseSsl = true,
    AlarmSeverity MinSeverity = AlarmSeverity.Warning,
    bool EnableScheduledDigest = true,
    DayOfWeek DigestDayOfWeek = DayOfWeek.Sunday,
    [Range(0, 23)] int DigestHourUtc = 9
);

public sealed record UpdateNotificationChannelRequest(
    [Required, MaxLength(150)] string Name,
    NotificationChannelType ChannelType = NotificationChannelType.Ntfy,
    bool IsEnabled = true,
    [MaxLength(1000)] string? EndpointUrl = null,
    [MaxLength(500)] string? AccessTokenOrKey = null,
    bool ClearAccessTokenOrKey = false,
    [MaxLength(320)] string? RecipientOrUserKey = null,
    [MaxLength(255)] string? SmtpHost = null,
    [Range(1, 65535)] int? SmtpPort = 587,
    [MaxLength(255)] string? SmtpUsername = null,
    [MaxLength(320)] string? SmtpFromAddress = null,
    bool SmtpUseSsl = true,
    AlarmSeverity MinSeverity = AlarmSeverity.Warning,
    bool EnableScheduledDigest = true,
    DayOfWeek DigestDayOfWeek = DayOfWeek.Sunday,
    [Range(0, 23)] int DigestHourUtc = 9
);

public sealed record SendNotificationDigestRequest(
    Guid? ChannelId = null,
    [Range(1, 720)] int WindowHours = 24
);

public sealed record NotificationDeliveryLogDto(
    Guid Id,
    Guid ChannelId,
    string ChannelName,
    NotificationChannelType ChannelType,
    NotificationEventType EventType,
    string Subject,
    string MessageBody,
    bool Success,
    string? ResponseSummary,
    DateTimeOffset DeliveredAt
);

public sealed record NotificationDispatchResultDto(
    int ChannelsTargeted,
    int SuccessCount,
    int FailureCount,
    string Subject,
    string BodyPreview,
    IReadOnlyList<NotificationDeliveryLogDto> Deliveries
);

public sealed record NotificationDispatchCommand(
    NotificationChannelType ChannelType,
    string ChannelName,
    string? EndpointUrl,
    string? AccessTokenOrKey,
    string? RecipientOrUserKey,
    string? SmtpHost,
    int? SmtpPort,
    string? SmtpUsername,
    string? SmtpFromAddress,
    bool SmtpUseSsl,
    string Subject,
    string MessageBody,
    AlarmSeverity Severity = AlarmSeverity.Warning
);

public sealed record NotificationTransportOutcome(bool Success, string ResponseSummary);
