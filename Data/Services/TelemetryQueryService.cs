using System.Globalization;
using App.Core.Applications;
using App.Core.Common;
using App.Core.Hosts;
using App.Core.Observability;
using App.Core.Rollups;
using App.Core.Telemetry;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace App.Data.Services;

public sealed class TelemetryQueryService(
    AppDbContext dbContext,
    IApplicationService applicationService,
    IMetricRollupService? rollupService = null,
    IMemoryCache? memoryCache = null,
    ILogger<TelemetryQueryService>? logger = null
) : ITelemetryQueryService
{
    internal const string RollupRefreshGateCacheKey = "lenser:timeseries:rollup-gate";

    public async Task<ObservabilityOverviewDto> GetOverviewAsync(
        Guid? applicationId = null,
        ApplicationEnvironment? environment = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    )
    {
        var windowEnd = to ?? DateTimeOffset.UtcNow;
        var windowStart = from ?? windowEnd.AddHours(-24);
        var filterIds = ApplicationFilterHelper.Normalize(applicationId, applicationIds);

        var apps = await applicationService.GetApplicationsAsync(environment, cancellationToken);
        if (filterIds is { Count: > 0 })
        {
            apps = apps.Where(a => filterIds.Contains(a.Id)).ToList();
        }

        var reqQuery = dbContext
            .InboundRequestEvents.AsNoTracking()
            .Where(r => r.Timestamp >= windowStart && r.Timestamp <= windowEnd);

        var logQuery = dbContext
            .LogEntries.AsNoTracking()
            .Where(l => l.Timestamp >= windowStart && l.Timestamp <= windowEnd);

        var hostQuery = dbContext.HostNodes.AsNoTracking().Where(h => h.IsOnline);

        if (filterIds is { Count: > 0 })
        {
            reqQuery = reqQuery.Where(r => filterIds.Contains(r.ApplicationId));
            logQuery = logQuery.Where(l => filterIds.Contains(l.ApplicationId));
            hostQuery = hostQuery.Where(h =>
                h.ApplicationId.HasValue && filterIds.Contains(h.ApplicationId.Value)
            );
        }
        else if (environment.HasValue)
        {
            reqQuery = reqQuery.Where(r => r.Application.Environment == environment.Value);
            logQuery = logQuery.Where(l => l.Application.Environment == environment.Value);
            hostQuery = hostQuery.Where(h =>
                h.Application != null && h.Application.Environment == environment.Value
            );
        }

        var totalRequests = await reqQuery.LongCountAsync(cancellationToken);
        long clientErrors = 0;
        long serverErrors = 0;
        long threatTagged = 0;
        double avgLatency = 0;
        double p95Latency = 0;

        if (totalRequests > 0)
        {
            threatTagged = await reqQuery.LongCountAsync(
                r =>
                    (r.ThreatTags & ~ThreatTagFlags.AuthFailure) != ThreatTagFlags.None
                    || (
                        (r.ThreatTags & ThreatTagFlags.AuthFailure) != ThreatTagFlags.None
                        && (
                            r.Path.StartsWith("/api/auth/")
                            || r.Path.StartsWith("/oauth/")
                            || r.Path.StartsWith("/api/oauth/")
                            || r.Path.StartsWith("/login")
                        )
                    ),
                cancellationToken
            );

            var windowSpan = windowEnd - windowStart;
            var useRollups = totalRequests > 2000 && windowSpan >= TimeSpan.FromMinutes(15);
            var rollupLoaded = false;

            if (useRollups)
            {
                var gran =
                    windowSpan > TimeSpan.FromHours(24)
                        ? MetricRollupGranularity.OneHour
                        : MetricRollupGranularity.OneMinute;
                var granMinutes = gran == MetricRollupGranularity.OneHour ? 60 : 1;
                var rollupQuery = dbContext
                    .MetricRollups.AsNoTracking()
                    .Where(r =>
                        r.Granularity == gran
                        && r.HostNodeId == null
                        && r.BucketStart >= windowStart
                        && r.BucketStart <= windowEnd
                    );

                if (filterIds is { Count: > 0 })
                {
                    rollupQuery = rollupQuery.Where(r =>
                        r.ApplicationId.HasValue && filterIds.Contains(r.ApplicationId.Value)
                    );
                }
                else if (environment.HasValue)
                {
                    rollupQuery = rollupQuery.Where(r =>
                        r.Application != null && r.Application.Environment == environment.Value
                    );
                }

                var rollups = await rollupQuery.ToListAsync(cancellationToken);
                if (rollups.Count > 0)
                {
                    rollupLoaded = true;
                    var maxBucketEnd = rollups.Max(r => r.BucketStart).AddMinutes(granMinutes);
                    var rollupReqs = rollups.Sum(r => r.RequestCount);
                    var rollup4xx = rollups.Sum(r => r.Http4xxCount);
                    var rollup5xx = rollups.Sum(r => r.Http5xxCount);
                    var reqRollups = rollups.Where(r => r.RequestCount > 0).ToList();
                    var rollupDurSum = reqRollups.Sum(r => r.AvgDurationMs * r.RequestCount);
                    var rollupP95 = reqRollups.Count > 0 ? reqRollups.Max(r => r.P95DurationMs) : 0;

                    var tailReqs = await reqQuery
                        .Where(r => r.Timestamp >= maxBucketEnd)
                        .GroupBy(_ => 1)
                        .Select(g => new
                        {
                            Count = g.LongCount(),
                            ClientErrors = g.LongCount(x =>
                                x.StatusCode >= 400 && x.StatusCode < 500
                            ),
                            ServerErrors = g.LongCount(x => x.StatusCode >= 500),
                            SumDuration = g.Sum(x => x.DurationMs),
                        })
                        .FirstOrDefaultAsync(cancellationToken);

                    var tailCount = tailReqs?.Count ?? 0;
                    var combinedCount = rollupReqs + tailCount;
                    clientErrors = rollup4xx + (tailReqs?.ClientErrors ?? 0);
                    serverErrors = rollup5xx + (tailReqs?.ServerErrors ?? 0);
                    avgLatency =
                        combinedCount > 0
                            ? Math.Round(
                                (rollupDurSum + (tailReqs?.SumDuration ?? 0)) / combinedCount,
                                2
                            )
                            : 0;
                    p95Latency = Math.Round(rollupP95, 2);
                }
            }

            if (!rollupLoaded)
            {
                var agg = await reqQuery
                    .GroupBy(_ => 1)
                    .Select(g => new
                    {
                        ClientErrors = g.LongCount(x => x.StatusCode >= 400 && x.StatusCode < 500),
                        ServerErrors = g.LongCount(x => x.StatusCode >= 500),
                        AvgDuration = g.Average(x => x.DurationMs),
                    })
                    .FirstOrDefaultAsync(cancellationToken);

                if (agg is not null)
                {
                    clientErrors = agg.ClientErrors;
                    serverErrors = agg.ServerErrors;
                    avgLatency = Math.Round(agg.AvgDuration, 2);
                }

                var durations = await reqQuery
                    .OrderByDescending(r => r.Timestamp)
                    .Take(5000)
                    .Select(r => r.DurationMs)
                    .ToListAsync(cancellationToken);
                durations.Sort();
                p95Latency =
                    durations.Count > 0
                        ? Math.Round(ApplicationService.ComputePercentile(durations, 0.95), 2)
                        : 0;
            }
        }

        var errorRate =
            totalRequests > 0 ? Math.Round((double)serverErrors / totalRequests * 100.0, 2) : 0;

        var warningAndErrorLogs = await logQuery.LongCountAsync(
            l => l.Level >= TelemetryLogLevel.Warning,
            cancellationToken
        );

        var onlineHostNodes = await hostQuery
            .Select(h => new { h.HostName, h.PhysicalHostName })
            .ToListAsync(cancellationToken);
        var onlineHosts = onlineHostNodes
            .Select(h => HostGroupingHelper.NormalizeGroupKey(h.HostName, h.PhysicalHostName))
            .Distinct(StringComparer.Ordinal)
            .Count();

        var recentRequests = await reqQuery
            .OrderByDescending(r => r.Timestamp)
            .Take(8)
            .Select(r => new InboundRequestSummaryDto(
                r.Id,
                r.TraceId,
                r.SpanId,
                r.ApplicationId,
                r.Application.Name,
                r.Timestamp,
                r.Method,
                r.RouteTemplate,
                r.Path,
                r.QueryString,
                r.StatusCode,
                r.DurationMs,
                r.ClientIp,
                r.ThreatTags,
                ThreatTagClassifier.ToTagNames(r.ThreatTags)
            ))
            .ToListAsync(cancellationToken);

        var recentLogs = await logQuery
            .OrderByDescending(l => l.Timestamp)
            .Take(8)
            .Select(l => new LogEntryDto(
                l.Id,
                l.ApplicationId,
                l.Application.Name,
                l.SourceRole,
                l.Level,
                l.Category,
                l.Message,
                l.MessageTemplate,
                l.PropertiesJson,
                l.TraceId,
                l.SpanId,
                l.AppVersion,
                l.Timestamp
            ))
            .ToListAsync(cancellationToken);

        return new ObservabilityOverviewDto(
            apps.Count,
            apps.Count(a => a.HealthStatus == ApplicationHealthStatus.Healthy),
            onlineHosts,
            totalRequests,
            clientErrors,
            serverErrors,
            errorRate,
            avgLatency,
            p95Latency,
            threatTagged,
            warningAndErrorLogs,
            apps,
            recentRequests,
            recentLogs
        );
    }

    public async Task<PagedResultDto<InboundRequestSummaryDto>> SearchInboundRequestsAsync(
        InboundRequestQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);

        var reqQuery = dbContext.InboundRequestEvents.AsNoTracking();
        var filterIds = ApplicationFilterHelper.Normalize(
            query.ApplicationId,
            query.ApplicationIds
        );

        if (filterIds is { Count: > 0 })
        {
            reqQuery = reqQuery.Where(r => filterIds.Contains(r.ApplicationId));
        }

        if (query.Environment.HasValue)
        {
            reqQuery = reqQuery.Where(r => r.Application.Environment == query.Environment.Value);
        }

        if (query.From.HasValue)
        {
            reqQuery = reqQuery.Where(r => r.Timestamp >= query.From.Value);
        }

        if (query.To.HasValue)
        {
            reqQuery = reqQuery.Where(r => r.Timestamp <= query.To.Value);
        }

        if (query.StatusCode.HasValue)
        {
            reqQuery = reqQuery.Where(r => r.StatusCode == query.StatusCode.Value);
        }
        else if (!string.IsNullOrWhiteSpace(query.StatusGroup))
        {
            switch (query.StatusGroup.Trim().ToLowerInvariant())
            {
                case "2xx":
                    reqQuery = reqQuery.Where(r => r.StatusCode >= 200 && r.StatusCode < 300);
                    break;
                case "3xx":
                    reqQuery = reqQuery.Where(r => r.StatusCode >= 300 && r.StatusCode < 400);
                    break;
                case "4xx":
                    reqQuery = reqQuery.Where(r => r.StatusCode >= 400 && r.StatusCode < 500);
                    break;
                case "5xx":
                    reqQuery = reqQuery.Where(r => r.StatusCode >= 500);
                    break;
            }
        }

        if (!string.IsNullOrWhiteSpace(query.Method))
        {
            var method = query.Method.Trim().ToUpperInvariant();
            reqQuery = reqQuery.Where(r => r.Method == method);
        }

        if (!string.IsNullOrWhiteSpace(query.ClientIp))
        {
            var ip = query.ClientIp.Trim();
            reqQuery = reqQuery.Where(r => r.ClientIp == ip);
        }

        if (!string.IsNullOrWhiteSpace(query.TraceId))
        {
            var traceId = query.TraceId.Trim().ToLowerInvariant();
            reqQuery = reqQuery.Where(r => r.TraceId == traceId);
        }

        if (query.ThreatOnly)
        {
            reqQuery = reqQuery.Where(r => r.ThreatTags != ThreatTagFlags.None);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            reqQuery = reqQuery.Where(r =>
                r.Path.ToLower().Contains(term)
                || (r.RouteTemplate != null && r.RouteTemplate.ToLower().Contains(term))
                || r.TraceId.ToLower().Contains(term)
                || (r.ClientIp != null && r.ClientIp.ToLower().Contains(term))
                || (r.UserAgent != null && r.UserAgent.ToLower().Contains(term))
            );
        }

        var totalCount = await reqQuery.CountAsync(cancellationToken);
        var items = await reqQuery
            .OrderByDescending(r => r.Timestamp)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(r => new InboundRequestSummaryDto(
                r.Id,
                r.TraceId,
                r.SpanId,
                r.ApplicationId,
                r.Application.Name,
                r.Timestamp,
                r.Method,
                r.RouteTemplate,
                r.Path,
                r.QueryString,
                r.StatusCode,
                r.DurationMs,
                r.ClientIp,
                r.ThreatTags,
                ThreatTagClassifier.ToTagNames(r.ThreatTags)
            ))
            .ToListAsync(cancellationToken);

        return new PagedResultDto<InboundRequestSummaryDto>(items, totalCount, page, pageSize);
    }

    public async Task<InboundRequestDetailDto?> GetInboundRequestByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return await dbContext
            .InboundRequestEvents.AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new InboundRequestDetailDto(
                r.Id,
                r.TraceId,
                r.SpanId,
                r.ParentSpanId,
                r.ApplicationId,
                r.Application.Name,
                r.HostNodeId,
                r.HostNode != null ? r.HostNode.HostName : null,
                r.Timestamp,
                r.Method,
                r.RouteTemplate,
                r.Path,
                r.QueryString,
                r.StatusCode,
                r.DurationMs,
                r.ClientIp,
                r.UserAgent,
                r.AuthenticatedUserId,
                r.RequestHeadersJson,
                r.ResponseHeadersJson,
                r.RequestBody,
                r.ResponseBody,
                r.RequestSizeBytes,
                r.ResponseSizeBytes,
                r.IsBodyTruncated,
                r.ThreatTags,
                ThreatTagClassifier.ToTagNames(r.ThreatTags),
                r.AppVersion
            ))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<PagedResultDto<LogEntryDto>> SearchLogsAsync(
        LogEntryQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);

        var logQuery = dbContext.LogEntries.AsNoTracking();
        var filterIds = ApplicationFilterHelper.Normalize(
            query.ApplicationId,
            query.ApplicationIds
        );

        if (filterIds is { Count: > 0 })
        {
            logQuery = logQuery.Where(l => filterIds.Contains(l.ApplicationId));
        }

        if (query.Environment.HasValue)
        {
            logQuery = logQuery.Where(l => l.Application.Environment == query.Environment.Value);
        }

        if (query.From.HasValue)
        {
            logQuery = logQuery.Where(l => l.Timestamp >= query.From.Value);
        }

        if (query.To.HasValue)
        {
            logQuery = logQuery.Where(l => l.Timestamp <= query.To.Value);
        }

        if (query.MinLevel.HasValue)
        {
            logQuery = logQuery.Where(l => l.Level >= query.MinLevel.Value);
        }

        if (query.SourceRole.HasValue)
        {
            logQuery = logQuery.Where(l => l.SourceRole == query.SourceRole.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.TraceId))
        {
            var traceId = query.TraceId.Trim().ToLowerInvariant();
            logQuery = logQuery.Where(l => l.TraceId == traceId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            logQuery = logQuery.Where(l =>
                l.Message.ToLower().Contains(term)
                || l.Category.ToLower().Contains(term)
                || (l.TraceId != null && l.TraceId.ToLower().Contains(term))
            );
        }

        var totalCount = await logQuery.CountAsync(cancellationToken);
        var items = await logQuery
            .OrderByDescending(l => l.Timestamp)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(l => new LogEntryDto(
                l.Id,
                l.ApplicationId,
                l.Application.Name,
                l.SourceRole,
                l.Level,
                l.Category,
                l.Message,
                l.MessageTemplate,
                l.PropertiesJson,
                l.TraceId,
                l.SpanId,
                l.AppVersion,
                l.Timestamp
            ))
            .ToListAsync(cancellationToken);

        return new PagedResultDto<LogEntryDto>(items, totalCount, page, pageSize);
    }

    public async Task<PagedResultDto<TraceSummaryDto>> SearchTracesAsync(
        TraceSearchQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var reqQuery = dbContext.InboundRequestEvents.AsNoTracking();
        var filterIds = ApplicationFilterHelper.Normalize(
            query.ApplicationId,
            query.ApplicationIds
        );
        if (filterIds is { Count: > 0 })
        {
            reqQuery = reqQuery.Where(r => filterIds.Contains(r.ApplicationId));
        }

        if (query.Environment.HasValue)
        {
            reqQuery = reqQuery.Where(r => r.Application.Environment == query.Environment.Value);
        }

        if (query.From.HasValue)
        {
            reqQuery = reqQuery.Where(r => r.Timestamp >= query.From.Value);
        }

        if (query.To.HasValue)
        {
            reqQuery = reqQuery.Where(r => r.Timestamp <= query.To.Value);
        }

        if (query.MinDurationMs.HasValue)
        {
            reqQuery = reqQuery.Where(r => r.DurationMs >= query.MinDurationMs.Value);
        }

        if (query.ErrorsOnly)
        {
            reqQuery = reqQuery.Where(r =>
                r.StatusCode >= 400
                || dbContext.DependencySpans.Any(s => s.TraceId == r.TraceId && !s.Success)
                || dbContext.LogEntries.Any(l =>
                    l.TraceId == r.TraceId && l.Level >= TelemetryLogLevel.Error
                )
            );
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            reqQuery = reqQuery.Where(r =>
                r.TraceId.ToLower().Contains(term)
                || r.Path.ToLower().Contains(term)
                || (r.RouteTemplate != null && r.RouteTemplate.ToLower().Contains(term))
            );
        }

        var reqTraceGroups = reqQuery
            .GroupBy(r => r.TraceId)
            .Select(g => new
            {
                TraceId = g.Key,
                StartedAt = g.Min(x => x.Timestamp),
                TotalDurationMs = g.Max(x => x.DurationMs),
                RequestCount = g.Count(),
                MaxStatusCode = g.Max(x => x.StatusCode),
            });

        var reqTraceTotal = await reqTraceGroups.CountAsync(cancellationToken);

        var includeSpanOnly = !query.ErrorsOnly && !query.MinDurationMs.HasValue;
        var spanOnlyTotal = 0;
        IQueryable<Entities.DependencySpan>? spanOnlyFiltered = null;
        if (includeSpanOnly)
        {
            var spanBase = dbContext.DependencySpans.AsNoTracking();
            if (filterIds is { Count: > 0 })
            {
                spanBase = spanBase.Where(s => filterIds.Contains(s.ApplicationId));
            }
            if (query.Environment.HasValue)
            {
                spanBase = spanBase.Where(s =>
                    s.Application.Environment == query.Environment.Value
                );
            }
            if (query.From.HasValue)
            {
                spanBase = spanBase.Where(s => s.Timestamp >= query.From.Value);
            }
            if (query.To.HasValue)
            {
                spanBase = spanBase.Where(s => s.Timestamp <= query.To.Value);
            }
            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var term = query.Search.Trim().ToLowerInvariant();
                spanBase = spanBase.Where(s =>
                    s.TraceId.ToLower().Contains(term) || s.OperationName.ToLower().Contains(term)
                );
            }
            spanOnlyFiltered = ApplyNoInboundRequestFilter(spanBase, query.From, query.To);
            spanOnlyTotal = await spanOnlyFiltered
                .GroupBy(s => s.TraceId)
                .CountAsync(cancellationToken);
        }

        var totalCount = reqTraceTotal + spanOnlyTotal;
        var skip = (page - 1) * pageSize;

        var combinedSlots =
            new List<(
                string TraceId,
                DateTimeOffset StartedAt,
                double TotalDurationMs,
                int RequestCount,
                bool HasReqErrors,
                bool IsSpanOnly
            )>();

        if (spanOnlyTotal == 0 || spanOnlyFiltered is null)
        {
            var pagedReqGroups = await reqTraceGroups
                .OrderByDescending(g => g.StartedAt)
                .Skip(skip)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            foreach (var g in pagedReqGroups)
            {
                combinedSlots.Add(
                    (
                        g.TraceId,
                        g.StartedAt,
                        g.TotalDurationMs,
                        g.RequestCount,
                        g.MaxStatusCode >= 400,
                        false
                    )
                );
            }
        }
        else if (skip + pageSize <= 500)
        {
            var fetchWindow = skip + pageSize;
            var topReqGroups = await reqTraceGroups
                .OrderByDescending(g => g.StartedAt)
                .Take(fetchWindow)
                .ToListAsync(cancellationToken);

            var topSpanSource = spanOnlyFiltered;
            if (topReqGroups.Count == fetchWindow)
            {
                var candidateFloor = topReqGroups[^1].StartedAt.AddMinutes(-15);
                if (!query.From.HasValue || candidateFloor > query.From.Value)
                {
                    topSpanSource = topSpanSource.Where(s => s.Timestamp >= candidateFloor);
                }
            }

            var topSpanGroups = await topSpanSource
                .GroupBy(s => s.TraceId)
                .Select(g => new { TraceId = g.Key, StartedAt = g.Min(x => x.Timestamp) })
                .OrderByDescending(g => g.StartedAt)
                .Take(fetchWindow)
                .ToListAsync(cancellationToken);

            combinedSlots = topReqGroups
                .Select(g =>
                    (
                        g.TraceId,
                        g.StartedAt,
                        g.TotalDurationMs,
                        g.RequestCount,
                        g.MaxStatusCode >= 400,
                        false
                    )
                )
                .Concat(topSpanGroups.Select(g => (g.TraceId, g.StartedAt, 0.0, 0, false, true)))
                .OrderByDescending(x => x.StartedAt)
                .Skip(skip)
                .Take(pageSize)
                .ToList();
        }
        else
        {
            var pagedReqGroups = await reqTraceGroups
                .OrderByDescending(g => g.StartedAt)
                .Skip(skip)
                .Take(pageSize)
                .ToListAsync(cancellationToken);
            foreach (var g in pagedReqGroups)
            {
                combinedSlots.Add(
                    (
                        g.TraceId,
                        g.StartedAt,
                        g.TotalDurationMs,
                        g.RequestCount,
                        g.MaxStatusCode >= 400,
                        false
                    )
                );
            }

            if (combinedSlots.Count < pageSize)
            {
                var spanSkip = Math.Max(0, skip - reqTraceTotal);
                var spanTake = pageSize - combinedSlots.Count;
                var pagedSpanGroups = await spanOnlyFiltered
                    .GroupBy(s => s.TraceId)
                    .Select(g => new { TraceId = g.Key, StartedAt = g.Min(x => x.Timestamp) })
                    .OrderByDescending(g => g.StartedAt)
                    .Skip(spanSkip)
                    .Take(spanTake)
                    .ToListAsync(cancellationToken);
                foreach (var g in pagedSpanGroups)
                {
                    combinedSlots.Add((g.TraceId, g.StartedAt, 0.0, 0, false, true));
                }
            }
        }

        var traceIds = combinedSlots.Select(t => t.TraceId).ToList();
        var reqTraceIds = combinedSlots.Where(t => !t.IsSpanOnly).Select(t => t.TraceId).ToList();

        var rootRequestCandidates =
            reqTraceIds.Count > 0
                ? await dbContext
                    .InboundRequestEvents.AsNoTracking()
                    .Where(r => reqTraceIds.Contains(r.TraceId))
                    .OrderBy(r => r.Timestamp)
                    .Select(r => new
                    {
                        r.TraceId,
                        r.ApplicationId,
                        ApplicationName = r.Application.Name,
                        r.Method,
                        r.RouteTemplate,
                        r.Path,
                        r.StatusCode,
                    })
                    .ToListAsync(cancellationToken)
                : [];
        var rootByTrace = rootRequestCandidates
            .GroupBy(r => r.TraceId)
            .ToDictionary(g => g.Key, g => g.First());

        var spans =
            traceIds.Count > 0
                ? await dbContext
                    .DependencySpans.AsNoTracking()
                    .Include(s => s.Application)
                    .Where(s => traceIds.Contains(s.TraceId))
                    .OrderBy(s => s.Timestamp)
                    .Select(s => new
                    {
                        s.TraceId,
                        s.SpanId,
                        s.SpanKind,
                        s.ApplicationId,
                        ApplicationName = s.Application.Name,
                        s.OperationName,
                        s.DurationMs,
                        s.StatusCode,
                        s.Success,
                        s.MetadataJson,
                    })
                    .ToListAsync(cancellationToken)
                : [];

        var logCounts =
            traceIds.Count > 0
                ? await dbContext
                    .LogEntries.AsNoTracking()
                    .Where(l => l.TraceId != null && traceIds.Contains(l.TraceId))
                    .GroupBy(l => l.TraceId!)
                    .Select(g => new
                    {
                        TraceId = g.Key,
                        Count = g.Count(),
                        HasError = g.Any(l => l.Level >= TelemetryLogLevel.Error),
                    })
                    .ToDictionaryAsync(x => x.TraceId, cancellationToken)
                : [];

        var spansByTrace = spans.GroupBy(s => s.TraceId).ToDictionary(g => g.Key, g => g.ToList());

        var summaries = combinedSlots
            .Select(item =>
            {
                var traceSpans = spansByTrace.GetValueOrDefault(item.TraceId) ?? [];
                var logStat = logCounts.GetValueOrDefault(item.TraceId);
                var nPlusOne = SqlNPlusOneDetector.Detect(
                    traceSpans.Select(s => new SqlNPlusOneDetector.SqlSpanInput(
                        s.SpanId,
                        s.SpanKind,
                        s.OperationName,
                        s.DurationMs,
                        s.MetadataJson
                    ))
                );
                var dupSqlCount = nPlusOne.Sum(s => s.ExecutionCount);

                if (!item.IsSpanOnly && rootByTrace.TryGetValue(item.TraceId, out var root))
                {
                    return new TraceSummaryDto(
                        item.TraceId,
                        root.ApplicationId,
                        root.ApplicationName,
                        $"{root.Method} {root.RouteTemplate ?? root.Path}",
                        root.Method,
                        root.StatusCode,
                        Math.Round(item.TotalDurationMs, 2),
                        item.RequestCount + traceSpans.Count,
                        traceSpans.Count(s => s.SpanKind == DependencySpanKind.EfCoreSql),
                        traceSpans.Count(s =>
                            s.SpanKind == DependencySpanKind.HttpClient
                            || s.SpanKind == DependencySpanKind.BrowserHttp
                        ),
                        logStat?.Count ?? 0,
                        item.HasReqErrors
                            || traceSpans.Any(s => !s.Success)
                            || (logStat?.HasError ?? false),
                        item.StartedAt,
                        dupSqlCount,
                        nPlusOne.Count > 0
                    );
                }

                var firstSpan = traceSpans.FirstOrDefault();
                var spanOnlyDurationMs = item.IsSpanOnly
                    ? (traceSpans.Count > 0 ? traceSpans.Max(s => s.DurationMs) : 0)
                    : item.TotalDurationMs;
                return new TraceSummaryDto(
                    item.TraceId,
                    firstSpan?.ApplicationId ?? Guid.Empty,
                    firstSpan?.ApplicationName ?? "Application",
                    firstSpan?.OperationName ?? "Background / Browser Trace",
                    null,
                    firstSpan?.StatusCode,
                    Math.Round(spanOnlyDurationMs, 2),
                    traceSpans.Count,
                    traceSpans.Count(s => s.SpanKind == DependencySpanKind.EfCoreSql),
                    traceSpans.Count(s =>
                        s.SpanKind == DependencySpanKind.HttpClient
                        || s.SpanKind == DependencySpanKind.BrowserHttp
                    ),
                    logStat?.Count ?? 0,
                    traceSpans.Any(s => !s.Success) || (logStat?.HasError ?? false),
                    item.StartedAt,
                    dupSqlCount,
                    nPlusOne.Count > 0
                );
            })
            .ToList();

        return new PagedResultDto<TraceSummaryDto>(summaries, totalCount, page, pageSize);
    }

    public async Task<TraceWaterfallDto?> GetTraceWaterfallAsync(
        string traceId,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(traceId))
        {
            return null;
        }

        var normalizedTraceId = traceId.Trim().ToLowerInvariant();

        var requests = await dbContext
            .InboundRequestEvents.AsNoTracking()
            .Include(r => r.Application)
            .Where(r => r.TraceId == normalizedTraceId)
            .OrderBy(r => r.Timestamp)
            .ToListAsync(cancellationToken);

        var spans = await dbContext
            .DependencySpans.AsNoTracking()
            .Include(s => s.Application)
            .Where(s => s.TraceId == normalizedTraceId)
            .OrderBy(s => s.Timestamp)
            .ToListAsync(cancellationToken);

        var logs = await dbContext
            .LogEntries.AsNoTracking()
            .Include(l => l.Application)
            .Where(l => l.TraceId == normalizedTraceId)
            .OrderBy(l => l.Timestamp)
            .Select(l => new LogEntryDto(
                l.Id,
                l.ApplicationId,
                l.Application.Name,
                l.SourceRole,
                l.Level,
                l.Category,
                l.Message,
                l.MessageTemplate,
                l.PropertiesJson,
                l.TraceId,
                l.SpanId,
                l.AppVersion,
                l.Timestamp
            ))
            .ToListAsync(cancellationToken);

        if (requests.Count == 0 && spans.Count == 0 && logs.Count == 0)
        {
            return null;
        }

        var rawNodes = new List<RawSpanNode>(requests.Count + spans.Count);
        foreach (var r in requests)
        {
            rawNodes.Add(
                new RawSpanNode(
                    r.SpanId,
                    r.ParentSpanId,
                    "InboundRequest",
                    r.ApplicationId,
                    r.Application.Name,
                    $"{r.Method} {r.RouteTemplate ?? r.Path}",
                    r.Path,
                    r.Method,
                    r.StatusCode,
                    r.StatusCode < 500,
                    r.Timestamp,
                    r.DurationMs,
                    null,
                    r.Id
                )
            );
        }

        foreach (var s in spans)
        {
            rawNodes.Add(
                new RawSpanNode(
                    s.SpanId,
                    s.ParentSpanId,
                    s.SpanKind.ToString(),
                    s.ApplicationId,
                    s.Application.Name,
                    s.OperationName,
                    s.Target,
                    null,
                    s.StatusCode,
                    s.Success,
                    s.Timestamp,
                    s.DurationMs,
                    s.MetadataJson,
                    null
                )
            );
        }

        DateTimeOffset startedAt;
        if (rawNodes.Count > 0)
        {
            startedAt = rawNodes.Min(n => n.Timestamp);
        }
        else
        {
            startedAt = logs.Min(l => l.Timestamp);
        }

        var exceptions = await dbContext
            .ExceptionOccurrences.AsNoTracking()
            .Where(o => o.TraceId == normalizedTraceId)
            .OrderBy(o => o.Timestamp)
            .Select(o => new TraceExceptionSummaryDto(
                o.Id,
                o.ExceptionIssueId,
                o.ExceptionType,
                o.Message,
                o.InboundRequest != null ? o.InboundRequest.SpanId : null,
                o.ExceptionIssue.Culprit,
                o.Timestamp
            ))
            .ToListAsync(cancellationToken);

        var nPlusOneSuspects = SqlNPlusOneDetector.Detect(
            spans.Select(s => new SqlNPlusOneDetector.SqlSpanInput(
                s.SpanId,
                s.SpanKind,
                s.OperationName,
                s.DurationMs,
                s.MetadataJson
            ))
        );

        var orderedNodes = BuildDepthOrderedWaterfall(rawNodes, startedAt);
        var totalDurationMs =
            orderedNodes.Count > 0
                ? Math.Round(orderedNodes.Max(n => n.StartOffsetMs + n.DurationMs), 2)
                : 0;
        var errorCount =
            orderedNodes.Count(n => !n.Success || (n.StatusCode is >= 400))
            + logs.Count(l => l.Level >= TelemetryLogLevel.Error)
            + exceptions.Count;

        return new TraceWaterfallDto(
            normalizedTraceId,
            startedAt,
            totalDurationMs,
            orderedNodes.Count,
            errorCount,
            orderedNodes,
            logs,
            exceptions,
            nPlusOneSuspects
        );
    }

    private static List<TraceWaterfallNodeDto> BuildDepthOrderedWaterfall(
        List<RawSpanNode> rawNodes,
        DateTimeOffset startedAt
    )
    {
        if (rawNodes.Count == 0)
        {
            return [];
        }

        var bySpanId = new Dictionary<string, RawSpanNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in rawNodes)
        {
            bySpanId.TryAdd(node.SpanId, node);
        }

        var childrenByParent = new Dictionary<string, List<RawSpanNode>>(
            StringComparer.OrdinalIgnoreCase
        );
        var roots = new List<RawSpanNode>();

        foreach (var node in rawNodes.OrderBy(n => n.Timestamp))
        {
            if (
                !string.IsNullOrWhiteSpace(node.ParentSpanId)
                && !string.Equals(
                    node.ParentSpanId,
                    node.SpanId,
                    StringComparison.OrdinalIgnoreCase
                )
                && bySpanId.ContainsKey(node.ParentSpanId)
            )
            {
                if (!childrenByParent.TryGetValue(node.ParentSpanId, out var list))
                {
                    list = [];
                    childrenByParent[node.ParentSpanId] = list;
                }
                list.Add(node);
            }
            else
            {
                roots.Add(node);
            }
        }

        var result = new List<TraceWaterfallNodeDto>(rawNodes.Count);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Visit(RawSpanNode node, int depth, double parentStartOffsetMs)
        {
            if (!visited.Add(node.SpanId))
            {
                return;
            }

            var rawOffset = Math.Max(0, (node.Timestamp - startedAt).TotalMilliseconds);
            var startOffset = depth > 0 ? Math.Max(parentStartOffsetMs, rawOffset) : rawOffset;
            result.Add(
                new TraceWaterfallNodeDto(
                    node.SpanId,
                    node.ParentSpanId,
                    depth,
                    node.Kind,
                    node.ApplicationId,
                    node.ApplicationName,
                    node.OperationName,
                    node.Target,
                    node.Method,
                    node.StatusCode,
                    node.Success,
                    node.Timestamp,
                    Math.Round(startOffset, 2),
                    Math.Round(node.DurationMs, 2),
                    node.MetadataJson,
                    node.InboundRequestId
                )
            );

            if (childrenByParent.TryGetValue(node.SpanId, out var children))
            {
                foreach (var child in children.OrderBy(c => c.Timestamp))
                {
                    Visit(child, depth + 1, startOffset);
                }
            }
        }

        foreach (var root in roots.OrderBy(r => r.Timestamp))
        {
            Visit(root, 0, 0);
        }

        // Guard against disconnected cycles
        foreach (var remaining in rawNodes.OrderBy(r => r.Timestamp))
        {
            if (!visited.Contains(remaining.SpanId))
            {
                Visit(remaining, 0, 0);
            }
        }

        return result;
    }

    internal static bool IsAuthEndpointPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return path.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/oauth/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/oauth/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/login", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<TelemetryTimeSeriesDto> GetTimeSeriesAsync(
        Guid? applicationId = null,
        int windowMinutes = 60,
        IReadOnlyList<Guid>? applicationIds = null,
        int? bucketMinutes = null,
        CancellationToken cancellationToken = default,
        ApplicationEnvironment? environment = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null
    )
    {
        var now = DateTimeOffset.UtcNow;
        var anchorEnd = to ?? now;
        var effectiveWindowMinutes =
            from.HasValue && anchorEnd > from.Value
                ? (int)Math.Ceiling((anchorEnd - from.Value).TotalMinutes)
                : windowMinutes;
        var clampedWindow = Math.Clamp(effectiveWindowMinutes, 5, 60 * 24 * 90);
        var effectiveBucketMinutes = TimeSeriesBucketHelper.ResolveBucketMinutes(
            clampedWindow,
            bucketMinutes
        );
        var gran =
            effectiveBucketMinutes < 60
                ? MetricRollupGranularity.OneMinute
                : MetricRollupGranularity.OneHour;
        var bucketCount = Math.Max(
            1,
            (int)Math.Ceiling((double)clampedWindow / effectiveBucketMinutes)
        );
        var endBucket = TimeSeriesBucketHelper.FloorToBucketMinutes(
            anchorEnd,
            effectiveBucketMinutes
        );
        var startBucket = endBucket.AddMinutes(-(long)(bucketCount - 1) * effectiveBucketMinutes);
        var bucketQueryEnd = endBucket.AddMinutes(effectiveBucketMinutes);
        var filterIds = ApplicationFilterHelper.Normalize(applicationId, applicationIds);

        var refreshedRecent = false;
        if (
            rollupService is not null
            && anchorEnd >= now.AddMinutes(-90)
            && (memoryCache is null || !memoryCache.TryGetValue(RollupRefreshGateCacheKey, out _))
        )
        {
            try
            {
                await rollupService.RefreshRollupsAsync(
                    now.AddMinutes(-Math.Min(clampedWindow, 60)),
                    now.AddMinutes(1),
                    cancellationToken
                );
                refreshedRecent = true;
                memoryCache?.Set(RollupRefreshGateCacheKey, true, TimeSpan.FromSeconds(15));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(
                    ex,
                    "On-demand metric rollup refresh failed; serving existing rollups."
                );
            }
        }

        async Task<List<MetricRollup>> LoadRollupBucketsAsync()
        {
            var query = dbContext
                .MetricRollups.AsNoTracking()
                .Where(r =>
                    r.Granularity == gran
                    && r.BucketStart >= startBucket
                    && r.BucketStart < bucketQueryEnd
                    && r.HostNodeId == null
                );

            if (filterIds is { Count: > 0 })
            {
                query = query.Where(r =>
                    r.ApplicationId.HasValue && filterIds.Contains(r.ApplicationId.Value)
                );
            }
            else if (environment.HasValue)
            {
                query = query.Where(r =>
                    r.Application != null && r.Application.Environment == environment.Value
                );
            }

            return await query.OrderBy(r => r.BucketStart).ToListAsync(cancellationToken);
        }

        var rawBuckets = await LoadRollupBucketsAsync();

        if (rawBuckets.Count == 0 && rollupService is not null)
        {
            var catchUpFloor = now.AddDays(-7);
            var catchUpStart = startBucket > catchUpFloor ? startBucket : catchUpFloor;
            var catchUpMax = now.AddMinutes(1);
            var catchUpEnd = bucketQueryEnd < catchUpMax ? bucketQueryEnd : catchUpMax;

            if (catchUpEnd > catchUpStart)
            {
                var rawReqCheck = dbContext
                    .InboundRequestEvents.AsNoTracking()
                    .Where(r => r.Timestamp >= catchUpStart && r.Timestamp <= catchUpEnd);
                var rawSampleCheck = dbContext
                    .MetricSamples.AsNoTracking()
                    .Where(m =>
                        m.ApplicationId.HasValue
                        && m.Timestamp >= catchUpStart
                        && m.Timestamp <= catchUpEnd
                    );

                if (filterIds is { Count: > 0 })
                {
                    rawReqCheck = rawReqCheck.Where(r => filterIds.Contains(r.ApplicationId));
                    rawSampleCheck = rawSampleCheck.Where(m =>
                        filterIds.Contains(m.ApplicationId!.Value)
                    );
                }
                else if (environment.HasValue)
                {
                    rawReqCheck = rawReqCheck.Where(r =>
                        r.Application.Environment == environment.Value
                    );
                    rawSampleCheck = rawSampleCheck.Where(m =>
                        m.Application != null && m.Application.Environment == environment.Value
                    );
                }

                var hasRawData =
                    await rawReqCheck.AnyAsync(cancellationToken)
                    || await rawSampleCheck.AnyAsync(cancellationToken);

                if (
                    hasRawData
                    && (
                        !refreshedRecent
                        || catchUpStart < now.AddMinutes(-Math.Min(clampedWindow, 60))
                    )
                )
                {
                    try
                    {
                        await rollupService.RefreshRollupsAsync(
                            catchUpStart,
                            catchUpEnd,
                            cancellationToken
                        );
                        rawBuckets = await LoadRollupBucketsAsync();
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger?.LogWarning(
                            ex,
                            "Empty-window metric rollup catch-up failed for {Start}..{End}.",
                            catchUpStart,
                            catchUpEnd
                        );
                    }
                }
            }
        }

        if (rawBuckets.Count == 0)
        {
            return new TelemetryTimeSeriesDto(gran, clampedWindow, [], effectiveBucketMinutes);
        }

        var dedupedBuckets = rawBuckets
            .GroupBy(r => (r.ApplicationId, r.Granularity, r.BucketStart))
            .Select(g => g.OrderByDescending(r => r.UpdatedAt).First())
            .ToList();

        var aggregatedByBucket = dedupedBuckets
            .GroupBy(r =>
                TimeSeriesBucketHelper.FloorToBucketMinutes(r.BucketStart, effectiveBucketMinutes)
            )
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var list = g.ToList();
                    var totalReqs = list.Sum(x => x.RequestCount);
                    var reqBuckets = list.Where(x => x.RequestCount > 0).ToList();
                    var avgDur =
                        totalReqs > 0
                            ? reqBuckets.Sum(x => x.AvgDurationMs * x.RequestCount) / totalReqs
                            : 0;
                    var p50Dur =
                        totalReqs > 0
                            ? reqBuckets.Sum(x => x.P50DurationMs * x.RequestCount) / totalReqs
                            : 0;
                    var sampleBuckets = list.Where(x => x.SampleCount > 0).ToList();
                    var totalSamples = sampleBuckets.Sum(x => x.SampleCount);

                    var lcpBuckets = list.Where(x => x.AvgLcpMs.HasValue).ToList();
                    var lcpWeight = lcpBuckets.Sum(x => Math.Max(1, x.WebVitalSampleCount));
                    var inpBuckets = list.Where(x => x.AvgInpMs.HasValue).ToList();
                    var inpWeight = inpBuckets.Sum(x => Math.Max(1, x.WebVitalSampleCount));
                    var clsBuckets = list.Where(x => x.AvgClsScore.HasValue).ToList();
                    var clsWeight = clsBuckets.Sum(x => Math.Max(1, x.WebVitalSampleCount));

                    return new TimeSeriesPointDto(
                        BucketStart: g.Key,
                        RequestCount: totalReqs,
                        Http4xxCount: list.Sum(x => x.Http4xxCount),
                        Http5xxCount: list.Sum(x => x.Http5xxCount),
                        AvgDurationMs: Math.Round(avgDur, 2),
                        P50DurationMs: Math.Round(p50Dur, 2),
                        P95DurationMs: reqBuckets.Count > 0
                            ? Math.Round(reqBuckets.Max(x => x.P95DurationMs), 2)
                            : 0,
                        P99DurationMs: reqBuckets.Count > 0
                            ? Math.Round(reqBuckets.Max(x => x.P99DurationMs), 2)
                            : 0,
                        AvgCpuPercent: totalSamples > 0
                            ? Math.Round(
                                sampleBuckets.Sum(x => x.AvgCpuPercent * x.SampleCount)
                                    / totalSamples,
                                2
                            )
                            : 0,
                        AvgRamPercent: totalSamples > 0
                            ? Math.Round(
                                sampleBuckets.Sum(x => x.AvgRamPercent * x.SampleCount)
                                    / totalSamples,
                                2
                            )
                            : 0,
                        AvgGcHeapMb: totalSamples > 0
                            ? Math.Round(
                                sampleBuckets.Sum(x => x.AvgGcHeapMb * x.SampleCount)
                                    / totalSamples,
                                2
                            )
                            : 0,
                        AvgLcpMs: lcpWeight > 0
                            ? Math.Round(
                                lcpBuckets.Sum(x =>
                                    x.AvgLcpMs!.Value * Math.Max(1, x.WebVitalSampleCount)
                                ) / lcpWeight,
                                2
                            )
                            : null,
                        AvgInpMs: inpWeight > 0
                            ? Math.Round(
                                inpBuckets.Sum(x =>
                                    x.AvgInpMs!.Value * Math.Max(1, x.WebVitalSampleCount)
                                ) / inpWeight,
                                2
                            )
                            : null,
                        AvgClsScore: clsWeight > 0
                            ? Math.Round(
                                clsBuckets.Sum(x =>
                                    x.AvgClsScore!.Value * Math.Max(1, x.WebVitalSampleCount)
                                ) / clsWeight,
                                4
                            )
                            : null
                    );
                }
            );

        var points = new List<TimeSeriesPointDto>(bucketCount);
        for (var i = 0; i < bucketCount; i++)
        {
            var bucketKey = startBucket.AddMinutes((long)i * effectiveBucketMinutes);
            points.Add(
                aggregatedByBucket.TryGetValue(bucketKey, out var point)
                    ? point
                    : new TimeSeriesPointDto(
                        BucketStart: bucketKey,
                        RequestCount: 0,
                        Http4xxCount: 0,
                        Http5xxCount: 0,
                        AvgDurationMs: 0,
                        P50DurationMs: 0,
                        P95DurationMs: 0,
                        P99DurationMs: 0,
                        AvgCpuPercent: 0,
                        AvgRamPercent: 0,
                        AvgGcHeapMb: 0,
                        AvgLcpMs: null,
                        AvgInpMs: null,
                        AvgClsScore: null
                    )
            );
        }

        return new TelemetryTimeSeriesDto(gran, clampedWindow, points, effectiveBucketMinutes);
    }

    public async Task<GlobalSearchResultDto> GlobalSearchAsync(
        string query,
        int limit = 20,
        CancellationToken cancellationToken = default
    )
    {
        var term = query.Trim();
        if (string.IsNullOrWhiteSpace(term))
        {
            return new GlobalSearchResultDto(string.Empty, []);
        }

        var lower = term.ToLowerInvariant();
        var perKind = Math.Clamp(limit / 3, 4, 10);
        var hits = new List<GlobalSearchHitDto>();

        var traces = await dbContext
            .InboundRequestEvents.AsNoTracking()
            .Where(r =>
                r.TraceId.ToLower().Contains(lower)
                || r.Path.ToLower().Contains(lower)
                || (r.ClientIp != null && r.ClientIp.ToLower().Contains(lower))
            )
            .OrderByDescending(r => r.Timestamp)
            .Select(r => new
            {
                r.TraceId,
                r.Method,
                r.Path,
                r.StatusCode,
                r.ClientIp,
                r.DurationMs,
            })
            .Take(perKind)
            .ToListAsync(cancellationToken);

        foreach (var t in traces)
        {
            hits.Add(
                new GlobalSearchHitDto(
                    Kind: "Trace",
                    Id: t.TraceId,
                    Title: $"{t.Method} {t.Path} ({t.StatusCode})",
                    Subtitle: $"Trace {t.TraceId[..Math.Min(12, t.TraceId.Length)]} · {t.ClientIp ?? "-"} · {t.DurationMs.ToString("#,0.#", CultureInfo.InvariantCulture)}ms",
                    Route: $"/traces/{t.TraceId}"
                )
            );
        }

        var issues = await dbContext
            .ExceptionIssues.AsNoTracking()
            .Where(i =>
                i.Title.ToLower().Contains(lower)
                || i.ExceptionType.ToLower().Contains(lower)
                || (i.Culprit != null && i.Culprit.ToLower().Contains(lower))
            )
            .OrderByDescending(i => i.LastSeenAt)
            .Select(i => new
            {
                i.Id,
                i.Title,
                i.Status,
                i.OccurrenceCount,
            })
            .Take(perKind)
            .ToListAsync(cancellationToken);

        foreach (var i in issues)
        {
            hits.Add(
                new GlobalSearchHitDto(
                    Kind: "Issue",
                    Id: i.Id.ToString(),
                    Title: i.Title,
                    Subtitle: $"{i.Status} · {i.OccurrenceCount.ToString("N0", CultureInfo.InvariantCulture)} occurrences",
                    Route: $"/issues/{i.Id}"
                )
            );
        }

        var hosts = await dbContext
            .HostNodes.AsNoTracking()
            .Where(h =>
                h.HostName.ToLower().Contains(lower)
                || (h.PhysicalHostName != null && h.PhysicalHostName.ToLower().Contains(lower))
                || h.InstanceId.ToLower().Contains(lower)
                || (h.CpuModel != null && h.CpuModel.ToLower().Contains(lower))
            )
            .OrderByDescending(h => h.LastHeartbeatAt)
            .Select(h => new
            {
                h.Id,
                h.HostName,
                h.PhysicalHostName,
                h.Role,
                h.OsDescription,
            })
            .Take(perKind)
            .ToListAsync(cancellationToken);

        foreach (var h in hosts)
        {
            var effectiveName = HostGroupingHelper.ResolveEffectiveHostName(
                h.HostName,
                h.PhysicalHostName
            );
            hits.Add(
                new GlobalSearchHitDto(
                    Kind: "Host",
                    Id: h.Id.ToString(),
                    Title: effectiveName,
                    Subtitle: $"{h.Role} · {h.OsDescription ?? "Host node"}",
                    Route: $"/hosts/{h.Id}"
                )
            );
        }

        var matchingApps = await dbContext
            .Applications.AsNoTracking()
            .Where(a => a.Name.ToLower().Contains(lower) || a.Slug.ToLower().Contains(lower))
            .OrderBy(a => a.Name)
            .Select(a => new
            {
                a.Id,
                a.Name,
                a.Environment,
                a.HealthStatus,
            })
            .Take(perKind)
            .ToListAsync(cancellationToken);

        foreach (var a in matchingApps)
        {
            hits.Add(
                new GlobalSearchHitDto(
                    Kind: "Application",
                    Id: a.Id.ToString(),
                    Title: a.Name,
                    Subtitle: $"{a.Environment} · {a.HealthStatus}",
                    Route: $"/explorer?appId={a.Id}"
                )
            );
        }

        var matchingLogs = await dbContext
            .LogEntries.AsNoTracking()
            .Where(l =>
                l.Message.ToLower().Contains(lower)
                || l.Category.ToLower().Contains(lower)
                || (l.PropertiesJson != null && l.PropertiesJson.ToLower().Contains(lower))
            )
            .OrderByDescending(l => l.Timestamp)
            .Select(l => new
            {
                l.Id,
                l.Level,
                l.Category,
                l.Message,
                l.TraceId,
            })
            .Take(perKind)
            .ToListAsync(cancellationToken);

        foreach (var l in matchingLogs)
        {
            hits.Add(
                new GlobalSearchHitDto(
                    Kind: "Log",
                    Id: l.Id.ToString(),
                    Title: $"[{l.Level}] {l.Category}",
                    Subtitle: l.Message.Length <= 90 ? l.Message : l.Message[..90] + "…",
                    Route: $"/explorer?tab=logs&search={Uri.EscapeDataString(term)}"
                )
            );
        }

        var matchingIncidents = await dbContext
            .AlarmIncidents.AsNoTracking()
            .Where(i => i.Title.ToLower().Contains(lower) || i.Summary.ToLower().Contains(lower))
            .OrderByDescending(i => i.TriggeredAt)
            .Select(i => new
            {
                i.Id,
                i.Title,
                i.Severity,
                i.Status,
            })
            .Take(perKind)
            .ToListAsync(cancellationToken);

        foreach (var inc in matchingIncidents)
        {
            hits.Add(
                new GlobalSearchHitDto(
                    Kind: "Alarm",
                    Id: inc.Id.ToString(),
                    Title: inc.Title,
                    Subtitle: $"{inc.Severity} · {inc.Status}",
                    Route: $"/alarms?incidentId={inc.Id}"
                )
            );
        }

        var matchingMonitors = await dbContext
            .SyntheticMonitors.AsNoTracking()
            .Where(m =>
                m.Name.ToLower().Contains(lower) || m.TargetUrlOrHost.ToLower().Contains(lower)
            )
            .OrderBy(m => m.Name)
            .Select(m => new
            {
                m.Id,
                m.Name,
                m.TargetUrlOrHost,
                m.LastStatus,
            })
            .Take(perKind)
            .ToListAsync(cancellationToken);

        foreach (var mon in matchingMonitors)
        {
            hits.Add(
                new GlobalSearchHitDto(
                    Kind: "Monitor",
                    Id: mon.Id.ToString(),
                    Title: mon.Name,
                    Subtitle: $"{mon.TargetUrlOrHost} · {mon.LastStatus?.ToString() ?? "Pending"}",
                    Route: $"/monitors/{mon.Id}"
                )
            );
        }

        return new GlobalSearchResultDto(term, hits.Take(Math.Clamp(limit, 1, 50)).ToList());
    }

    public async Task<PagedResultDto<EndpointPerformanceDto>> GetEndpointLeaderboardAsync(
        EndpointPerformanceQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);
        var reqQuery = dbContext.InboundRequestEvents.AsNoTracking();
        var filterIds = ApplicationFilterHelper.Normalize(
            query.ApplicationId,
            query.ApplicationIds
        );

        if (filterIds is { Count: > 0 })
        {
            reqQuery = reqQuery.Where(r => filterIds.Contains(r.ApplicationId));
        }

        if (query.Environment.HasValue)
        {
            reqQuery = reqQuery.Where(r => r.Application.Environment == query.Environment.Value);
        }

        if (query.From.HasValue)
        {
            reqQuery = reqQuery.Where(r => r.Timestamp >= query.From.Value);
        }

        if (query.To.HasValue)
        {
            reqQuery = reqQuery.Where(r => r.Timestamp <= query.To.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            reqQuery = reqQuery.Where(r =>
                r.Path.ToLower().Contains(term)
                || (r.RouteTemplate != null && r.RouteTemplate.ToLower().Contains(term))
                || r.Method.ToLower().Contains(term)
            );
        }

        var rawReqs = await reqQuery
            .Select(r => new
            {
                r.ApplicationId,
                ApplicationName = r.Application.Name,
                r.Method,
                Endpoint = r.RouteTemplate ?? r.Path,
                r.StatusCode,
                r.DurationMs,
                r.TraceId,
            })
            .OrderByDescending(r => r.DurationMs)
            .Take(10_000)
            .ToListAsync(cancellationToken);

        var grouped = rawReqs
            .GroupBy(r => (r.ApplicationId, r.ApplicationName, r.Method, r.Endpoint))
            .Select(g =>
            {
                var durations = g.Select(x => x.DurationMs).OrderBy(d => d).ToList();
                var count = durations.Count;
                var err4xx = g.LongCount(x => x.StatusCode is >= 400 and < 500);
                var err5xx = g.LongCount(x => x.StatusCode >= 500);
                var totalDur = durations.Sum();
                return new
                {
                    g.Key.ApplicationId,
                    g.Key.ApplicationName,
                    g.Key.Method,
                    g.Key.Endpoint,
                    RequestCount = (long)count,
                    Error4xxCount = err4xx,
                    Error5xxCount = err5xx,
                    ErrorRatePercent = Math.Round((double)err5xx / Math.Max(1, count) * 100.0, 2),
                    AvgDurationMs = Math.Round(durations.Average(), 2),
                    P50DurationMs = Math.Round(
                        ApplicationService.ComputePercentile(durations, 0.50),
                        2
                    ),
                    P95DurationMs = Math.Round(
                        ApplicationService.ComputePercentile(durations, 0.95),
                        2
                    ),
                    TotalDurationMs = Math.Round(totalDur, 2),
                    SampleTraceIds = g.Select(x => x.TraceId).Distinct().Take(25).ToList(),
                };
            });

        var sorted = (query.SortBy ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "p95" => grouped.OrderByDescending(x => x.P95DurationMs),
            "errors" => grouped
                .OrderByDescending(x => x.Error5xxCount)
                .ThenByDescending(x => x.ErrorRatePercent),
            "volume" => grouped.OrderByDescending(x => x.RequestCount),
            _ => grouped.OrderByDescending(x => x.TotalDurationMs),
        };

        var allRows = sorted.ToList();
        var totalCount = allRows.Count;
        var pageRows = allRows.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        var sampleTraceIds = pageRows.SelectMany(r => r.SampleTraceIds).Distinct().ToList();
        var sqlCountsByTrace =
            sampleTraceIds.Count > 0
                ? await dbContext
                    .DependencySpans.AsNoTracking()
                    .Where(s =>
                        sampleTraceIds.Contains(s.TraceId)
                        && s.SpanKind == DependencySpanKind.EfCoreSql
                    )
                    .GroupBy(s => s.TraceId)
                    .Select(g => new { TraceId = g.Key, Count = g.Count() })
                    .ToDictionaryAsync(x => x.TraceId, x => x.Count, cancellationToken)
                : [];

        var items = pageRows
            .Select(r =>
            {
                var avgSql =
                    r.SampleTraceIds.Count > 0
                        ? Math.Round(
                            r.SampleTraceIds.Average(tid =>
                                sqlCountsByTrace.GetValueOrDefault(tid, 0)
                            ),
                            1
                        )
                        : 0;
                return new EndpointPerformanceDto(
                    r.ApplicationId,
                    r.ApplicationName,
                    r.Method,
                    r.Endpoint,
                    r.RequestCount,
                    r.Error4xxCount,
                    r.Error5xxCount,
                    r.ErrorRatePercent,
                    r.AvgDurationMs,
                    r.P50DurationMs,
                    r.P95DurationMs,
                    r.TotalDurationMs,
                    avgSql
                );
            })
            .ToList();

        return new PagedResultDto<EndpointPerformanceDto>(items, totalCount, page, pageSize);
    }

    public async Task<IReadOnlyList<ApplicationReleaseDto>> GetReleasesAsync(
        Guid? applicationId = null,
        ApplicationEnvironment? environment = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    )
    {
        var query = dbContext.ApplicationReleases.AsNoTracking();
        var filterIds = ApplicationFilterHelper.Normalize(applicationId, applicationIds);

        if (filterIds is { Count: > 0 })
        {
            query = query.Where(r => filterIds.Contains(r.ApplicationId));
        }

        if (environment.HasValue)
        {
            query = query.Where(r => r.Application.Environment == environment.Value);
        }

        if (from.HasValue)
        {
            query = query.Where(r => r.FirstSeenAt >= from.Value);
        }

        if (to.HasValue)
        {
            query = query.Where(r => r.FirstSeenAt <= to.Value);
        }

        return await query
            .OrderBy(r => r.FirstSeenAt)
            .Take(100)
            .Select(r => new ApplicationReleaseDto(
                r.Id,
                r.ApplicationId,
                r.Application.Name,
                r.AppVersion,
                r.FirstSeenAt,
                r.LastSeenAt,
                r.Notes
            ))
            .ToListAsync(cancellationToken);
    }

    private IQueryable<DependencySpan> ApplyNoInboundRequestFilter(
        IQueryable<DependencySpan> spanBase,
        DateTimeOffset? from,
        DateTimeOffset? to
    )
    {
        var bufferedFrom = from?.AddMinutes(-15);
        var bufferedTo = to?.AddMinutes(15);

        if (bufferedFrom.HasValue && bufferedTo.HasValue)
        {
            var fromVal = bufferedFrom.Value;
            var toVal = bufferedTo.Value;
            return spanBase.Where(s =>
                !dbContext.InboundRequestEvents.Any(r =>
                    r.TraceId == s.TraceId && r.Timestamp >= fromVal && r.Timestamp <= toVal
                )
            );
        }

        if (bufferedFrom.HasValue)
        {
            var fromVal = bufferedFrom.Value;
            return spanBase.Where(s =>
                !dbContext.InboundRequestEvents.Any(r =>
                    r.TraceId == s.TraceId && r.Timestamp >= fromVal
                )
            );
        }

        if (bufferedTo.HasValue)
        {
            var toVal = bufferedTo.Value;
            return spanBase.Where(s =>
                !dbContext.InboundRequestEvents.Any(r =>
                    r.TraceId == s.TraceId && r.Timestamp <= toVal
                )
            );
        }

        return spanBase.Where(s =>
            !dbContext.InboundRequestEvents.Any(r => r.TraceId == s.TraceId)
        );
    }

    private sealed record RawSpanNode(
        string SpanId,
        string? ParentSpanId,
        string Kind,
        Guid ApplicationId,
        string ApplicationName,
        string OperationName,
        string? Target,
        string? Method,
        int? StatusCode,
        bool Success,
        DateTimeOffset Timestamp,
        double DurationMs,
        string? MetadataJson,
        Guid? InboundRequestId
    );
}
