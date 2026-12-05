using App.Core.Observability;
using App.Core.Retention;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class RetentionService(AppDbContext dbContext) : IRetentionService
{
    private const int PurgeBatchSize = 1000;

    public async Task<StorageInspectionDto> GetStorageInspectionAsync(
        CancellationToken cancellationToken = default
    )
    {
        var settings = await GetOrCreateGlobalSettingsAsync(asNoTracking: true, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        var apps = await dbContext
            .Applications.AsNoTracking()
            .OrderBy(a => a.Name)
            .Select(a => new
            {
                a.Id,
                a.Name,
                a.LogRetentionDays,
                a.RequestRetentionDays,
                a.IssueRetentionDays,
            })
            .ToListAsync(cancellationToken);

        var totalRequests = await dbContext.InboundRequestEvents.LongCountAsync(cancellationToken);
        var totalSpans = await dbContext.DependencySpans.LongCountAsync(cancellationToken);
        var totalLogs = await dbContext.LogEntries.LongCountAsync(cancellationToken);
        var totalOccurrences = await dbContext.ExceptionOccurrences.LongCountAsync(
            cancellationToken
        );
        var totalIssues = await dbContext.ExceptionIssues.LongCountAsync(cancellationToken);
        var totalSamples = await dbContext.MetricSamples.LongCountAsync(cancellationToken);
        var totalRollups = await dbContext.MetricRollups.LongCountAsync(cancellationToken);
        var totalIncidents = await dbContext.AlarmIncidents.LongCountAsync(cancellationToken);
        var totalDeliveryLogs = await dbContext.NotificationDeliveryLogs.LongCountAsync(
            cancellationToken
        );

        long expiredRequests = 0;
        long expiredSpans = 0;
        long expiredLogs = 0;
        long expiredOccurrences = 0;
        long expiredIssues = 0;
        long expiredSamples = 0;
        long expiredRollups = 0;
        long expiredIncidents = 0;
        long expiredDeliveryLogs = 0;

        foreach (var app in apps)
        {
            var reqDays = app.RequestRetentionDays ?? settings.RequestRetentionDays;
            var logDays = app.LogRetentionDays ?? settings.LogRetentionDays;
            var issueDays = app.IssueRetentionDays ?? settings.IssueRetentionDays;
            var reqCutoff = now.AddDays(-reqDays);
            var logCutoff = now.AddDays(-logDays);
            var issueCutoff = now.AddDays(-issueDays);

            expiredRequests += await dbContext
                .InboundRequestEvents.AsNoTracking()
                .LongCountAsync(
                    r => r.ApplicationId == app.Id && r.Timestamp < reqCutoff,
                    cancellationToken
                );
            expiredSpans += await dbContext
                .DependencySpans.AsNoTracking()
                .LongCountAsync(
                    s => s.ApplicationId == app.Id && s.Timestamp < logCutoff,
                    cancellationToken
                );
            expiredLogs += await dbContext
                .LogEntries.AsNoTracking()
                .LongCountAsync(
                    l => l.ApplicationId == app.Id && l.Timestamp < logCutoff,
                    cancellationToken
                );
            expiredOccurrences += await dbContext
                .ExceptionOccurrences.AsNoTracking()
                .LongCountAsync(
                    o => o.ApplicationId == app.Id && o.Timestamp < reqCutoff,
                    cancellationToken
                );
            expiredIssues += await dbContext
                .ExceptionIssues.AsNoTracking()
                .LongCountAsync(
                    i => i.ApplicationId == app.Id && i.LastSeenAt < issueCutoff,
                    cancellationToken
                );
            expiredSamples += await dbContext
                .MetricSamples.AsNoTracking()
                .LongCountAsync(
                    m => m.ApplicationId == app.Id && m.Timestamp < logCutoff,
                    cancellationToken
                );
            expiredRollups += await dbContext
                .MetricRollups.AsNoTracking()
                .LongCountAsync(
                    r => r.ApplicationId == app.Id && r.BucketStart < issueCutoff,
                    cancellationToken
                );
        }

        var globalLogCutoff = now.AddDays(-settings.LogRetentionDays);
        var globalReqCutoff = now.AddDays(-settings.RequestRetentionDays);
        var globalIssueCutoff = now.AddDays(-settings.IssueRetentionDays);
        expiredSamples += await dbContext
            .MetricSamples.AsNoTracking()
            .LongCountAsync(
                m => m.ApplicationId == null && m.Timestamp < globalLogCutoff,
                cancellationToken
            );
        expiredRollups += await dbContext
            .MetricRollups.AsNoTracking()
            .LongCountAsync(
                r => r.ApplicationId == null && r.BucketStart < globalIssueCutoff,
                cancellationToken
            );
        expiredIncidents += await dbContext
            .AlarmIncidents.AsNoTracking()
            .LongCountAsync(i => i.TriggeredAt < globalIssueCutoff, cancellationToken);
        expiredDeliveryLogs += await dbContext
            .NotificationDeliveryLogs.AsNoTracking()
            .LongCountAsync(l => l.DeliveredAt < globalReqCutoff, cancellationToken);

        var tables = new List<TableStorageStatDto>
        {
            new(
                "InboundRequestEvents",
                "HTTP Requests",
                totalRequests,
                expiredRequests,
                $"{settings.RequestRetentionDays}d default TTL"
            ),
            new(
                "DependencySpans",
                "SQL & HTTP Spans",
                totalSpans,
                expiredSpans,
                $"{settings.LogRetentionDays}d default TTL"
            ),
            new(
                "LogEntries",
                "Structured Logs",
                totalLogs,
                expiredLogs,
                $"{settings.LogRetentionDays}d default TTL"
            ),
            new(
                "ExceptionOccurrences",
                "Exception Events",
                totalOccurrences,
                expiredOccurrences,
                $"{settings.RequestRetentionDays}d default TTL"
            ),
            new(
                "ExceptionIssues",
                "Grouped Issues",
                totalIssues,
                expiredIssues,
                $"{settings.IssueRetentionDays}d default TTL"
            ),
            new(
                "MetricSamples",
                "Raw Host/GPU Samples",
                totalSamples,
                expiredSamples,
                $"{settings.LogRetentionDays}d default TTL"
            ),
            new(
                "MetricRollups",
                "1m/1h Metric Rollups",
                totalRollups,
                expiredRollups,
                $"{settings.IssueRetentionDays}d default TTL"
            ),
            new(
                "AlarmIncidents",
                "Alarm Incidents",
                totalIncidents,
                expiredIncidents,
                $"{settings.IssueRetentionDays}d default TTL"
            ),
            new(
                "NotificationDeliveryLogs",
                "Notification Deliveries",
                totalDeliveryLogs,
                expiredDeliveryLogs,
                $"{settings.RequestRetentionDays}d default TTL"
            ),
        };

        var overrides = apps.Where(a =>
                a.LogRetentionDays.HasValue
                || a.RequestRetentionDays.HasValue
                || a.IssueRetentionDays.HasValue
            )
            .Select(a => new ApplicationRetentionOverrideDto(
                a.Id,
                a.Name,
                a.LogRetentionDays,
                a.RequestRetentionDays,
                a.IssueRetentionDays
            ))
            .ToList();

        return new StorageInspectionDto(
            ToDto(settings),
            totalRequests
                + totalSpans
                + totalLogs
                + totalOccurrences
                + totalIssues
                + totalSamples
                + totalRollups
                + totalIncidents
                + totalDeliveryLogs,
            expiredRequests
                + expiredSpans
                + expiredLogs
                + expiredOccurrences
                + expiredIssues
                + expiredSamples
                + expiredRollups
                + expiredIncidents
                + expiredDeliveryLogs,
            tables,
            overrides
        );
    }

    public async Task<RetentionSettingsDto> UpdateGlobalSettingsAsync(
        UpdateRetentionSettingsRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var settings = await GetOrCreateGlobalSettingsAsync(asNoTracking: false, cancellationToken);
        settings.LogRetentionDays = request.LogRetentionDays;
        settings.RequestRetentionDays = request.RequestRetentionDays;
        settings.IssueRetentionDays = request.IssueRetentionDays;

        await dbContext.SaveChangesAsync(cancellationToken);
        return ToDto(settings);
    }

    public async Task<RetentionPurgeResultDto> PurgeExpiredAsync(
        CancellationToken cancellationToken = default
    )
    {
        using var _ = LenserSuppressionScope.Begin();

        var settings = await GetOrCreateGlobalSettingsAsync(asNoTracking: false, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        var apps = await dbContext
            .Applications.AsNoTracking()
            .Select(a => new
            {
                a.Id,
                a.LogRetentionDays,
                a.RequestRetentionDays,
                a.IssueRetentionDays,
            })
            .ToListAsync(cancellationToken);

        long deletedLogs = 0;
        long deletedSpans = 0;
        long deletedRequests = 0;
        long deletedOccurrences = 0;
        long deletedIssues = 0;
        long deletedSamples = 0;
        long deletedRollups = 0;

        foreach (var app in apps)
        {
            var logCutoff = now.AddDays(-(app.LogRetentionDays ?? settings.LogRetentionDays));
            var reqCutoff = now.AddDays(
                -(app.RequestRetentionDays ?? settings.RequestRetentionDays)
            );
            var issueCutoff = now.AddDays(-(app.IssueRetentionDays ?? settings.IssueRetentionDays));

            deletedLogs += await DeleteInChunksAsync(
                dbContext.LogEntries.Where(l =>
                    l.ApplicationId == app.Id && l.Timestamp < logCutoff
                ),
                l => l.Id,
                cancellationToken
            );

            deletedSpans += await DeleteInChunksAsync(
                dbContext.DependencySpans.Where(s =>
                    s.ApplicationId == app.Id && s.Timestamp < logCutoff
                ),
                s => s.Id,
                cancellationToken
            );

            deletedSamples += await DeleteInChunksAsync(
                dbContext.MetricSamples.Where(m =>
                    m.ApplicationId == app.Id && m.Timestamp < logCutoff
                ),
                m => m.Id,
                cancellationToken
            );

            deletedRollups += await DeleteInChunksAsync(
                dbContext.MetricRollups.Where(r =>
                    r.ApplicationId == app.Id && r.BucketStart < issueCutoff
                ),
                r => r.Id,
                cancellationToken
            );

            deletedOccurrences += await DeleteInChunksAsync(
                dbContext.ExceptionOccurrences.Where(o =>
                    o.ApplicationId == app.Id && o.Timestamp < reqCutoff
                ),
                o => o.Id,
                cancellationToken
            );

            // Detach any remaining occurrence FK links to expired requests before deleting requests
            if (dbContext.Database.IsRelational())
            {
                await dbContext
                    .ExceptionOccurrences.Where(o =>
                        o.ApplicationId == app.Id
                        && o.InboundRequestId != null
                        && o.InboundRequest!.Timestamp < reqCutoff
                    )
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(o => o.InboundRequestId, (Guid?)null),
                        cancellationToken
                    );
            }
            else
            {
                var expiredReqIds = await dbContext
                    .InboundRequestEvents.AsNoTracking()
                    .Where(r => r.ApplicationId == app.Id && r.Timestamp < reqCutoff)
                    .Select(r => r.Id)
                    .ToListAsync(cancellationToken);
                if (expiredReqIds.Count > 0)
                {
                    var linkedOccs = await dbContext
                        .ExceptionOccurrences.Where(o =>
                            o.InboundRequestId.HasValue
                            && expiredReqIds.Contains(o.InboundRequestId.Value)
                        )
                        .ToListAsync(cancellationToken);
                    foreach (var occ in linkedOccs)
                    {
                        occ.InboundRequestId = null;
                    }
                    if (linkedOccs.Count > 0)
                    {
                        await dbContext.SaveChangesAsync(cancellationToken);
                    }
                }
            }

            deletedRequests += await DeleteInChunksAsync(
                dbContext.InboundRequestEvents.Where(r =>
                    r.ApplicationId == app.Id && r.Timestamp < reqCutoff
                ),
                r => r.Id,
                cancellationToken
            );

            deletedIssues += await DeleteInChunksAsync(
                dbContext.ExceptionIssues.Where(i =>
                    i.ApplicationId == app.Id && i.LastSeenAt < issueCutoff
                ),
                i => i.Id,
                cancellationToken
            );
        }

        var globalLogCutoff = now.AddDays(-settings.LogRetentionDays);
        var globalReqCutoff = now.AddDays(-settings.RequestRetentionDays);
        var globalIssueCutoff = now.AddDays(-settings.IssueRetentionDays);
        deletedSamples += await DeleteInChunksAsync(
            dbContext.MetricSamples.Where(m =>
                m.ApplicationId == null && m.Timestamp < globalLogCutoff
            ),
            m => m.Id,
            cancellationToken
        );
        deletedRollups += await DeleteInChunksAsync(
            dbContext.MetricRollups.Where(r =>
                r.ApplicationId == null && r.BucketStart < globalIssueCutoff
            ),
            r => r.Id,
            cancellationToken
        );
        var deletedIncidents = await DeleteInChunksAsync(
            dbContext.AlarmIncidents.Where(i => i.TriggeredAt < globalIssueCutoff),
            i => i.Id,
            cancellationToken
        );
        var deletedDeliveryLogs = await DeleteInChunksAsync(
            dbContext.NotificationDeliveryLogs.Where(l => l.DeliveredAt < globalReqCutoff),
            l => l.Id,
            cancellationToken
        );

        var totalDeleted =
            deletedLogs
            + deletedSpans
            + deletedRequests
            + deletedOccurrences
            + deletedIssues
            + deletedSamples
            + deletedRollups
            + deletedIncidents
            + deletedDeliveryLogs;
        settings.LastPurgeAt = now;
        settings.LastPurgeDeletedRows = totalDeleted;
        await dbContext.SaveChangesAsync(cancellationToken);

        return new RetentionPurgeResultDto(
            deletedLogs,
            deletedSpans,
            deletedRequests,
            totalDeleted,
            now
        );
    }

    private async Task<long> DeleteInChunksAsync<T>(
        IQueryable<T> query,
        System.Linq.Expressions.Expression<Func<T, Guid>> orderKeySelector,
        CancellationToken cancellationToken
    )
        where T : class
    {
        long total = 0;
        if (dbContext.Database.IsRelational())
        {
            while (true)
            {
                var deleted = await query
                    .OrderBy(orderKeySelector)
                    .Take(PurgeBatchSize)
                    .ExecuteDeleteAsync(cancellationToken);
                total += deleted;
                if (deleted < PurgeBatchSize)
                {
                    break;
                }
            }
        }
        else
        {
            while (true)
            {
                var batch = await query
                    .OrderBy(orderKeySelector)
                    .Take(PurgeBatchSize)
                    .ToListAsync(cancellationToken);
                if (batch.Count == 0)
                {
                    break;
                }

                dbContext.RemoveRange(batch);
                await dbContext.SaveChangesAsync(cancellationToken);
                total += batch.Count;
                if (batch.Count < PurgeBatchSize)
                {
                    break;
                }
            }
        }

        return total;
    }

    private async Task<SystemRetentionSettings> GetOrCreateGlobalSettingsAsync(
        bool asNoTracking,
        CancellationToken cancellationToken
    )
    {
        var query = asNoTracking
            ? dbContext.SystemRetentionSettings.AsNoTracking()
            : dbContext.SystemRetentionSettings;

        var settings = await query.FirstOrDefaultAsync(
            s => s.Id == SystemRetentionSettings.SingletonId,
            cancellationToken
        );

        if (settings is not null)
        {
            return settings;
        }

        settings = new SystemRetentionSettings
        {
            Id = SystemRetentionSettings.SingletonId,
            LogRetentionDays = 14,
            RequestRetentionDays = 30,
            IssueRetentionDays = 90,
        };

        if (!asNoTracking)
        {
            dbContext.SystemRetentionSettings.Add(settings);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return settings;
    }

    private static RetentionSettingsDto ToDto(SystemRetentionSettings settings) =>
        new(
            settings.LogRetentionDays,
            settings.RequestRetentionDays,
            settings.IssueRetentionDays,
            settings.LastPurgeAt,
            settings.LastPurgeDeletedRows
        );
}
