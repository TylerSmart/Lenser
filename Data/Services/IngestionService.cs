using System.Globalization;
using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Exceptions;
using App.Core.Hosts;
using App.Core.Ingestion;
using App.Core.Issues;
using App.Core.LiveTail;
using App.Core.Observability;
using App.Core.Rollups;
using App.Core.SourceMaps;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace App.Data.Services;

public sealed class IngestionService(
    AppDbContext dbContext,
    IMemoryCache memoryCache,
    ISourceMapService sourceMapService,
    ITelemetryStreamBroadcaster? streamBroadcaster = null,
    IAlarmService? alarmService = null,
    IMetricRollupService? rollupService = null
) : IIngestionService
{
    private readonly ITelemetryStreamBroadcaster _broadcaster =
        streamBroadcaster ?? NoOpTelemetryStreamBroadcaster.Instance;

    public async Task<IngestBatchResultDto> IngestWithKeyAsync(
        string? rawKey,
        string? originHeader,
        string? fallbackClientIp,
        IngestBatchRequest request,
        CancellationToken cancellationToken = default
    )
    {
        using var _ = LenserSuppressionScope.Begin();

        if (!IngestionKeyGenerator.IsWellFormedKey(rawKey))
        {
            throw new UnauthorizedIngestionException(
                "Missing or malformed X-Lenser-Key ingestion key."
            );
        }

        var keyHash = IngestionKeyGenerator.ComputeSha256Hex(rawKey!);
        var key = await dbContext
            .IngestionKeys.Include(k => k.Application)
            .FirstOrDefaultAsync(k => k.KeyHash == keyHash, cancellationToken);

        if (
            key is null
            || key.RevokedAt is not null
            || !IngestionKeyGenerator.FixedTimeHashEquals(key.KeyHash, keyHash)
        )
        {
            throw new UnauthorizedIngestionException("Invalid or revoked Lenser ingestion key.");
        }

        if (
            key.KeyType == IngestionKeyType.PublicBrowser
            && !string.IsNullOrWhiteSpace(key.AllowedOrigins)
            && !IsOriginAllowed(key.AllowedOrigins, originHeader)
        )
        {
            throw new ForbiddenException(
                "Origin is not allowed for this public browser ingestion key."
            );
        }

        EnforceRateLimit(key.Id, key.RateLimitRps);

        var now = DateTimeOffset.UtcNow;
        key.LastUsedAt = now;

        return await PersistBatchAsync(
            key.Application,
            fallbackClientIp,
            request,
            now,
            cancellationToken
        );
    }

    public async Task<Guid> ValidateKeyAndGetApplicationIdAsync(
        string? rawKey,
        CancellationToken cancellationToken = default
    )
    {
        if (!IngestionKeyGenerator.IsWellFormedKey(rawKey))
        {
            throw new UnauthorizedIngestionException(
                "Missing or malformed X-Lenser-Key ingestion key."
            );
        }

        var keyHash = IngestionKeyGenerator.ComputeSha256Hex(rawKey!);
        var key = await dbContext
            .IngestionKeys.AsNoTracking()
            .FirstOrDefaultAsync(k => k.KeyHash == keyHash, cancellationToken);

        if (
            key is null
            || key.RevokedAt is not null
            || !IngestionKeyGenerator.FixedTimeHashEquals(key.KeyHash, keyHash)
        )
        {
            throw new UnauthorizedIngestionException("Invalid or revoked Lenser ingestion key.");
        }

        if (key.KeyType == IngestionKeyType.PublicBrowser)
        {
            throw new ForbiddenException(
                "Public browser ingestion keys cannot upload source maps."
            );
        }

        return key.ApplicationId;
    }

    public async Task<IngestBatchResultDto> IngestSelfMonitorBatchAsync(
        IngestBatchRequest request,
        CancellationToken cancellationToken = default
    )
    {
        using var _ = LenserSuppressionScope.Begin();

        var selfApp = await dbContext.Applications.FirstOrDefaultAsync(
            a => a.IsSystemSelfMonitor,
            cancellationToken
        );
        if (selfApp is null)
        {
            selfApp = new Application
            {
                Id = Guid.NewGuid(),
                Name = "Lenser",
                Slug = "lenser",
                Environment = ApplicationEnvironment.Production,
                Description =
                    "Built-in self-monitoring telemetry for this Lenser API and Angular SPA instance.",
                IsSystemSelfMonitor = true,
                HealthStatus = ApplicationHealthStatus.Healthy,
            };
            dbContext.Applications.Add(selfApp);
        }

        return await PersistBatchAsync(
            selfApp,
            null,
            request,
            DateTimeOffset.UtcNow,
            cancellationToken
        );
    }

    public async Task<IngestBatchResultDto> IngestForApplicationAsync(
        Guid applicationId,
        IngestBatchRequest request,
        CancellationToken cancellationToken = default
    )
    {
        using var _ = LenserSuppressionScope.Begin();

        var application =
            await dbContext.Applications.FirstOrDefaultAsync(
                a => a.Id == applicationId,
                cancellationToken
            ) ?? throw new NotFoundException($"Application '{applicationId}' was not found.");

        return await PersistBatchAsync(
            application,
            null,
            request,
            DateTimeOffset.UtcNow,
            cancellationToken
        );
    }

    private async Task<IngestBatchResultDto> PersistBatchAsync(
        Application application,
        string? fallbackClientIp,
        IngestBatchRequest request,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        var totalBatchItems =
            (request.Requests?.Count ?? 0)
            + (request.Spans?.Count ?? 0)
            + (request.Logs?.Count ?? 0)
            + (request.Exceptions?.Count ?? 0)
            + (request.Metrics?.Count ?? 0)
            + (request.WebVitals?.Count ?? 0);
        if (totalBatchItems > 1000)
        {
            throw new DomainValidationException(
                "Ingestion batch exceeds maximum of 1,000 telemetry items."
            );
        }

        application.LastSeenAt = now;
        Guid? hostNodeId = null;
        HostNode? hostNode = null;

        if (
            request.Host is not null
            && !string.IsNullOrWhiteSpace(request.Host.HostName)
            && !string.IsNullOrWhiteSpace(request.Host.InstanceId)
        )
        {
            var rawHostName = request.Host.HostName.Trim();
            var wasEphemeralHostName =
                string.Equals(rawHostName, "docker-container", StringComparison.OrdinalIgnoreCase)
                || (request.Host.Role == HostRole.DotNetApi && IsLowerHex12(rawHostName));
            if (wasEphemeralHostName)
            {
                rawHostName = $"{application.Slug}-container";
            }

            var hostName = Truncate(rawHostName, 256)!;

            var rawInstanceId = request.Host.InstanceId.Trim();
            if (
                request.Host.Role == HostRole.DotNetApi
                && !rawInstanceId.StartsWith(
                    $"{application.Slug}:",
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                rawInstanceId = $"{application.Slug}:{rawInstanceId}";
            }

            var instanceId = Truncate(rawInstanceId, 128)!;

            hostNode = await dbContext.HostNodes.FirstOrDefaultAsync(
                h => h.HostName == hostName && h.InstanceId == instanceId,
                cancellationToken
            );

            if (hostNode is null && request.Host.Role == HostRole.DotNetApi)
            {
                var legacyCandidates = await dbContext
                    .HostNodes.Where(h =>
                        h.ApplicationId == application.Id
                        && h.HostName == hostName
                        && h.Role == HostRole.DotNetApi
                    )
                    .OrderByDescending(h => h.LastHeartbeatAt)
                    .ToListAsync(cancellationToken);

                var legacyMatch = legacyCandidates.FirstOrDefault(c => IsLowerHex12(c.InstanceId));
                if (legacyMatch is not null)
                {
                    hostNode = legacyMatch;
                    hostNode.InstanceId = instanceId;
                }
            }

            if (
                hostNode is null
                && request.Host.Role == HostRole.DotNetApi
                && !wasEphemeralHostName
            )
            {
                var physicalCandidates = await dbContext
                    .HostNodes.Where(h =>
                        h.ApplicationId == application.Id
                        && h.InstanceId == instanceId
                        && h.Role == HostRole.DotNetApi
                        && h.PhysicalHostName != null
                    )
                    .OrderByDescending(h => h.LastHeartbeatAt)
                    .ToListAsync(cancellationToken);

                var physicalMatch = physicalCandidates.FirstOrDefault(c =>
                    string.Equals(c.PhysicalHostName, hostName, StringComparison.OrdinalIgnoreCase)
                );
                if (physicalMatch is not null)
                {
                    hostNode = physicalMatch;
                    hostNode.HostName = hostName;
                }
            }

            if (hostNode is null)
            {
                hostNode = new HostNode
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = application.Id,
                    HostName = hostName,
                    InstanceId = instanceId,
                    Role = request.Host.Role,
                };
                dbContext.HostNodes.Add(hostNode);
            }
            else if (hostNode.ApplicationId is null || request.Host.Role == HostRole.DotNetApi)
            {
                hostNode.ApplicationId = application.Id;
            }

            hostNode.Role = request.Host.Role;
            hostNode.OsDescription = Truncate(request.Host.OsDescription, 256);
            hostNode.Architecture = Truncate(request.Host.Architecture, 64);
            hostNode.CpuModel = Truncate(request.Host.CpuModel, 256);
            hostNode.LogicalCores = request.Host.LogicalCores;
            hostNode.TotalMemoryMb = request.Host.TotalMemoryMb;
            hostNode.GpuSummaryJson = request.Host.GpuSummaryJson;
            hostNode.SdkVersion = Truncate(request.Host.SdkVersion, 100);
            hostNode.LastHeartbeatAt = now;
            hostNode.IsOnline = true;
            hostNodeId = hostNode.Id;
        }

        var acceptedRequests = 0;
        var hasCriticalOrServerError = false;
        var appVersion = Truncate(request.AppVersion, 100);
        var batchRequestsBySpan = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var liveEvents = new List<LiveTelemetryEventDto>();

        if (!string.IsNullOrWhiteSpace(appVersion))
        {
            await EnsureApplicationReleaseTrackedAsync(
                application.Id,
                appVersion,
                now,
                cancellationToken
            );
        }

        if (request.Requests is { Count: > 0 })
        {
            var reqEntities = new List<InboundRequestEvent>(request.Requests.Count);
            foreach (var item in request.Requests)
            {
                var traceId = W3cTraceHelper.NormalizeTraceId(item.TraceId);
                var spanId = W3cTraceHelper.NormalizeSpanId(item.SpanId);
                var parentSpanId = W3cTraceHelper.NormalizeOptionalSpanId(item.ParentSpanId);

                var (reqBody, reqTruncated) = TelemetryRedactor.SanitizeBody(
                    item.RequestBody,
                    item.RequestContentType,
                    item.IsBodyTruncated
                );
                var (respBody, respTruncated) = TelemetryRedactor.SanitizeBody(
                    item.ResponseBody,
                    item.ResponseContentType,
                    reqTruncated
                );

                var sanitizedQuery = TelemetryRedactor.RedactQueryString(item.QueryString);
                var threatTags = ThreatTagClassifier.Classify(
                    item.Path,
                    item.QueryString,
                    item.StatusCode,
                    item.UserAgent,
                    item.ThreatTags
                );

                if (item.StatusCode >= 500)
                {
                    hasCriticalOrServerError = true;
                }

                var reqId = Guid.NewGuid();
                batchRequestsBySpan[$"{traceId}:{spanId}"] = reqId;

                reqEntities.Add(
                    new InboundRequestEvent
                    {
                        Id = reqId,
                        TraceId = traceId,
                        SpanId = spanId,
                        ParentSpanId = parentSpanId,
                        ApplicationId = application.Id,
                        HostNodeId = hostNodeId,
                        Timestamp = item.Timestamp ?? now,
                        Method = Truncate(
                            string.IsNullOrWhiteSpace(item.Method)
                                ? "GET"
                                : item.Method.ToUpperInvariant(),
                            16
                        )!,
                        RouteTemplate = Truncate(item.RouteTemplate, 500),
                        Path = Truncate(
                            string.IsNullOrWhiteSpace(item.Path) ? "/" : item.Path,
                            2048
                        )!,
                        QueryString = Truncate(sanitizedQuery, 2048),
                        StatusCode = item.StatusCode,
                        DurationMs = Math.Max(0, item.DurationMs),
                        ClientIp = Truncate(
                            !string.IsNullOrWhiteSpace(item.ClientIp)
                                ? item.ClientIp
                                : fallbackClientIp,
                            64
                        ),
                        UserAgent = Truncate(item.UserAgent, 1024),
                        AuthenticatedUserId = Truncate(item.AuthenticatedUserId, 256),
                        RequestHeadersJson = TelemetryRedactor.RedactHeadersJson(
                            item.RequestHeadersJson
                        ),
                        ResponseHeadersJson = TelemetryRedactor.RedactHeadersJson(
                            item.ResponseHeadersJson
                        ),
                        RequestBody = reqBody,
                        ResponseBody = respBody,
                        RequestSizeBytes = item.RequestSizeBytes,
                        ResponseSizeBytes = item.ResponseSizeBytes,
                        IsBodyTruncated = item.IsBodyTruncated || reqTruncated || respTruncated,
                        ThreatTags = threatTags,
                        AppVersion = appVersion,
                    }
                );
            }

            dbContext.InboundRequestEvents.AddRange(reqEntities);
            acceptedRequests = reqEntities.Count;

            foreach (var reqEntity in reqEntities.Take(25))
            {
                liveEvents.Add(
                    new LiveTelemetryEventDto(
                        Id: $"req-{reqEntity.Id}",
                        Kind: LiveTelemetryEventKind.Request,
                        ApplicationId: application.Id,
                        ApplicationName: application.Name,
                        Timestamp: reqEntity.Timestamp,
                        Severity: reqEntity.StatusCode >= 500 ? "error"
                            : reqEntity.StatusCode >= 400 ? "warning"
                            : "info",
                        Title: $"{reqEntity.Method} {reqEntity.Path} ({reqEntity.StatusCode})",
                        Summary: $"{reqEntity.DurationMs.ToString("#,0.##", CultureInfo.InvariantCulture)} ms"
                            + (
                                reqEntity.ThreatTags != ThreatTagFlags.None
                                    ? $" · Threats: {string.Join(", ", ThreatTagClassifier.ToTagNames(reqEntity.ThreatTags))}"
                                    : string.Empty
                            ),
                        TraceId: reqEntity.TraceId,
                        HostNodeId: hostNodeId
                    )
                );
            }
        }

        var acceptedSpans = 0;
        if (request.Spans is { Count: > 0 })
        {
            var spanEntities = new List<DependencySpan>(request.Spans.Count);
            foreach (var item in request.Spans)
            {
                spanEntities.Add(
                    new DependencySpan
                    {
                        Id = Guid.NewGuid(),
                        TraceId = W3cTraceHelper.NormalizeTraceId(item.TraceId),
                        SpanId = W3cTraceHelper.NormalizeSpanId(item.SpanId),
                        ParentSpanId = W3cTraceHelper.NormalizeOptionalSpanId(item.ParentSpanId),
                        ApplicationId = application.Id,
                        SpanKind = item.SpanKind,
                        Target = Truncate(
                            string.IsNullOrWhiteSpace(item.Target) ? "unknown" : item.Target,
                            500
                        )!,
                        OperationName = Truncate(
                            string.IsNullOrWhiteSpace(item.OperationName)
                                ? "operation"
                                : item.OperationName,
                            1000
                        )!,
                        DurationMs = Math.Max(0, item.DurationMs),
                        StatusCode = item.StatusCode,
                        Success = item.Success,
                        MetadataJson = item.MetadataJson,
                        Timestamp = item.Timestamp ?? now,
                    }
                );
            }

            dbContext.DependencySpans.AddRange(spanEntities);
            acceptedSpans = spanEntities.Count;
        }

        var acceptedLogs = 0;
        if (request.Logs is { Count: > 0 })
        {
            var logEntities = new List<LogEntry>(request.Logs.Count);
            foreach (var item in request.Logs)
            {
                if (item.Level >= TelemetryLogLevel.Error)
                {
                    hasCriticalOrServerError = true;
                }

                var (sanitizedProps, _) = TelemetryRedactor.SanitizeBody(
                    item.PropertiesJson,
                    "application/json"
                );
                logEntities.Add(
                    new LogEntry
                    {
                        Id = Guid.NewGuid(),
                        ApplicationId = application.Id,
                        HostNodeId = hostNodeId,
                        SourceRole = item.SourceRole,
                        Level = item.Level,
                        Category = Truncate(
                            string.IsNullOrWhiteSpace(item.Category) ? "App" : item.Category,
                            500
                        )!,
                        Message = string.IsNullOrWhiteSpace(item.Message)
                            ? "(empty)"
                            : item.Message,
                        MessageTemplate = Truncate(item.MessageTemplate, 2000),
                        PropertiesJson = sanitizedProps,
                        TraceId = string.IsNullOrWhiteSpace(item.TraceId)
                            ? null
                            : W3cTraceHelper.NormalizeTraceId(item.TraceId),
                        SpanId = W3cTraceHelper.NormalizeOptionalSpanId(item.SpanId),
                        AppVersion = appVersion,
                        Timestamp = item.Timestamp ?? now,
                    }
                );
            }

            dbContext.LogEntries.AddRange(logEntities);
            acceptedLogs = logEntities.Count;

            foreach (var logEntity in logEntities.Take(25))
            {
                liveEvents.Add(
                    new LiveTelemetryEventDto(
                        Id: $"log-{logEntity.Id}",
                        Kind: LiveTelemetryEventKind.Log,
                        ApplicationId: application.Id,
                        ApplicationName: application.Name,
                        Timestamp: logEntity.Timestamp,
                        Severity: logEntity.Level >= TelemetryLogLevel.Error ? "error"
                            : logEntity.Level == TelemetryLogLevel.Warning ? "warning"
                            : "info",
                        Title: $"[{logEntity.Level}] {logEntity.Category}",
                        Summary: Truncate(logEntity.Message, 240) ?? string.Empty,
                        TraceId: logEntity.TraceId,
                        HostNodeId: hostNodeId,
                        LogLevel: logEntity.Level
                    )
                );
            }
        }

        var acceptedExceptions = 0;
        var alertableIssues =
            new List<(Guid IssueId, string Title, bool IsRegressed, string? TraceId)>();
        if (request.Exceptions is { Count: > 0 })
        {
            var pendingIssuesByFp = new Dictionary<string, ExceptionIssue>(StringComparer.Ordinal);
            foreach (var item in request.Exceptions)
            {
                var occVersion = Truncate(item.AppVersion ?? appVersion, 100);
                var occTs = item.Timestamp ?? now;
                var exType = Truncate(
                    string.IsNullOrWhiteSpace(item.ExceptionType)
                        ? "Exception"
                        : item.ExceptionType.Trim(),
                    300
                )!;
                var exMsg = string.IsNullOrWhiteSpace(item.Message) ? exType : item.Message.Trim();

                var (resolvedFrames, resolvedFramesJson) =
                    await sourceMapService.ResolveStackTraceAsync(
                        application.Id,
                        occVersion,
                        item.StackTrace,
                        cancellationToken
                    );

                var fingerprint = ExceptionFingerprinter.ComputeFingerprint(
                    exType,
                    item.StackTrace,
                    exMsg,
                    resolvedFrames
                );
                var culprit = Truncate(ExceptionFingerprinter.ExtractCulprit(resolvedFrames), 500);

                if (!pendingIssuesByFp.TryGetValue(fingerprint, out var issue))
                {
                    issue = await dbContext.ExceptionIssues.FirstOrDefaultAsync(
                        i => i.ApplicationId == application.Id && i.FingerprintHash == fingerprint,
                        cancellationToken
                    );

                    if (issue is null)
                    {
                        var title = Truncate($"{exType}: {exMsg}", 1000)!;
                        issue = new ExceptionIssue
                        {
                            Id = Guid.NewGuid(),
                            ApplicationId = application.Id,
                            FingerprintHash = fingerprint,
                            ExceptionType = exType,
                            Title = title,
                            Culprit = culprit,
                            SourceRole = item.SourceRole,
                            Status = ExceptionIssueStatus.Open,
                            IsRegressed = false,
                            RegressionCount = 0,
                            OccurrenceCount = 0,
                            FirstSeenVersion = occVersion,
                            LastSeenVersion = occVersion,
                            FirstSeenAt = occTs,
                            LastSeenAt = occTs,
                        };
                        dbContext.ExceptionIssues.Add(issue);
                        alertableIssues.Add((issue.Id, issue.Title, false, item.TraceId));
                    }

                    pendingIssuesByFp[fingerprint] = issue;
                }

                if (
                    issue.Status == ExceptionIssueStatus.Resolved
                    && ExceptionFingerprinter.IsVersionRegression(
                        issue.ResolvedInVersion,
                        occVersion
                    )
                )
                {
                    issue.Status = ExceptionIssueStatus.Open;
                    issue.IsRegressed = true;
                    issue.RegressionCount++;
                    alertableIssues.Add((issue.Id, issue.Title, true, item.TraceId));
                }

                issue.OccurrenceCount++;
                if (occTs > issue.LastSeenAt)
                {
                    issue.LastSeenAt = occTs;
                }
                if (!string.IsNullOrWhiteSpace(occVersion))
                {
                    issue.LastSeenVersion = occVersion;
                }
                if (string.IsNullOrWhiteSpace(issue.Culprit) && culprit is not null)
                {
                    issue.Culprit = culprit;
                }

                if (issue.Status == ExceptionIssueStatus.Open)
                {
                    hasCriticalOrServerError = true;
                }

                var normTrace = string.IsNullOrWhiteSpace(item.TraceId)
                    ? null
                    : W3cTraceHelper.NormalizeTraceId(item.TraceId);
                var normSpan = W3cTraceHelper.NormalizeOptionalSpanId(item.InboundRequestSpanId);
                Guid? inboundRequestId = null;
                if (normTrace is not null && normSpan is not null)
                {
                    if (
                        batchRequestsBySpan.TryGetValue(
                            $"{normTrace}:{normSpan}",
                            out var mappedReqId
                        )
                    )
                    {
                        inboundRequestId = mappedReqId;
                    }
                    else
                    {
                        inboundRequestId = await dbContext
                            .InboundRequestEvents.AsNoTracking()
                            .Where(r => r.TraceId == normTrace && r.SpanId == normSpan)
                            .Select(r => (Guid?)r.Id)
                            .FirstOrDefaultAsync(cancellationToken);
                    }
                }

                dbContext.ExceptionOccurrences.Add(
                    new ExceptionOccurrence
                    {
                        Id = Guid.NewGuid(),
                        ExceptionIssueId = issue.Id,
                        ApplicationId = application.Id,
                        TraceId = normTrace,
                        InboundRequestId = inboundRequestId,
                        SourceRole = item.SourceRole,
                        ExceptionType = exType,
                        Message = exMsg,
                        StackTrace = item.StackTrace,
                        ResolvedFramesJson = resolvedFramesJson,
                        InnerExceptionsJson = item.InnerExceptionsJson,
                        BreadcrumbsJson = item.BreadcrumbsJson,
                        RequestPath = Truncate(item.RequestPath, 2048),
                        BrowserUrl = Truncate(item.BrowserUrl, 2048),
                        ClientIp = Truncate(item.ClientIp ?? fallbackClientIp, 64),
                        UserAgent = Truncate(item.UserAgent, 1024),
                        AppVersion = occVersion,
                        Timestamp = occTs,
                    }
                );
                acceptedExceptions++;

                if (liveEvents.Count < 50)
                {
                    liveEvents.Add(
                        new LiveTelemetryEventDto(
                            Id: $"exc-{issue.Id}-{acceptedExceptions}",
                            Kind: LiveTelemetryEventKind.Exception,
                            ApplicationId: application.Id,
                            ApplicationName: application.Name,
                            Timestamp: occTs,
                            Severity: "error",
                            Title: issue.Title,
                            Summary: Truncate(exMsg, 240) ?? exType,
                            TraceId: normTrace,
                            IssueId: issue.Id,
                            HostNodeId: hostNodeId
                        )
                    );
                }
            }
        }

        var acceptedMetrics = 0;
        if (request.Metrics is { Count: > 0 })
        {
            var metricEntities = new List<MetricSample>(request.Metrics.Count);
            foreach (var item in request.Metrics)
            {
                var ts = item.Timestamp ?? now;
                metricEntities.Add(
                    new MetricSample
                    {
                        Id = Guid.NewGuid(),
                        ApplicationId = application.Id,
                        HostNodeId = hostNodeId,
                        Timestamp = ts,
                        CpuPercent = Math.Clamp(item.CpuPercent, 0, 100),
                        ProcessCpuPercent = item.ProcessCpuPercent.HasValue
                            ? Math.Clamp(item.ProcessCpuPercent.Value, 0, 100)
                            : null,
                        RamUsedMb = Math.Max(0, item.RamUsedMb),
                        RamTotalMb = Math.Max(0, item.RamTotalMb),
                        RamPercent = Math.Clamp(item.RamPercent, 0, 100),
                        ContainerMemoryLimitMb = item.ContainerMemoryLimitMb,
                        ContainerCpuLimitCores = item.ContainerCpuLimitCores,
                        GcHeapMb = item.GcHeapMb,
                        Gen0Collections = item.Gen0Collections,
                        Gen1Collections = item.Gen1Collections,
                        Gen2Collections = item.Gen2Collections,
                        ThreadPoolQueueLength = item.ThreadPoolQueueLength,
                        DiskUsedPercent = item.DiskUsedPercent.HasValue
                            ? Math.Clamp(item.DiskUsedPercent.Value, 0, 100)
                            : null,
                        GpuMetricsJson = item.GpuMetricsJson,
                    }
                );
            }

            dbContext.MetricSamples.AddRange(metricEntities);
            acceptedMetrics = metricEntities.Count;

            var latestMetric = metricEntities[^1];
            if (hostNode is not null)
            {
                var summaryGpus = HostService.ParseGpus(
                    latestMetric.GpuMetricsJson ?? hostNode.GpuSummaryJson
                );
                var pointGpus = HostService.ParseGpus(latestMetric.GpuMetricsJson);
                var hostSummary = new HostNodeSummaryDto(
                    hostNode.Id,
                    hostNode.ApplicationId,
                    application.Name,
                    hostNode.HostName,
                    hostNode.InstanceId,
                    hostNode.Role,
                    hostNode.OsDescription,
                    hostNode.Architecture,
                    hostNode.CpuModel,
                    hostNode.LogicalCores,
                    hostNode.TotalMemoryMb,
                    hostNode.SdkVersion,
                    hostNode.LastHeartbeatAt,
                    IsOnline: true,
                    latestMetric.CpuPercent,
                    latestMetric.RamPercent,
                    latestMetric.DiskUsedPercent,
                    summaryGpus.Count,
                    summaryGpus.Count > 0 ? summaryGpus.Max(g => g.UtilizationPercent) : null,
                    summaryGpus.Count > 0 ? summaryGpus.Max(g => g.VramPercent) : null,
                    hostNode.PhysicalHostName,
                    latestMetric.ProcessCpuPercent,
                    latestMetric.GcHeapMb,
                    latestMetric.ContainerMemoryLimitMb
                );
                var metricPoint = new HostMetricPointDto(
                    latestMetric.Timestamp,
                    latestMetric.CpuPercent,
                    latestMetric.ProcessCpuPercent,
                    latestMetric.RamUsedMb,
                    latestMetric.RamTotalMb,
                    latestMetric.RamPercent,
                    latestMetric.ContainerMemoryLimitMb,
                    latestMetric.ContainerCpuLimitCores,
                    latestMetric.GcHeapMb,
                    latestMetric.ThreadPoolQueueLength,
                    latestMetric.DiskUsedPercent,
                    pointGpus
                );
                var liveHostUpdate = new LiveHostMetricUpdateDto(
                    hostSummary,
                    metricPoint,
                    latestMetric.Gen0Collections,
                    latestMetric.Gen1Collections,
                    latestMetric.Gen2Collections,
                    summaryGpus
                );

                liveEvents.Add(
                    new LiveTelemetryEventDto(
                        Id: $"metric-{latestMetric.Id}",
                        Kind: LiveTelemetryEventKind.HostMetric,
                        ApplicationId: application.Id,
                        ApplicationName: application.Name,
                        Timestamp: latestMetric.Timestamp,
                        Severity: "info",
                        Title: $"Host {hostNode.HostName}",
                        Summary: $"CPU {latestMetric.CpuPercent:0.#}% · RAM {latestMetric.RamPercent:0.#}%",
                        HostNodeId: hostNode.Id,
                        HostMetric: liveHostUpdate
                    )
                );
            }
        }

        if (hasCriticalOrServerError)
        {
            application.HealthStatus = ApplicationHealthStatus.Warning;
        }
        else if (application.HealthStatus == ApplicationHealthStatus.Offline)
        {
            application.HealthStatus = ApplicationHealthStatus.Healthy;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (request.WebVitals is { Count: > 0 })
        {
            await RecordWebVitalsRollupsAsync(
                application.Id,
                request.WebVitals,
                now,
                cancellationToken
            );
        }

        memoryCache.Remove(TelemetryQueryService.RollupRefreshGateCacheKey);

        if (rollupService is not null)
        {
            var historicalThreshold = now.AddMinutes(-50);
            DateTimeOffset? minHistoricalTs = null;
            DateTimeOffset? maxHistoricalTs = null;

            void TrackHistoricalTimestamp(DateTimeOffset? itemTs)
            {
                var ts = itemTs ?? now;
                if (ts >= historicalThreshold)
                {
                    return;
                }

                if (minHistoricalTs is null || ts < minHistoricalTs.Value)
                {
                    minHistoricalTs = ts;
                }
                if (maxHistoricalTs is null || ts > maxHistoricalTs.Value)
                {
                    maxHistoricalTs = ts;
                }
            }

            if (request.Requests is { Count: > 0 })
            {
                foreach (var item in request.Requests)
                {
                    TrackHistoricalTimestamp(item.Timestamp);
                }
            }

            if (request.Metrics is { Count: > 0 })
            {
                foreach (var item in request.Metrics)
                {
                    TrackHistoricalTimestamp(item.Timestamp);
                }
            }

            if (minHistoricalTs.HasValue && maxHistoricalTs.HasValue)
            {
                try
                {
                    await rollupService.RefreshRollupsAsync(
                        minHistoricalTs.Value.AddMinutes(-1),
                        maxHistoricalTs.Value.AddMinutes(1),
                        cancellationToken
                    );
                }
                catch
                {
                    // Historical rollup catch-up must never block telemetry ingestion
                }
            }
        }

        if (liveEvents.Count > 0)
        {
            try
            {
                await _broadcaster.PublishBatchAsync(liveEvents, cancellationToken);
            }
            catch
            {
                // Live stream broadcast failures must never block telemetry ingestion
            }
        }

        if (
            acceptedRequests > 0
            || acceptedLogs > 0
            || acceptedExceptions > 0
            || acceptedMetrics > 0
            || request.WebVitals is { Count: > 0 }
        )
        {
            try
            {
                await _broadcaster.PublishDashboardRefreshSignalAsync(
                    new LiveDashboardRefreshSignalDto(
                        application.Id,
                        now,
                        AffectsBadgeCounts: alertableIssues.Count > 0 || acceptedExceptions > 0
                    ),
                    cancellationToken
                );
            }
            catch
            {
                // Live dashboard signal failures must never block telemetry ingestion
            }
        }

        if (alarmService is not null && alertableIssues.Count > 0)
        {
            foreach (var alertIssue in alertableIssues)
            {
                try
                {
                    await alarmService.NotifyNewOrRegressedIssueAsync(
                        application.Id,
                        application.Name,
                        alertIssue.IssueId,
                        alertIssue.Title,
                        alertIssue.IsRegressed,
                        alertIssue.TraceId,
                        cancellationToken
                    );
                }
                catch
                {
                    // Alarm notifications must never fail telemetry ingestion
                }
            }
        }

        return new IngestBatchResultDto(
            application.Id,
            acceptedRequests,
            acceptedSpans,
            acceptedLogs,
            now,
            acceptedExceptions,
            acceptedMetrics
        );
    }

    private async Task RecordWebVitalsRollupsAsync(
        Guid applicationId,
        IReadOnlyList<IngestWebVitalsItem> vitals,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        await MetricRollupService.RollupWriteLock.WaitAsync(cancellationToken);
        try
        {
            foreach (
                var gran in new[]
                {
                    MetricRollupGranularity.OneMinute,
                    MetricRollupGranularity.OneHour,
                }
            )
            {
                var groups = vitals.GroupBy(v =>
                    MetricRollupService.FloorToBucket(v.Timestamp ?? now, gran)
                );
                foreach (var g in groups)
                {
                    var matches = await dbContext
                        .MetricRollups.Where(r =>
                            r.ApplicationId == applicationId
                            && r.HostNodeId == null
                            && r.Granularity == gran
                            && r.BucketStart == g.Key
                        )
                        .OrderByDescending(r => r.UpdatedAt)
                        .ToListAsync(cancellationToken);

                    var rollup = matches.FirstOrDefault();
                    if (rollup is null)
                    {
                        rollup = new MetricRollup
                        {
                            Id = Guid.NewGuid(),
                            ApplicationId = applicationId,
                            HostNodeId = null,
                            Granularity = gran,
                            BucketStart = g.Key,
                        };
                        dbContext.MetricRollups.Add(rollup);
                    }
                    else if (matches.Count > 1)
                    {
                        foreach (var extra in matches.Skip(1))
                        {
                            dbContext.MetricRollups.Remove(extra);
                        }
                    }

                    foreach (var item in g)
                    {
                        var prev = rollup.WebVitalSampleCount;
                        var next = prev + 1;
                        rollup.AvgLcpMs = UpdateRollingAvg(rollup.AvgLcpMs, item.LcpMs, prev);
                        rollup.AvgInpMs = UpdateRollingAvg(rollup.AvgInpMs, item.InpMs, prev);
                        rollup.AvgClsScore = UpdateRollingAvg(
                            rollup.AvgClsScore,
                            item.ClsScore,
                            prev
                        );
                        rollup.WebVitalSampleCount = next;
                    }

                    rollup.UpdatedAt = now;
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            MetricRollupService.RollupWriteLock.Release();
        }
    }

    private static double? UpdateRollingAvg(double? existingAvg, double? incoming, int prevCount)
    {
        if (!incoming.HasValue)
        {
            return existingAvg;
        }

        if (!existingAvg.HasValue || prevCount <= 0)
        {
            return Math.Round(incoming.Value, 4);
        }

        return Math.Round((existingAvg.Value * prevCount + incoming.Value) / (prevCount + 1), 4);
    }

    private void EnforceRateLimit(Guid keyId, int rateLimitRps)
    {
        if (rateLimitRps <= 0)
        {
            return;
        }

        var currentSecond = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var cacheKey = $"lenser:ingest:rl:{keyId}:{currentSecond}";

        var counter = memoryCache.GetOrCreate(
            cacheKey,
            entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(2);
                return new RateCounter();
            }
        )!;

        var count = counter.Increment();
        if (count > rateLimitRps)
        {
            throw new RateLimitExceededException(
                $"Ingestion rate limit of {rateLimitRps} req/s exceeded."
            );
        }
    }

    private static bool IsOriginAllowed(string allowedOrigins, string? originHeader)
    {
        var entries = allowedOrigins.Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );
        if (entries.Length == 0)
        {
            return true;
        }

        foreach (var entry in entries)
        {
            if (entry == "*")
            {
                return true;
            }
        }

        if (string.IsNullOrWhiteSpace(originHeader))
        {
            return false;
        }

        var normalizedOrigin = originHeader.Trim().TrimEnd('/');
        foreach (var entry in entries)
        {
            if (
                string.Equals(
                    entry.TrimEnd('/'),
                    normalizedOrigin,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                return true;
            }
        }

        return false;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static bool IsLowerHex12(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != 12)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (ch is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    private async Task EnsureApplicationReleaseTrackedAsync(
        Guid applicationId,
        string appVersion,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        var cacheKey = $"lenser:release:{applicationId:N}:{appVersion}";
        if (memoryCache.TryGetValue(cacheKey, out _))
        {
            return;
        }

        var existing = await dbContext.ApplicationReleases.FirstOrDefaultAsync(
            r => r.ApplicationId == applicationId && r.AppVersion == appVersion,
            cancellationToken
        );
        if (existing is null)
        {
            dbContext.ApplicationReleases.Add(
                new ApplicationRelease
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = applicationId,
                    AppVersion = appVersion,
                    FirstSeenAt = now,
                    LastSeenAt = now,
                }
            );
        }
        else if (now > existing.LastSeenAt)
        {
            existing.LastSeenAt = now;
        }

        memoryCache.Set(cacheKey, true, TimeSpan.FromHours(6));
    }

    private sealed class RateCounter
    {
        private int _count;

        public int Increment() => Interlocked.Increment(ref _count);
    }
}
