using System.Data;
using System.Diagnostics;
using App.Core.Observability;
using App.Core.Retention;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace App.Data.Services;

public sealed class RetentionService(
    AppDbContext dbContext,
    IConfiguration? configuration = null,
    IRetentionPurgeSignal? purgeSignal = null
) : IRetentionService
{
    private const int PurgeBatchSize = 4000;
    private static readonly SemaphoreSlim RelationalPurgeGate = new(1, 1);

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
        var totalSyntheticChecks = await dbContext.SyntheticCheckResults.LongCountAsync(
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
        long expiredSyntheticChecks = 0;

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
        expiredSyntheticChecks += await dbContext
            .SyntheticCheckResults.AsNoTracking()
            .LongCountAsync(c => c.Timestamp < globalReqCutoff, cancellationToken);

        var sourceMapArtifacts = await dbContext
            .SourceMapArtifacts.AsNoTracking()
            .Select(s => new
            {
                s.Id,
                s.ApplicationId,
                s.AppVersion,
                s.FileSizeBytes,
                s.UploadedAt,
            })
            .ToListAsync(cancellationToken);

        var appIssueDaysByApp = apps.ToDictionary(
            a => a.Id,
            a => a.IssueRetentionDays ?? settings.IssueRetentionDays
        );
        var referencedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (sourceMapArtifacts.Count > 0)
        {
            var referencedMapVersions = await dbContext
                .ExceptionOccurrences.AsNoTracking()
                .Where(o => o.AppVersion != null)
                .Select(o => new { o.ApplicationId, o.AppVersion })
                .Distinct()
                .ToListAsync(cancellationToken);
            foreach (var item in referencedMapVersions)
            {
                referencedSet.Add($"{item.ApplicationId:N}:{item.AppVersion!.Trim()}");
            }
        }

        var expiredSourceMapCount = sourceMapArtifacts.Count(s =>
        {
            var ttlDays = appIssueDaysByApp.GetValueOrDefault(
                s.ApplicationId,
                settings.IssueRetentionDays
            );
            return s.UploadedAt < now.AddDays(-ttlDays)
                && !referencedSet.Contains($"{s.ApplicationId:N}:{s.AppVersion.Trim()}");
        });
        var sourceMapDiskBytes = sourceMapArtifacts.Sum(s => s.FileSizeBytes);

        var tableSizes = dbContext.Database.IsRelational()
            ? await TryQuerySqlTableSizesAsync(cancellationToken)
            : null;

        var tables = new List<TableStorageStatDto>
        {
            new(
                "InboundRequestEvents",
                "HTTP Requests",
                totalRequests,
                expiredRequests,
                $"{settings.RequestRetentionDays}d default TTL",
                tableSizes?.GetValueOrDefault("InboundRequestEvents")
            ),
            new(
                "DependencySpans",
                "SQL & HTTP Spans",
                totalSpans,
                expiredSpans,
                $"{settings.LogRetentionDays}d default TTL",
                tableSizes?.GetValueOrDefault("DependencySpans")
            ),
            new(
                "LogEntries",
                "Structured Logs",
                totalLogs,
                expiredLogs,
                $"{settings.LogRetentionDays}d default TTL",
                tableSizes?.GetValueOrDefault("LogEntries")
            ),
            new(
                "ExceptionOccurrences",
                "Exception Events",
                totalOccurrences,
                expiredOccurrences,
                $"{settings.RequestRetentionDays}d default TTL",
                tableSizes?.GetValueOrDefault("ExceptionOccurrences")
            ),
            new(
                "ExceptionIssues",
                "Grouped Issues",
                totalIssues,
                expiredIssues,
                $"{settings.IssueRetentionDays}d default TTL",
                tableSizes?.GetValueOrDefault("ExceptionIssues")
            ),
            new(
                "MetricSamples",
                "Raw Host/GPU Samples",
                totalSamples,
                expiredSamples,
                $"{settings.LogRetentionDays}d default TTL",
                tableSizes?.GetValueOrDefault("MetricSamples")
            ),
            new(
                "MetricRollups",
                "1m/1h Metric Rollups",
                totalRollups,
                expiredRollups,
                $"{settings.IssueRetentionDays}d default TTL",
                tableSizes?.GetValueOrDefault("MetricRollups")
            ),
            new(
                "AlarmIncidents",
                "Alarm Incidents",
                totalIncidents,
                expiredIncidents,
                $"{settings.IssueRetentionDays}d default TTL",
                tableSizes?.GetValueOrDefault("AlarmIncidents")
            ),
            new(
                "NotificationDeliveryLogs",
                "Notification Deliveries",
                totalDeliveryLogs,
                expiredDeliveryLogs,
                $"{settings.RequestRetentionDays}d default TTL",
                tableSizes?.GetValueOrDefault("NotificationDeliveryLogs")
            ),
            new(
                "SyntheticCheckResults",
                "Synthetic Uptime Checks",
                totalSyntheticChecks,
                expiredSyntheticChecks,
                $"{settings.RequestRetentionDays}d default TTL",
                tableSizes?.GetValueOrDefault("SyntheticCheckResults")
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
                + totalDeliveryLogs
                + totalSyntheticChecks,
            expiredRequests
                + expiredSpans
                + expiredLogs
                + expiredOccurrences
                + expiredIssues
                + expiredSamples
                + expiredRollups
                + expiredIncidents
                + expiredDeliveryLogs
                + expiredSyntheticChecks,
            tables,
            overrides,
            tableSizes?.Values.Sum(),
            sourceMapDiskBytes,
            sourceMapArtifacts.Count,
            expiredSourceMapCount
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
        CancellationToken cancellationToken = default,
        TimeSpan? maxDuration = null
    )
    {
        using var _ = LenserSuppressionScope.Begin();

        var isRelational = dbContext.Database.IsRelational();
        var gateAcquired = false;
        int? previousCommandTimeout = null;

        if (isRelational)
        {
            await RelationalPurgeGate.WaitAsync(cancellationToken);
            gateAcquired = true;
            previousCommandTimeout = dbContext.Database.GetCommandTimeout();
            dbContext.Database.SetCommandTimeout(TimeSpan.FromSeconds(120));
        }

        try
        {
            var settings = await GetOrCreateGlobalSettingsAsync(
                asNoTracking: false,
                cancellationToken
            );
            var now = DateTimeOffset.UtcNow;
            var stopwatch = maxDuration.HasValue ? Stopwatch.StartNew() : null;
            var budgetReached = false;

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
            long deletedOther = 0;

            long TotalDeletedSoFar() => deletedLogs + deletedSpans + deletedRequests + deletedOther;

            bool CheckBudgetBeforeNextStep()
            {
                if (budgetReached)
                {
                    return true;
                }

                if (IsBudgetExceeded(stopwatch, maxDuration, TotalDeletedSoFar()))
                {
                    budgetReached = true;
                    return true;
                }

                return false;
            }

            foreach (var app in apps)
            {
                if (CheckBudgetBeforeNextStep())
                {
                    break;
                }

                var appId = app.Id;
                var logCutoff = now.AddDays(-(app.LogRetentionDays ?? settings.LogRetentionDays));
                var reqCutoff = now.AddDays(
                    -(app.RequestRetentionDays ?? settings.RequestRetentionDays)
                );
                var issueCutoff = now.AddDays(
                    -(app.IssueRetentionDays ?? settings.IssueRetentionDays)
                );

                var (appLogs, logsTimedOut) = isRelational
                    ? await DeleteRelationalChunksAsync(
                        ct =>
                            dbContext.Database.ExecuteSqlInterpolatedAsync(
                                $"DELETE TOP ({PurgeBatchSize}) FROM [LogEntries] WHERE [ApplicationId] = {appId} AND [Timestamp] < {logCutoff}",
                                ct
                            ),
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    )
                    : await DeleteInChunksAsync(
                        dbContext.LogEntries.Where(l =>
                            l.ApplicationId == appId && l.Timestamp < logCutoff
                        ),
                        l => l.Id,
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    );
                deletedLogs += appLogs;
                if (logsTimedOut)
                {
                    budgetReached = true;
                    break;
                }

                if (CheckBudgetBeforeNextStep())
                {
                    break;
                }

                var (appSpans, spansTimedOut) = isRelational
                    ? await DeleteRelationalChunksAsync(
                        ct =>
                            dbContext.Database.ExecuteSqlInterpolatedAsync(
                                $"DELETE TOP ({PurgeBatchSize}) FROM [DependencySpans] WHERE [ApplicationId] = {appId} AND [Timestamp] < {logCutoff}",
                                ct
                            ),
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    )
                    : await DeleteInChunksAsync(
                        dbContext.DependencySpans.Where(s =>
                            s.ApplicationId == appId && s.Timestamp < logCutoff
                        ),
                        s => s.Id,
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    );
                deletedSpans += appSpans;
                if (spansTimedOut)
                {
                    budgetReached = true;
                    break;
                }

                if (CheckBudgetBeforeNextStep())
                {
                    break;
                }

                var (appSamples, samplesTimedOut) = isRelational
                    ? await DeleteRelationalChunksAsync(
                        ct =>
                            dbContext.Database.ExecuteSqlInterpolatedAsync(
                                $"DELETE TOP ({PurgeBatchSize}) FROM [MetricSamples] WHERE [ApplicationId] = {appId} AND [Timestamp] < {logCutoff}",
                                ct
                            ),
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    )
                    : await DeleteInChunksAsync(
                        dbContext.MetricSamples.Where(m =>
                            m.ApplicationId == appId && m.Timestamp < logCutoff
                        ),
                        m => m.Id,
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    );
                deletedOther += appSamples;
                if (samplesTimedOut)
                {
                    budgetReached = true;
                    break;
                }

                if (CheckBudgetBeforeNextStep())
                {
                    break;
                }

                if (isRelational)
                {
                    foreach (var gran in Enum.GetValues<MetricRollupGranularity>())
                    {
                        if (CheckBudgetBeforeNextStep())
                        {
                            break;
                        }

                        var granInt = (int)gran;
                        var (appRollups, rollupsTimedOut) = await DeleteRelationalChunksAsync(
                            ct =>
                                dbContext.Database.ExecuteSqlInterpolatedAsync(
                                    $"DELETE TOP ({PurgeBatchSize}) FROM [MetricRollups] WHERE [ApplicationId] = {appId} AND [Granularity] = {granInt} AND [BucketStart] < {issueCutoff}",
                                    ct
                                ),
                            stopwatch,
                            maxDuration,
                            TotalDeletedSoFar(),
                            cancellationToken
                        );
                        deletedOther += appRollups;
                        if (rollupsTimedOut)
                        {
                            budgetReached = true;
                            break;
                        }
                    }

                    if (budgetReached)
                    {
                        break;
                    }
                }
                else
                {
                    var (appRollups, rollupsTimedOut) = await DeleteInChunksAsync(
                        dbContext.MetricRollups.Where(r =>
                            r.ApplicationId == appId && r.BucketStart < issueCutoff
                        ),
                        r => r.Id,
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    );
                    deletedOther += appRollups;
                    if (rollupsTimedOut)
                    {
                        budgetReached = true;
                        break;
                    }
                }

                if (CheckBudgetBeforeNextStep())
                {
                    break;
                }

                var (appOccs, occsTimedOut) = isRelational
                    ? await DeleteRelationalChunksAsync(
                        ct =>
                            dbContext.Database.ExecuteSqlInterpolatedAsync(
                                $"DELETE TOP ({PurgeBatchSize}) FROM [ExceptionOccurrences] WHERE [ApplicationId] = {appId} AND [Timestamp] < {reqCutoff}",
                                ct
                            ),
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    )
                    : await DeleteInChunksAsync(
                        dbContext.ExceptionOccurrences.Where(o =>
                            o.ApplicationId == appId && o.Timestamp < reqCutoff
                        ),
                        o => o.Id,
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    );
                deletedOther += appOccs;
                if (occsTimedOut)
                {
                    budgetReached = true;
                    break;
                }

                if (CheckBudgetBeforeNextStep())
                {
                    break;
                }

                // Detach any remaining occurrence FK links to expired requests before deleting requests
                if (isRelational)
                {
                    await dbContext.Database.ExecuteSqlInterpolatedAsync(
                        $"""
                        UPDATE o
                        SET o.[InboundRequestId] = NULL
                        FROM [ExceptionOccurrences] AS o
                        INNER JOIN [InboundRequestEvents] AS r ON r.[Id] = o.[InboundRequestId]
                        WHERE o.[InboundRequestId] IS NOT NULL AND r.[ApplicationId] = {appId} AND r.[Timestamp] < {reqCutoff}
                        """,
                        cancellationToken
                    );
                }
                else
                {
                    var expiredReqIds = await dbContext
                        .InboundRequestEvents.AsNoTracking()
                        .Where(r => r.ApplicationId == appId && r.Timestamp < reqCutoff)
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

                var (appReqs, reqsTimedOut) = isRelational
                    ? await DeleteRelationalChunksAsync(
                        ct =>
                            dbContext.Database.ExecuteSqlInterpolatedAsync(
                                $"DELETE TOP ({PurgeBatchSize}) FROM [InboundRequestEvents] WHERE [ApplicationId] = {appId} AND [Timestamp] < {reqCutoff}",
                                ct
                            ),
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    )
                    : await DeleteInChunksAsync(
                        dbContext.InboundRequestEvents.Where(r =>
                            r.ApplicationId == appId && r.Timestamp < reqCutoff
                        ),
                        r => r.Id,
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    );
                deletedRequests += appReqs;
                if (reqsTimedOut)
                {
                    budgetReached = true;
                    break;
                }

                if (CheckBudgetBeforeNextStep())
                {
                    break;
                }

                if (isRelational)
                {
                    foreach (var status in Enum.GetValues<ExceptionIssueStatus>())
                    {
                        if (CheckBudgetBeforeNextStep())
                        {
                            break;
                        }

                        var statusInt = (int)status;
                        var (appIssues, issuesTimedOut) = await DeleteRelationalChunksAsync(
                            ct =>
                                dbContext.Database.ExecuteSqlInterpolatedAsync(
                                    $"DELETE TOP ({PurgeBatchSize}) FROM [ExceptionIssues] WHERE [ApplicationId] = {appId} AND [Status] = {statusInt} AND [LastSeenAt] < {issueCutoff}",
                                    ct
                                ),
                            stopwatch,
                            maxDuration,
                            TotalDeletedSoFar(),
                            cancellationToken
                        );
                        deletedOther += appIssues;
                        if (issuesTimedOut)
                        {
                            budgetReached = true;
                            break;
                        }
                    }

                    if (budgetReached)
                    {
                        break;
                    }
                }
                else
                {
                    var (appIssues, issuesTimedOut) = await DeleteInChunksAsync(
                        dbContext.ExceptionIssues.Where(i =>
                            i.ApplicationId == appId && i.LastSeenAt < issueCutoff
                        ),
                        i => i.Id,
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    );
                    deletedOther += appIssues;
                    if (issuesTimedOut)
                    {
                        budgetReached = true;
                        break;
                    }
                }
            }

            var globalLogCutoff = now.AddDays(-settings.LogRetentionDays);
            var globalReqCutoff = now.AddDays(-settings.RequestRetentionDays);
            var globalIssueCutoff = now.AddDays(-settings.IssueRetentionDays);

            if (!CheckBudgetBeforeNextStep())
            {
                var (globalSamples, timedOut) = isRelational
                    ? await DeleteRelationalChunksAsync(
                        ct =>
                            dbContext.Database.ExecuteSqlInterpolatedAsync(
                                $"DELETE TOP ({PurgeBatchSize}) FROM [MetricSamples] WHERE [ApplicationId] IS NULL AND [Timestamp] < {globalLogCutoff}",
                                ct
                            ),
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    )
                    : await DeleteInChunksAsync(
                        dbContext.MetricSamples.Where(m =>
                            m.ApplicationId == null && m.Timestamp < globalLogCutoff
                        ),
                        m => m.Id,
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    );
                deletedOther += globalSamples;
                if (timedOut)
                {
                    budgetReached = true;
                }
            }

            if (!CheckBudgetBeforeNextStep())
            {
                if (isRelational)
                {
                    foreach (var gran in Enum.GetValues<MetricRollupGranularity>())
                    {
                        if (CheckBudgetBeforeNextStep())
                        {
                            break;
                        }

                        var granInt = (int)gran;
                        var (globalRollups, timedOut) = await DeleteRelationalChunksAsync(
                            ct =>
                                dbContext.Database.ExecuteSqlInterpolatedAsync(
                                    $"DELETE TOP ({PurgeBatchSize}) FROM [MetricRollups] WHERE [ApplicationId] IS NULL AND [Granularity] = {granInt} AND [BucketStart] < {globalIssueCutoff}",
                                    ct
                                ),
                            stopwatch,
                            maxDuration,
                            TotalDeletedSoFar(),
                            cancellationToken
                        );
                        deletedOther += globalRollups;
                        if (timedOut)
                        {
                            budgetReached = true;
                            break;
                        }
                    }
                }
                else
                {
                    var (globalRollups, timedOut) = await DeleteInChunksAsync(
                        dbContext.MetricRollups.Where(r =>
                            r.ApplicationId == null && r.BucketStart < globalIssueCutoff
                        ),
                        r => r.Id,
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    );
                    deletedOther += globalRollups;
                    if (timedOut)
                    {
                        budgetReached = true;
                    }
                }
            }

            if (!CheckBudgetBeforeNextStep())
            {
                if (isRelational)
                {
                    foreach (var status in Enum.GetValues<AlarmIncidentStatus>())
                    {
                        if (CheckBudgetBeforeNextStep())
                        {
                            break;
                        }

                        var statusInt = (int)status;
                        var (incidents, timedOut) = await DeleteRelationalChunksAsync(
                            ct =>
                                dbContext.Database.ExecuteSqlInterpolatedAsync(
                                    $"DELETE TOP ({PurgeBatchSize}) FROM [AlarmIncidents] WHERE [Status] = {statusInt} AND [TriggeredAt] < {globalIssueCutoff}",
                                    ct
                                ),
                            stopwatch,
                            maxDuration,
                            TotalDeletedSoFar(),
                            cancellationToken
                        );
                        deletedOther += incidents;
                        if (timedOut)
                        {
                            budgetReached = true;
                            break;
                        }
                    }
                }
                else
                {
                    var (incidents, timedOut) = await DeleteInChunksAsync(
                        dbContext.AlarmIncidents.Where(i => i.TriggeredAt < globalIssueCutoff),
                        i => i.Id,
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    );
                    deletedOther += incidents;
                    if (timedOut)
                    {
                        budgetReached = true;
                    }
                }
            }

            if (!CheckBudgetBeforeNextStep())
            {
                var (deliveryLogs, timedOut) = isRelational
                    ? await DeleteRelationalChunksAsync(
                        ct =>
                            dbContext.Database.ExecuteSqlInterpolatedAsync(
                                $"DELETE TOP ({PurgeBatchSize}) FROM [NotificationDeliveryLogs] WHERE [DeliveredAt] < {globalReqCutoff}",
                                ct
                            ),
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    )
                    : await DeleteInChunksAsync(
                        dbContext.NotificationDeliveryLogs.Where(l =>
                            l.DeliveredAt < globalReqCutoff
                        ),
                        l => l.Id,
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    );
                deletedOther += deliveryLogs;
                if (timedOut)
                {
                    budgetReached = true;
                }
            }

            if (!CheckBudgetBeforeNextStep())
            {
                var (syntheticChecks, timedOut) = isRelational
                    ? await DeleteRelationalChunksAsync(
                        ct =>
                            dbContext.Database.ExecuteSqlInterpolatedAsync(
                                $"DELETE TOP ({PurgeBatchSize}) FROM [SyntheticCheckResults] WHERE [Timestamp] < {globalReqCutoff}",
                                ct
                            ),
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    )
                    : await DeleteInChunksAsync(
                        dbContext.SyntheticCheckResults.Where(c => c.Timestamp < globalReqCutoff),
                        c => c.Id,
                        stopwatch,
                        maxDuration,
                        TotalDeletedSoFar(),
                        cancellationToken
                    );
                deletedOther += syntheticChecks;
                if (timedOut)
                {
                    budgetReached = true;
                }
            }

            if (!CheckBudgetBeforeNextStep())
            {
                deletedOther += await PurgeOrphanedSourceMapsAsync(
                    apps.Select(a => (a.Id, a.IssueRetentionDays ?? settings.IssueRetentionDays)),
                    cancellationToken
                );
            }

            var totalDeleted = TotalDeletedSoFar();
            var completedAt = DateTimeOffset.UtcNow;
            settings.LastPurgeAt = completedAt;
            settings.LastPurgeDeletedRows = totalDeleted;
            await dbContext.SaveChangesAsync(cancellationToken);

            if (budgetReached)
            {
                purgeSignal?.RequestImmediateContinuation();
            }

            return new RetentionPurgeResultDto(
                deletedLogs,
                deletedSpans,
                deletedRequests,
                totalDeleted,
                completedAt,
                budgetReached
            );
        }
        finally
        {
            if (isRelational)
            {
                dbContext.Database.SetCommandTimeout(previousCommandTimeout);
            }

            if (gateAcquired)
            {
                RelationalPurgeGate.Release();
            }
        }
    }

    private async Task<long> PurgeOrphanedSourceMapsAsync(
        IEnumerable<(Guid AppId, int IssueTtlDays)> appPolicies,
        CancellationToken cancellationToken
    )
    {
        var now = DateTimeOffset.UtcNow;
        var ttlMap = appPolicies.ToDictionary(x => x.AppId, x => x.IssueTtlDays);
        if (ttlMap.Count == 0)
        {
            return 0;
        }

        var artifacts = await dbContext.SourceMapArtifacts.ToListAsync(cancellationToken);
        if (artifacts.Count == 0)
        {
            return 0;
        }

        var referencedVersions = await dbContext
            .ExceptionOccurrences.AsNoTracking()
            .Where(o => o.AppVersion != null)
            .Select(o => new { o.ApplicationId, o.AppVersion })
            .Distinct()
            .ToListAsync(cancellationToken);
        var referencedSet = referencedVersions
            .Select(x => $"{x.ApplicationId:N}:{x.AppVersion!.Trim()}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var storageRoot = ResolveSourceMapStorageRoot();
        var toDelete = artifacts
            .Where(a =>
                ttlMap.TryGetValue(a.ApplicationId, out var ttlDays)
                && a.UploadedAt < now.AddDays(-ttlDays)
                && !referencedSet.Contains($"{a.ApplicationId:N}:{a.AppVersion.Trim()}")
            )
            .ToList();

        if (toDelete.Count == 0)
        {
            return 0;
        }

        foreach (var artifact in toDelete)
        {
            try
            {
                if (
                    IsWithinStorageRoot(storageRoot, artifact.StoragePath)
                    && File.Exists(artifact.StoragePath)
                )
                {
                    File.Delete(artifact.StoragePath);
                }
            }
            catch
            {
                // Best-effort file cleanup
            }
        }

        dbContext.SourceMapArtifacts.RemoveRange(toDelete);
        await dbContext.SaveChangesAsync(cancellationToken);
        return toDelete.Count;
    }

    private async Task<Dictionary<string, long>?> TryQuerySqlTableSizesAsync(
        CancellationToken cancellationToken
    )
    {
        try
        {
            var conn = dbContext.Database.GetDbConnection();
            var shouldClose = conn.State != ConnectionState.Open;
            if (shouldClose)
            {
                await conn.OpenAsync(cancellationToken);
            }

            try
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    SELECT t.name, SUM(p.used_page_count) * 8192 AS UsedBytes
                    FROM sys.tables t
                    INNER JOIN sys.dm_db_partition_stats p ON t.object_id = p.object_id
                    WHERE p.index_id IN (0, 1)
                    GROUP BY t.name
                    """;

                var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (!reader.IsDBNull(0) && !reader.IsDBNull(1))
                    {
                        sizes[reader.GetString(0)] = reader.GetInt64(1);
                    }
                }
                return sizes;
            }
            finally
            {
                if (shouldClose)
                {
                    await conn.CloseAsync();
                }
            }
        }
        catch
        {
            return null;
        }
    }

    private string ResolveSourceMapStorageRoot()
    {
        var configured = configuration?["SourceMaps:StorageRoot"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        return Directory.Exists("/data")
            ? "/data/sourcemaps"
            : Path.Combine(AppContext.BaseDirectory, "data", "sourcemaps");
    }

    private static bool IsWithinStorageRoot(string storageRoot, string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var fullRoot =
            Path.GetFullPath(storageRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(filePath);
        return fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBudgetExceeded(
        Stopwatch? stopwatch,
        TimeSpan? maxDuration,
        long totalDeletedSoFar
    ) =>
        stopwatch is not null
        && maxDuration.HasValue
        && stopwatch.Elapsed >= maxDuration.Value
        && (maxDuration.Value > TimeSpan.Zero || totalDeletedSoFar > 0);

    private static async Task<(long Deleted, bool BudgetReached)> DeleteRelationalChunksAsync(
        Func<CancellationToken, Task<int>> deleteBatchAsync,
        Stopwatch? stopwatch,
        TimeSpan? maxDuration,
        long totalDeletedBefore,
        CancellationToken cancellationToken
    )
    {
        long total = 0;
        while (true)
        {
            var deleted = await deleteBatchAsync(cancellationToken);
            total += deleted;
            if (deleted < PurgeBatchSize)
            {
                return (total, false);
            }

            if (IsBudgetExceeded(stopwatch, maxDuration, totalDeletedBefore + total))
            {
                return (total, true);
            }
        }
    }

    private async Task<(long Deleted, bool BudgetReached)> DeleteInChunksAsync<T>(
        IQueryable<T> query,
        System.Linq.Expressions.Expression<Func<T, Guid>> orderKeySelector,
        Stopwatch? stopwatch,
        TimeSpan? maxDuration,
        long totalDeletedBefore,
        CancellationToken cancellationToken
    )
        where T : class
    {
        long total = 0;
        while (true)
        {
            var batch = await query
                .OrderBy(orderKeySelector)
                .Take(PurgeBatchSize)
                .ToListAsync(cancellationToken);
            if (batch.Count == 0)
            {
                return (total, false);
            }

            dbContext.RemoveRange(batch);
            await dbContext.SaveChangesAsync(cancellationToken);
            total += batch.Count;
            if (batch.Count < PurgeBatchSize)
            {
                return (total, false);
            }

            if (IsBudgetExceeded(stopwatch, maxDuration, totalDeletedBefore + total))
            {
                return (total, true);
            }
        }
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
