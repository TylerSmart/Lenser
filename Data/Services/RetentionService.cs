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

        long expiredRequests = 0;
        long expiredSpans = 0;
        long expiredLogs = 0;

        foreach (var app in apps)
        {
            var reqDays = app.RequestRetentionDays ?? settings.RequestRetentionDays;
            var logDays = app.LogRetentionDays ?? settings.LogRetentionDays;
            var reqCutoff = now.AddDays(-reqDays);
            var logCutoff = now.AddDays(-logDays);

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
        }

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
            totalRequests + totalSpans + totalLogs,
            expiredRequests + expiredSpans + expiredLogs,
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
            })
            .ToListAsync(cancellationToken);

        long deletedLogs = 0;
        long deletedSpans = 0;
        long deletedRequests = 0;

        foreach (var app in apps)
        {
            var logCutoff = now.AddDays(-(app.LogRetentionDays ?? settings.LogRetentionDays));
            var reqCutoff = now.AddDays(
                -(app.RequestRetentionDays ?? settings.RequestRetentionDays)
            );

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

            deletedRequests += await DeleteInChunksAsync(
                dbContext.InboundRequestEvents.Where(r =>
                    r.ApplicationId == app.Id && r.Timestamp < reqCutoff
                ),
                r => r.Id,
                cancellationToken
            );
        }

        var totalDeleted = deletedLogs + deletedSpans + deletedRequests;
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
