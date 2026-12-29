using System.Text.Json;
using App.Core.Applications;
using App.Core.Common;
using App.Core.Exceptions;
using App.Core.Issues;
using App.Core.LiveTail;
using App.Core.Observability;
using App.Core.SourceMaps;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class IssueService(
    AppDbContext dbContext,
    ITelemetryStreamBroadcaster? streamBroadcaster = null
) : IIssueService
{
    private readonly ITelemetryStreamBroadcaster _broadcaster =
        streamBroadcaster ?? NoOpTelemetryStreamBroadcaster.Instance;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<PagedResultDto<ExceptionIssueSummaryDto>> SearchIssuesAsync(
        IssueSearchQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);

        var q = dbContext.ExceptionIssues.AsNoTracking();
        var filterIds = ApplicationFilterHelper.Normalize(
            query.ApplicationId,
            query.ApplicationIds
        );

        if (filterIds is { Count: > 0 })
        {
            q = q.Where(i => filterIds.Contains(i.ApplicationId));
        }

        if (query.Environment.HasValue)
        {
            q = q.Where(i => i.Application.Environment == query.Environment.Value);
        }

        if (query.Status.HasValue)
        {
            q = q.Where(i => i.Status == query.Status.Value);
        }

        if (query.RegressedOnly)
        {
            q = q.Where(i => i.IsRegressed);
        }

        if (query.SourceRole.HasValue)
        {
            q = q.Where(i => i.SourceRole == query.SourceRole.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(i =>
                i.ExceptionType.ToLower().Contains(term)
                || i.Title.ToLower().Contains(term)
                || (i.Culprit != null && i.Culprit.ToLower().Contains(term))
                || i.FingerprintHash.ToLower().Contains(term)
            );
        }

        var ordered = (query.SortBy ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "occurrences" => q.OrderByDescending(i => i.OccurrenceCount)
                .ThenByDescending(i => i.LastSeenAt),
            "firstseen" => q.OrderByDescending(i => i.FirstSeenAt),
            _ => q.OrderByDescending(i => i.LastSeenAt),
        };

        var totalCount = await q.CountAsync(cancellationToken);
        var items = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(i => MapSummary(i, i.Application.Name))
            .ToListAsync(cancellationToken);

        return new PagedResultDto<ExceptionIssueSummaryDto>(items, totalCount, page, pageSize);
    }

    public async Task<ExceptionIssueDetailDto?> GetIssueDetailAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var issue = await dbContext
            .ExceptionIssues.AsNoTracking()
            .Include(i => i.Application)
            .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

        if (issue is null)
        {
            return null;
        }

        var occurrences = await dbContext
            .ExceptionOccurrences.AsNoTracking()
            .Where(o => o.ExceptionIssueId == id)
            .OrderByDescending(o => o.Timestamp)
            .Take(20)
            .ToListAsync(cancellationToken);

        var historySince = DateTimeOffset.UtcNow.AddHours(-24);
        var recentTimestamps = await dbContext
            .ExceptionOccurrences.AsNoTracking()
            .Where(o => o.ExceptionIssueId == id && o.Timestamp >= historySince)
            .Select(o => o.Timestamp)
            .ToListAsync(cancellationToken);

        var utcNow = DateTimeOffset.UtcNow;
        var currentHour = new DateTimeOffset(
            utcNow.Year,
            utcNow.Month,
            utcNow.Day,
            utcNow.Hour,
            0,
            0,
            TimeSpan.Zero
        );
        var countsByHour = recentTimestamps
            .GroupBy(ts =>
            {
                var u = ts.ToUniversalTime();
                return new DateTimeOffset(u.Year, u.Month, u.Day, u.Hour, 0, 0, TimeSpan.Zero);
            })
            .ToDictionary(g => g.Key, g => g.Count());
        var history = Enumerable
            .Range(0, 24)
            .Select(offset =>
            {
                var bucket = currentHour.AddHours(-(23 - offset));
                return new IssueOccurrenceBucketDto(
                    bucket,
                    countsByHour.GetValueOrDefault(bucket, 0)
                );
            })
            .ToList();

        var mappedOccs = occurrences.Select(MapOccurrence).ToList();
        return new ExceptionIssueDetailDto(
            MapSummary(issue, issue.Application.Name),
            mappedOccs.FirstOrDefault(),
            mappedOccs,
            history
        );
    }

    public async Task<ExceptionIssueSummaryDto> UpdateIssueStatusAsync(
        Guid id,
        UpdateIssueStatusRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var issue =
            await dbContext
                .ExceptionIssues.Include(i => i.Application)
                .FirstOrDefaultAsync(i => i.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Exception issue '{id}' was not found.");

        issue.Status = request.Status;
        if (request.Status == ExceptionIssueStatus.Resolved)
        {
            issue.IsRegressed = false;
            issue.ResolvedInVersion = string.IsNullOrWhiteSpace(request.ResolvedInVersion)
                ? issue.LastSeenVersion
                : request.ResolvedInVersion.Trim();
        }
        else if (request.Status == ExceptionIssueStatus.Ignored)
        {
            issue.IsRegressed = false;
        }
        else if (request.Status == ExceptionIssueStatus.Open)
        {
            issue.ResolvedInVersion = null;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        try
        {
            await _broadcaster.PublishDashboardRefreshSignalAsync(
                new LiveDashboardRefreshSignalDto(
                    issue.ApplicationId,
                    DateTimeOffset.UtcNow,
                    AffectsBadgeCounts: true
                ),
                cancellationToken
            );
        }
        catch
        {
            // Live dashboard signal failures must never block issue updates
        }

        return MapSummary(issue, issue.Application.Name);
    }

    public async Task<BulkIssueStatusResultDto> BulkUpdateStatusAsync(
        BulkUpdateIssueStatusRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (request.IssueIds is null || request.IssueIds.Count == 0)
        {
            return new BulkIssueStatusResultDto(0);
        }

        var distinctIds = request.IssueIds.Distinct().ToList();
        var issues = await dbContext
            .ExceptionIssues.Where(i => distinctIds.Contains(i.Id))
            .ToListAsync(cancellationToken);

        if (issues.Count == 0)
        {
            return new BulkIssueStatusResultDto(0);
        }

        foreach (var issue in issues)
        {
            issue.Status = request.Status;
            if (request.Status == ExceptionIssueStatus.Resolved)
            {
                issue.IsRegressed = false;
                issue.ResolvedInVersion = string.IsNullOrWhiteSpace(request.ResolvedInVersion)
                    ? issue.LastSeenVersion
                    : request.ResolvedInVersion.Trim();
            }
            else if (request.Status == ExceptionIssueStatus.Ignored)
            {
                issue.IsRegressed = false;
            }
            else if (request.Status == ExceptionIssueStatus.Open)
            {
                issue.ResolvedInVersion = null;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        foreach (var appId in issues.Select(i => i.ApplicationId).Distinct())
        {
            try
            {
                await _broadcaster.PublishDashboardRefreshSignalAsync(
                    new LiveDashboardRefreshSignalDto(
                        appId,
                        DateTimeOffset.UtcNow,
                        AffectsBadgeCounts: true
                    ),
                    cancellationToken
                );
            }
            catch
            {
                // Live dashboard signal failures must never block bulk updates
            }
        }

        return new BulkIssueStatusResultDto(issues.Count);
    }

    private static ExceptionIssueSummaryDto MapSummary(ExceptionIssue i, string appName) =>
        new(
            i.Id,
            i.ApplicationId,
            appName,
            i.FingerprintHash,
            i.ExceptionType,
            i.Title,
            i.Culprit,
            i.SourceRole,
            i.Status,
            i.IsRegressed,
            i.RegressionCount,
            i.OccurrenceCount,
            i.ResolvedInVersion,
            i.LastSeenVersion,
            i.FirstSeenAt,
            i.LastSeenAt
        );

    private static ExceptionOccurrenceDto MapOccurrence(ExceptionOccurrence o)
    {
        IReadOnlyList<ResolvedStackFrameDto> frames = [];
        if (!string.IsNullOrWhiteSpace(o.ResolvedFramesJson))
        {
            try
            {
                frames =
                    JsonSerializer.Deserialize<List<ResolvedStackFrameDto>>(
                        o.ResolvedFramesJson,
                        JsonOptions
                    ) ?? [];
            }
            catch (JsonException)
            {
                frames = [];
            }
        }

        return new ExceptionOccurrenceDto(
            o.Id,
            o.ExceptionIssueId,
            o.TraceId,
            o.InboundRequestId,
            o.SourceRole,
            o.ExceptionType,
            o.Message,
            o.StackTrace,
            frames,
            o.InnerExceptionsJson,
            o.BreadcrumbsJson,
            o.RequestPath,
            o.BrowserUrl,
            o.ClientIp,
            o.UserAgent,
            o.AppVersion,
            o.Timestamp
        );
    }
}
