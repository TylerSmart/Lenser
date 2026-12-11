using App.Core.Applications;
using App.Core.Common;
using App.Core.Observability;
using App.Core.Rollups;
using App.Core.Telemetry;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class TelemetryQueryService(
    AppDbContext dbContext,
    IApplicationService applicationService,
    IMetricRollupService? rollupService = null
) : ITelemetryQueryService
{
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

        var reqStats = await reqQuery
            .Select(r => new
            {
                r.StatusCode,
                r.DurationMs,
                r.ThreatTags,
            })
            .ToListAsync(cancellationToken);

        var totalRequests = reqStats.Count;
        var clientErrors = reqStats.LongCount(r => r.StatusCode is >= 400 and < 500);
        var serverErrors = reqStats.LongCount(r => r.StatusCode >= 500);
        var threatTagged = reqStats.LongCount(r => r.ThreatTags != ThreatTagFlags.None);
        var sortedDurations = reqStats.Select(r => r.DurationMs).OrderBy(d => d).ToList();
        var avgLatency = totalRequests > 0 ? Math.Round(sortedDurations.Average(), 2) : 0;
        var p95Latency =
            totalRequests > 0
                ? Math.Round(ApplicationService.ComputePercentile(sortedDurations, 0.95), 2)
                : 0;
        var errorRate =
            totalRequests > 0 ? Math.Round((double)serverErrors / totalRequests * 100.0, 2) : 0;

        var warningAndErrorLogs = await logQuery.LongCountAsync(
            l => l.Level >= TelemetryLogLevel.Warning,
            cancellationToken
        );

        var onlineHosts = await hostQuery.CountAsync(cancellationToken);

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

        var candidateRequests = await reqQuery
            .OrderByDescending(r => r.Timestamp)
            .Take(2000)
            .Select(r => new
            {
                r.TraceId,
                r.ApplicationId,
                ApplicationName = r.Application.Name,
                r.Method,
                r.RouteTemplate,
                r.Path,
                r.StatusCode,
                r.DurationMs,
                r.Timestamp,
            })
            .ToListAsync(cancellationToken);

        var groupedByTrace = candidateRequests
            .GroupBy(r => r.TraceId)
            .Select(g =>
            {
                var root = g.OrderBy(x => x.Timestamp).First();
                return new
                {
                    TraceId = g.Key,
                    root.ApplicationId,
                    root.ApplicationName,
                    RootOperation = $"{root.Method} {root.RouteTemplate ?? root.Path}",
                    root.Method,
                    StatusCode = (int?)root.StatusCode,
                    TotalDurationMs = g.Max(x => x.DurationMs),
                    RequestCount = g.Count(),
                    HasReqErrors = g.Any(x => x.StatusCode >= 400),
                    StartedAt = g.Min(x => x.Timestamp),
                };
            })
            .OrderByDescending(x => x.StartedAt)
            .ToList();

        var totalCount = groupedByTrace.Count;
        var pageItems = groupedByTrace.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        var traceIds = pageItems.Select(t => t.TraceId).ToList();

        var spans = await dbContext
            .DependencySpans.AsNoTracking()
            .Where(s => traceIds.Contains(s.TraceId))
            .Select(s => new
            {
                s.TraceId,
                s.SpanKind,
                s.Success,
            })
            .ToListAsync(cancellationToken);

        var logCounts = await dbContext
            .LogEntries.AsNoTracking()
            .Where(l => l.TraceId != null && traceIds.Contains(l.TraceId))
            .GroupBy(l => l.TraceId!)
            .Select(g => new
            {
                TraceId = g.Key,
                Count = g.Count(),
                HasError = g.Any(l => l.Level >= TelemetryLogLevel.Error),
            })
            .ToDictionaryAsync(x => x.TraceId, cancellationToken);

        var spansByTrace = spans.GroupBy(s => s.TraceId).ToDictionary(g => g.Key, g => g.ToList());

        var summaries = pageItems
            .Select(item =>
            {
                var traceSpans = spansByTrace.GetValueOrDefault(item.TraceId) ?? [];
                var logStat = logCounts.GetValueOrDefault(item.TraceId);
                return new TraceSummaryDto(
                    item.TraceId,
                    item.ApplicationId,
                    item.ApplicationName,
                    item.RootOperation,
                    item.Method,
                    item.StatusCode,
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
                    item.StartedAt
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

        var orderedNodes = BuildDepthOrderedWaterfall(rawNodes, startedAt);
        var totalDurationMs =
            orderedNodes.Count > 0
                ? Math.Round(orderedNodes.Max(n => n.StartOffsetMs + n.DurationMs), 2)
                : 0;
        var errorCount =
            orderedNodes.Count(n => !n.Success || (n.StatusCode is >= 400))
            + logs.Count(l => l.Level >= TelemetryLogLevel.Error);

        return new TraceWaterfallDto(
            normalizedTraceId,
            startedAt,
            totalDurationMs,
            orderedNodes.Count,
            errorCount,
            orderedNodes,
            logs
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

        void Visit(RawSpanNode node, int depth)
        {
            if (!visited.Add(node.SpanId))
            {
                return;
            }

            var startOffset = Math.Max(0, (node.Timestamp - startedAt).TotalMilliseconds);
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
                    Visit(child, depth + 1);
                }
            }
        }

        foreach (var root in roots.OrderBy(r => r.Timestamp))
        {
            Visit(root, 0);
        }

        // Guard against disconnected cycles
        foreach (var remaining in rawNodes.OrderBy(r => r.Timestamp))
        {
            if (!visited.Contains(remaining.SpanId))
            {
                Visit(remaining, 0);
            }
        }

        return result;
    }

    public async Task<TelemetryTimeSeriesDto> GetTimeSeriesAsync(
        Guid? applicationId = null,
        int windowMinutes = 60,
        IReadOnlyList<Guid>? applicationIds = null,
        int? bucketMinutes = null,
        CancellationToken cancellationToken = default
    )
    {
        var clampedWindow = Math.Clamp(windowMinutes, 5, 60 * 24 * 90);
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
        var now = DateTimeOffset.UtcNow;
        var endBucket = TimeSeriesBucketHelper.FloorToBucketMinutes(now, effectiveBucketMinutes);
        var startBucket = endBucket.AddMinutes(-(long)(bucketCount - 1) * effectiveBucketMinutes);
        var filterIds = ApplicationFilterHelper.Normalize(applicationId, applicationIds);

        if (rollupService is not null)
        {
            await rollupService.RefreshRollupsAsync(
                now.AddMinutes(-Math.Min(clampedWindow, 60)),
                now.AddMinutes(1),
                cancellationToken
            );
        }

        var query = dbContext
            .MetricRollups.AsNoTracking()
            .Where(r =>
                r.Granularity == gran && r.BucketStart >= startBucket && r.HostNodeId == null
            );

        if (filterIds is { Count: > 0 })
        {
            query = query.Where(r =>
                r.ApplicationId.HasValue && filterIds.Contains(r.ApplicationId.Value)
            );
        }

        var rawBuckets = await query.OrderBy(r => r.BucketStart).ToListAsync(cancellationToken);

        if (rawBuckets.Count == 0)
        {
            return new TelemetryTimeSeriesDto(gran, clampedWindow, [], effectiveBucketMinutes);
        }

        var aggregatedByBucket = rawBuckets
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
                    Subtitle: $"Trace {t.TraceId[..Math.Min(12, t.TraceId.Length)]} · {t.ClientIp ?? "-"} · {t.DurationMs:0.#}ms",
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
                    Subtitle: $"{i.Status} · {i.OccurrenceCount} occurrences",
                    Route: $"/issues/{i.Id}"
                )
            );
        }

        var hosts = await dbContext
            .HostNodes.AsNoTracking()
            .Where(h =>
                h.HostName.ToLower().Contains(lower)
                || h.InstanceId.ToLower().Contains(lower)
                || (h.CpuModel != null && h.CpuModel.ToLower().Contains(lower))
            )
            .OrderByDescending(h => h.LastHeartbeatAt)
            .Select(h => new
            {
                h.Id,
                h.HostName,
                h.Role,
                h.OsDescription,
            })
            .Take(perKind)
            .ToListAsync(cancellationToken);

        foreach (var h in hosts)
        {
            hits.Add(
                new GlobalSearchHitDto(
                    Kind: "Host",
                    Id: h.Id.ToString(),
                    Title: h.HostName,
                    Subtitle: $"{h.Role} · {h.OsDescription ?? "Host node"}",
                    Route: $"/hosts/{h.Id}"
                )
            );
        }

        return new GlobalSearchResultDto(term, hits.Take(Math.Clamp(limit, 1, 50)).ToList());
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
