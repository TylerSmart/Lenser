using App.Core.Exceptions;
using App.Core.Hosts;
using App.Core.Notifications;
using App.Core.Observability;
using App.Core.Push;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class NotificationChannelService(
    AppDbContext dbContext,
    INotificationDispatcher dispatcher,
    IPushNotificationService? pushNotificationService = null,
    INotificationService? notificationService = null
) : INotificationChannelService
{
    public async Task<IReadOnlyList<NotificationChannelDto>> GetChannelsAsync(
        CancellationToken cancellationToken = default
    )
    {
        var items = await dbContext
            .NotificationChannels.AsNoTracking()
            .OrderBy(c => c.Name)
            .ToListAsync(cancellationToken);

        return items.Select(ToDto).ToList();
    }

    public async Task<NotificationChannelDto> CreateChannelAsync(
        CreateNotificationChannelRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ValidateChannelFields(
            request.Name,
            request.ChannelType,
            request.EndpointUrl,
            request.AccessTokenOrKey,
            request.RecipientOrUserKey,
            request.SmtpHost
        );

        var entity = new NotificationChannel
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            ChannelType = request.ChannelType,
            IsEnabled = request.IsEnabled,
            EndpointUrl = TrimOrNull(request.EndpointUrl),
            AccessTokenOrKey = TrimOrNull(request.AccessTokenOrKey),
            RecipientOrUserKey = TrimOrNull(request.RecipientOrUserKey),
            SmtpHost = TrimOrNull(request.SmtpHost),
            SmtpPort = request.SmtpPort ?? 587,
            SmtpUsername = TrimOrNull(request.SmtpUsername),
            SmtpFromAddress = TrimOrNull(request.SmtpFromAddress),
            SmtpUseSsl = request.SmtpUseSsl,
            MinSeverity = request.MinSeverity,
            EnableScheduledDigest = request.EnableScheduledDigest,
            DigestDayOfWeek = request.DigestDayOfWeek,
            DigestHourUtc = Math.Clamp(request.DigestHourUtc, 0, 23),
        };

        dbContext.NotificationChannels.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<NotificationChannelDto> UpdateChannelAsync(
        Guid id,
        UpdateNotificationChannelRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var entity =
            await dbContext.NotificationChannels.FirstOrDefaultAsync(
                c => c.Id == id,
                cancellationToken
            ) ?? throw new NotFoundException($"Notification channel '{id}' was not found.");

        var effectiveToken = request.ClearAccessTokenOrKey
            ? null
            : (
                !string.IsNullOrWhiteSpace(request.AccessTokenOrKey)
                    ? request.AccessTokenOrKey.Trim()
                    : entity.AccessTokenOrKey
            );

        ValidateChannelFields(
            request.Name,
            request.ChannelType,
            request.EndpointUrl,
            effectiveToken,
            request.RecipientOrUserKey,
            request.SmtpHost
        );

        entity.Name = request.Name.Trim();
        entity.ChannelType = request.ChannelType;
        entity.IsEnabled = request.IsEnabled;
        entity.EndpointUrl = TrimOrNull(request.EndpointUrl);
        entity.AccessTokenOrKey = effectiveToken;
        entity.RecipientOrUserKey = TrimOrNull(request.RecipientOrUserKey);
        entity.SmtpHost = TrimOrNull(request.SmtpHost);
        entity.SmtpPort = request.SmtpPort ?? 587;
        entity.SmtpUsername = TrimOrNull(request.SmtpUsername);
        entity.SmtpFromAddress = TrimOrNull(request.SmtpFromAddress);
        entity.SmtpUseSsl = request.SmtpUseSsl;
        entity.MinSeverity = request.MinSeverity;
        entity.EnableScheduledDigest = request.EnableScheduledDigest;
        entity.DigestDayOfWeek = request.DigestDayOfWeek;
        entity.DigestHourUtc = Math.Clamp(request.DigestHourUtc, 0, 23);

        await dbContext.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<bool> DeleteChannelAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.NotificationChannels.FirstOrDefaultAsync(
            c => c.Id == id,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        dbContext.NotificationChannels.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<NotificationDispatchResultDto> SendTestNotificationAsync(
        Guid channelId,
        CancellationToken cancellationToken = default
    )
    {
        var channel =
            await dbContext.NotificationChannels.FirstOrDefaultAsync(
                c => c.Id == channelId,
                cancellationToken
            ) ?? throw new NotFoundException($"Notification channel '{channelId}' was not found.");

        const string subject = "Lenser Test Notification";
        var body =
            $"Test alert verified for channel '{channel.Name}' ({channel.ChannelType}) at {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss} UTC.";

        var log = await DispatchSingleAsync(
            channel,
            NotificationEventType.TestNotification,
            AlarmSeverity.Info,
            subject,
            body,
            cancellationToken
        );

        await dbContext.SaveChangesAsync(cancellationToken);
        return new NotificationDispatchResultDto(
            1,
            log.Success ? 1 : 0,
            log.Success ? 0 : 1,
            subject,
            body,
            [ToDeliveryDto(log, channel)]
        );
    }

    public async Task<NotificationDispatchResultDto> SendDigestAsync(
        SendNotificationDigestRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var channelsQuery = dbContext.NotificationChannels.Where(c => c.IsEnabled);
        if (request.ChannelId.HasValue)
        {
            channelsQuery = channelsQuery.Where(c => c.Id == request.ChannelId.Value);
        }
        else
        {
            channelsQuery = channelsQuery.Where(c => c.EnableScheduledDigest);
        }

        var targets = await channelsQuery.ToListAsync(cancellationToken);

        var since = DateTimeOffset.UtcNow.AddHours(-Math.Clamp(request.WindowHours, 1, 720));
        var totalApps = await dbContext.Applications.CountAsync(cancellationToken);
        var onlineCutoff = DateTimeOffset.UtcNow.AddMinutes(-2);
        var onlineHostNodes = await dbContext
            .HostNodes.AsNoTracking()
            .Where(h => h.LastHeartbeatAt >= onlineCutoff)
            .Select(h => new { h.HostName, h.PhysicalHostName })
            .ToListAsync(cancellationToken);
        var onlineHosts = onlineHostNodes
            .Select(h => HostGroupingHelper.NormalizeGroupKey(h.HostName, h.PhysicalHostName))
            .Distinct(StringComparer.Ordinal)
            .Count();
        var totalReqs = await dbContext.InboundRequestEvents.LongCountAsync(
            r => r.Timestamp >= since,
            cancellationToken
        );
        var errors5xx = await dbContext.InboundRequestEvents.LongCountAsync(
            r => r.Timestamp >= since && r.StatusCode >= 500,
            cancellationToken
        );
        var openIssues = await dbContext.ExceptionIssues.CountAsync(
            i => i.Status == ExceptionIssueStatus.Open,
            cancellationToken
        );
        var activeIncidents = await dbContext.AlarmIncidents.CountAsync(
            i => i.Status != AlarmIncidentStatus.Resolved,
            cancellationToken
        );

        var subject = $"Lenser Health Digest ({request.WindowHours}h)";
        var body =
            $"Apps: {totalApps} | Online Hosts: {onlineHosts} | Requests: {totalReqs} (5xx: {errors5xx}) | Open Issues: {openIssues} | Active Alarms: {activeIncidents}";

        var deliveries = new List<NotificationDeliveryLogDto>(targets.Count);
        var ok = 0;
        var fail = 0;

        foreach (var ch in targets)
        {
            var log = await DispatchSingleAsync(
                ch,
                NotificationEventType.ScheduledDigest,
                AlarmSeverity.Info,
                subject,
                body,
                cancellationToken
            );
            if (log.Success)
            {
                ok++;
            }
            else
            {
                fail++;
            }
            deliveries.Add(ToDeliveryDto(log, ch));
        }

        if (targets.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        if (!request.ChannelId.HasValue)
        {
            if (notificationService is not null)
            {
                try
                {
                    await notificationService.NotifyAllUsersAsync(
                        new BroadcastNotificationInput(
                            NotificationType.ObservabilityDigest,
                            subject,
                            TruncateForPush(body, 220),
                            ActionUrl: "/alarms",
                            DeduplicationKey: null,
                            BridgeToWebPush: true,
                            PushTag: "lenser-digest",
                            Urgency: PushNotificationUrgency.Low
                        ),
                        cancellationToken
                    );
                }
                catch
                {
                    // Push delivery failures must not fail digest dispatch
                }
            }
            else if (pushNotificationService is not null)
            {
                try
                {
                    await pushNotificationService.SendToAllSubscribedUsersAsync(
                        new PushNotificationMessage(
                            Title: subject,
                            Body: TruncateForPush(body, 220),
                            Url: "/alarms",
                            Tag: "lenser-digest",
                            Urgency: PushNotificationUrgency.Low
                        ),
                        cancellationToken
                    );
                }
                catch
                {
                    // Push delivery failures must not fail digest dispatch
                }
            }
        }

        return new NotificationDispatchResultDto(
            targets.Count,
            ok,
            fail,
            subject,
            body,
            deliveries
        );
    }

    public async Task<int> DispatchAlarmIncidentAsync(
        AlarmSeverity severity,
        string subject,
        string messageBody,
        CancellationToken cancellationToken = default
    )
    {
        return await DispatchAlarmEventAsync(
            NotificationEventType.AlarmIncidentTriggered,
            severity,
            subject,
            messageBody,
            cancellationToken
        );
    }

    public async Task<int> DispatchAlarmIncidentResolvedAsync(
        AlarmSeverity severity,
        string subject,
        string messageBody,
        CancellationToken cancellationToken = default
    )
    {
        return await DispatchAlarmEventAsync(
            NotificationEventType.AlarmIncidentResolved,
            severity,
            subject,
            messageBody,
            cancellationToken
        );
    }

    private async Task<int> DispatchAlarmEventAsync(
        NotificationEventType eventType,
        AlarmSeverity severity,
        string subject,
        string messageBody,
        CancellationToken cancellationToken
    )
    {
        var targets = await dbContext
            .NotificationChannels.Where(c => c.IsEnabled && c.MinSeverity <= severity)
            .ToListAsync(cancellationToken);

        if (targets.Count == 0)
        {
            return 0;
        }

        var dispatched = 0;
        foreach (var ch in targets)
        {
            var log = await DispatchSingleAsync(
                ch,
                eventType,
                severity,
                subject,
                messageBody,
                cancellationToken
            );
            if (log.Success)
            {
                dispatched++;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return dispatched;
    }

    public async Task<IReadOnlyList<NotificationDeliveryLogDto>> GetDeliveryLogsAsync(
        Guid? channelId = null,
        int limit = 50,
        CancellationToken cancellationToken = default
    )
    {
        var query = dbContext.NotificationDeliveryLogs.AsNoTracking();
        if (channelId.HasValue)
        {
            query = query.Where(l => l.ChannelId == channelId.Value);
        }

        return await query
            .OrderByDescending(l => l.DeliveredAt)
            .Take(Math.Clamp(limit, 1, 200))
            .Select(l => new NotificationDeliveryLogDto(
                l.Id,
                l.ChannelId,
                l.Channel.Name,
                l.Channel.ChannelType,
                l.EventType,
                l.Subject,
                l.MessageBody,
                l.Success,
                l.ResponseSummary,
                l.DeliveredAt
            ))
            .ToListAsync(cancellationToken);
    }

    private async Task<NotificationDeliveryLog> DispatchSingleAsync(
        NotificationChannel channel,
        NotificationEventType eventType,
        AlarmSeverity severity,
        string subject,
        string body,
        CancellationToken cancellationToken
    )
    {
        using var _ = LenserSuppressionScope.Begin();

        var cmd = new NotificationDispatchCommand(
            channel.ChannelType,
            channel.Name,
            channel.EndpointUrl,
            channel.AccessTokenOrKey,
            channel.RecipientOrUserKey,
            channel.SmtpHost,
            channel.SmtpPort,
            channel.SmtpUsername,
            channel.SmtpFromAddress,
            channel.SmtpUseSsl,
            subject,
            body,
            severity
        );

        var outcome = await dispatcher.DispatchAsync(cmd, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        channel.LastTriggeredAt = now;
        channel.LastDeliveryStatus = Truncate(outcome.ResponseSummary, 500);

        var log = new NotificationDeliveryLog
        {
            Id = Guid.NewGuid(),
            ChannelId = channel.Id,
            EventType = eventType,
            Subject = Truncate(subject, 500)!,
            MessageBody = Truncate(body, 4000)!,
            Success = outcome.Success,
            ResponseSummary = Truncate(outcome.ResponseSummary, 500),
            DeliveredAt = now,
        };
        dbContext.NotificationDeliveryLogs.Add(log);
        return log;
    }

    private static void ValidateChannelFields(
        string name,
        NotificationChannelType channelType,
        string? endpointUrl,
        string? tokenOrKey,
        string? recipientOrUserKey,
        string? smtpHost
    )
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length < 2)
        {
            throw new DomainValidationException(
                "Channel name must be at least 2 characters.",
                "Invalid notification channel"
            );
        }

        switch (channelType)
        {
            case NotificationChannelType.Ntfy:
            case NotificationChannelType.SlackWebhook:
            case NotificationChannelType.DiscordWebhook:
                if (
                    string.IsNullOrWhiteSpace(endpointUrl)
                    || !Uri.TryCreate(endpointUrl.Trim(), UriKind.Absolute, out _)
                )
                {
                    throw new DomainValidationException(
                        $"{channelType} requires a valid absolute URL (https://... or mock://...).",
                        "Invalid channel endpoint"
                    );
                }
                break;

            case NotificationChannelType.Pushover:
                if (
                    string.IsNullOrWhiteSpace(tokenOrKey)
                    || string.IsNullOrWhiteSpace(recipientOrUserKey)
                )
                {
                    throw new DomainValidationException(
                        "Pushover requires both AccessTokenOrKey (API token) and RecipientOrUserKey.",
                        "Missing Pushover credentials"
                    );
                }
                break;

            case NotificationChannelType.SmtpEmail:
                if (
                    string.IsNullOrWhiteSpace(smtpHost)
                    || string.IsNullOrWhiteSpace(recipientOrUserKey)
                )
                {
                    throw new DomainValidationException(
                        "SMTP Email requires SmtpHost and RecipientOrUserKey (email).",
                        "Missing SMTP settings"
                    );
                }
                break;
        }
    }

    private static string TruncateForPush(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLength
            ? value
            : string.Concat(value.AsSpan(0, maxLength - 3), "...");
    }

    private static NotificationChannelDto ToDto(NotificationChannel c) =>
        new(
            c.Id,
            c.Name,
            c.ChannelType,
            c.IsEnabled,
            c.EndpointUrl,
            !string.IsNullOrWhiteSpace(c.AccessTokenOrKey),
            c.RecipientOrUserKey,
            c.SmtpHost,
            c.SmtpPort,
            c.SmtpUsername,
            c.SmtpFromAddress,
            c.SmtpUseSsl,
            c.MinSeverity,
            c.EnableScheduledDigest,
            c.DigestDayOfWeek,
            c.DigestHourUtc,
            c.LastTriggeredAt,
            c.LastDeliveryStatus,
            c.CreatedAt,
            c.ModifiedAt
        );

    private static NotificationDeliveryLogDto ToDeliveryDto(
        NotificationDeliveryLog l,
        NotificationChannel ch
    ) =>
        new(
            l.Id,
            l.ChannelId,
            ch.Name,
            ch.ChannelType,
            l.EventType,
            l.Subject,
            l.MessageBody,
            l.Success,
            l.ResponseSummary,
            l.DeliveredAt
        );

    private static string? TrimOrNull(string? val) =>
        string.IsNullOrWhiteSpace(val) ? null : val.Trim();

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
