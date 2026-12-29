using System.Globalization;
using System.Text.RegularExpressions;
using App.Core.Applications;
using App.Core.Exceptions;
using App.Core.Observability;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed partial class ApplicationService(AppDbContext dbContext) : IApplicationService
{
    public async Task<IReadOnlyList<ApplicationDto>> GetApplicationsAsync(
        ApplicationEnvironment? environment = null,
        CancellationToken cancellationToken = default
    )
    {
        var query = dbContext.Applications.AsNoTracking();
        if (environment.HasValue)
        {
            query = query.Where(a => a.Environment == environment.Value);
        }

        var apps = await query
            .OrderByDescending(a => a.IsSystemSelfMonitor)
            .ThenBy(a => a.Name)
            .ToListAsync(cancellationToken);

        return await MapApplicationDtosAsync(apps, cancellationToken);
    }

    public async Task<ApplicationDto?> GetApplicationByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var app = await dbContext
            .Applications.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

        if (app is null)
        {
            return null;
        }

        var mapped = await MapApplicationDtosAsync([app], cancellationToken);
        return mapped[0];
    }

    public async Task<ApplicationDto> CreateApplicationAsync(
        CreateApplicationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var trimmedName = request.Name.Trim();
        if (trimmedName.Length < 2)
        {
            throw new DomainValidationException(
                "Application name must be at least 2 characters.",
                "Invalid application name"
            );
        }

        var duplicateExists = await dbContext
            .Applications.AsNoTracking()
            .AnyAsync(
                a =>
                    a.Environment == request.Environment
                    && a.Name.ToLower() == trimmedName.ToLower(),
                cancellationToken
            );
        if (duplicateExists)
        {
            throw new ConflictException(
                $"An application named '{trimmedName}' already exists in {request.Environment}.",
                "Duplicate application"
            );
        }

        var slug = await GenerateUniqueSlugAsync(trimmedName, cancellationToken);

        var entity = new Application
        {
            Id = Guid.NewGuid(),
            Name = trimmedName,
            Slug = slug,
            Environment = request.Environment,
            Description = string.IsNullOrWhiteSpace(request.Description)
                ? null
                : request.Description.Trim(),
            IsSystemSelfMonitor = false,
            LogRetentionDays = request.LogRetentionDays,
            RequestRetentionDays = request.RequestRetentionDays,
            IssueRetentionDays = request.IssueRetentionDays,
            HealthStatus = ApplicationHealthStatus.Healthy,
        };

        dbContext.Applications.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return (await MapApplicationDtosAsync([entity], cancellationToken))[0];
    }

    public async Task<ApplicationDto> UpdateApplicationAsync(
        Guid id,
        UpdateApplicationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var entity =
            await dbContext.Applications.FirstOrDefaultAsync(a => a.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Application '{id}' was not found.");

        var trimmedName = request.Name.Trim();
        if (trimmedName.Length < 2)
        {
            throw new DomainValidationException(
                "Application name must be at least 2 characters.",
                "Invalid application name"
            );
        }

        var duplicateExists = await dbContext
            .Applications.AsNoTracking()
            .AnyAsync(
                a =>
                    a.Id != id
                    && a.Environment == request.Environment
                    && a.Name.ToLower() == trimmedName.ToLower(),
                cancellationToken
            );
        if (duplicateExists)
        {
            throw new ConflictException(
                $"An application named '{trimmedName}' already exists in {request.Environment}.",
                "Duplicate application"
            );
        }

        entity.Name = trimmedName;
        if (!entity.IsSystemSelfMonitor)
        {
            entity.Environment = request.Environment;
        }
        entity.Description = string.IsNullOrWhiteSpace(request.Description)
            ? null
            : request.Description.Trim();
        entity.LogRetentionDays = request.LogRetentionDays;
        entity.RequestRetentionDays = request.RequestRetentionDays;
        entity.IssueRetentionDays = request.IssueRetentionDays;

        await dbContext.SaveChangesAsync(cancellationToken);
        return (await MapApplicationDtosAsync([entity], cancellationToken))[0];
    }

    public async Task<bool> DeleteApplicationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.Applications.FirstOrDefaultAsync(
            a => a.Id == id,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        if (entity.IsSystemSelfMonitor)
        {
            throw new DomainValidationException(
                "The built-in Lenser self-monitoring application cannot be deleted.",
                "Protected system application"
            );
        }

        // Clear ExceptionOccurrence, MetricSample, MetricRollup, AlarmIncident, AlarmRule, and AlarmSilenceWindow links before removing Application/InboundRequestEvents (NoAction FKs)
        if (dbContext.Database.IsRelational())
        {
            await dbContext
                .ExceptionOccurrences.Where(o => o.ApplicationId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .MetricSamples.Where(m => m.ApplicationId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .MetricRollups.Where(r => r.ApplicationId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .AlarmSilenceWindows.Where(w => w.ApplicationId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .AlarmIncidents.Where(i => i.ApplicationId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .AlarmRules.Where(r => r.ApplicationId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .SyntheticMonitors.Where(m => m.ApplicationId == id)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(m => m.ApplicationId, (Guid?)null),
                    cancellationToken
                );
        }
        else
        {
            var occs = await dbContext
                .ExceptionOccurrences.Where(o => o.ApplicationId == id)
                .ToListAsync(cancellationToken);
            if (occs.Count > 0)
            {
                dbContext.ExceptionOccurrences.RemoveRange(occs);
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            var samples = await dbContext
                .MetricSamples.Where(m => m.ApplicationId == id)
                .ToListAsync(cancellationToken);
            if (samples.Count > 0)
            {
                dbContext.MetricSamples.RemoveRange(samples);
            }

            var rollups = await dbContext
                .MetricRollups.Where(r => r.ApplicationId == id)
                .ToListAsync(cancellationToken);
            if (rollups.Count > 0)
            {
                dbContext.MetricRollups.RemoveRange(rollups);
            }

            var silences = await dbContext
                .AlarmSilenceWindows.Where(w => w.ApplicationId == id)
                .ToListAsync(cancellationToken);
            if (silences.Count > 0)
            {
                dbContext.AlarmSilenceWindows.RemoveRange(silences);
            }

            var incidents = await dbContext
                .AlarmIncidents.Where(i => i.ApplicationId == id)
                .ToListAsync(cancellationToken);
            if (incidents.Count > 0)
            {
                dbContext.AlarmIncidents.RemoveRange(incidents);
            }

            var rules = await dbContext
                .AlarmRules.Where(r => r.ApplicationId == id)
                .ToListAsync(cancellationToken);
            if (rules.Count > 0)
            {
                dbContext.AlarmRules.RemoveRange(rules);
            }

            var monitors = await dbContext
                .SyntheticMonitors.Where(m => m.ApplicationId == id)
                .ToListAsync(cancellationToken);
            foreach (var mon in monitors)
            {
                mon.ApplicationId = null;
            }
        }

        var hostNodeIds = await dbContext
            .HostNodes.Where(h => h.ApplicationId == id)
            .Select(h => h.Id)
            .ToListAsync(cancellationToken);

        if (hostNodeIds.Count > 0)
        {
            if (dbContext.Database.IsRelational())
            {
                await dbContext
                    .InboundRequestEvents.Where(r =>
                        r.HostNodeId.HasValue && hostNodeIds.Contains(r.HostNodeId.Value)
                    )
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(r => r.HostNodeId, (Guid?)null),
                        cancellationToken
                    );
                await dbContext
                    .LogEntries.Where(l =>
                        l.HostNodeId.HasValue && hostNodeIds.Contains(l.HostNodeId.Value)
                    )
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(l => l.HostNodeId, (Guid?)null),
                        cancellationToken
                    );
                await dbContext
                    .HostNodes.Where(h => h.ApplicationId == id)
                    .ExecuteDeleteAsync(cancellationToken);
            }
            else
            {
                var reqs = await dbContext
                    .InboundRequestEvents.Where(r =>
                        r.HostNodeId.HasValue && hostNodeIds.Contains(r.HostNodeId.Value)
                    )
                    .ToListAsync(cancellationToken);
                foreach (var req in reqs)
                {
                    req.HostNodeId = null;
                }

                var logs = await dbContext
                    .LogEntries.Where(l =>
                        l.HostNodeId.HasValue && hostNodeIds.Contains(l.HostNodeId.Value)
                    )
                    .ToListAsync(cancellationToken);
                foreach (var log in logs)
                {
                    log.HostNodeId = null;
                }

                var nodes = await dbContext
                    .HostNodes.Where(h => h.ApplicationId == id)
                    .ToListAsync(cancellationToken);
                dbContext.HostNodes.RemoveRange(nodes);
            }
        }

        dbContext.Applications.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<IngestionKeyDto>> GetIngestionKeysAsync(
        Guid applicationId,
        CancellationToken cancellationToken = default
    )
    {
        var appExists = await dbContext
            .Applications.AsNoTracking()
            .AnyAsync(a => a.Id == applicationId, cancellationToken);
        if (!appExists)
        {
            throw new NotFoundException($"Application '{applicationId}' was not found.");
        }

        return await dbContext
            .IngestionKeys.AsNoTracking()
            .Where(k => k.ApplicationId == applicationId)
            .OrderByDescending(k => k.CreatedAt)
            .Select(k => new IngestionKeyDto(
                k.Id,
                k.ApplicationId,
                k.Name,
                k.KeyType,
                k.KeyPrefix,
                k.AllowedOrigins,
                k.RateLimitRps,
                k.RevokedAt,
                k.LastUsedAt,
                k.CreatedAt
            ))
            .ToListAsync(cancellationToken);
    }

    public async Task<CreatedIngestionKeyDto> CreateIngestionKeyAsync(
        Guid applicationId,
        CreateIngestionKeyRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var appExists = await dbContext
            .Applications.AsNoTracking()
            .AnyAsync(a => a.Id == applicationId, cancellationToken);
        if (!appExists)
        {
            throw new NotFoundException($"Application '{applicationId}' was not found.");
        }

        var trimmedName = request.Name.Trim();
        if (trimmedName.Length < 2)
        {
            throw new DomainValidationException(
                "Ingestion key name must be at least 2 characters.",
                "Invalid key name"
            );
        }

        var generated = IngestionKeyGenerator.Generate();
        var entity = new IngestionKey
        {
            Id = Guid.NewGuid(),
            ApplicationId = applicationId,
            Name = trimmedName,
            KeyType = request.KeyType,
            KeyPrefix = generated.KeyPrefix,
            KeyHash = generated.KeyHash,
            AllowedOrigins = string.IsNullOrWhiteSpace(request.AllowedOrigins)
                ? null
                : request.AllowedOrigins.Trim(),
            RateLimitRps = request.RateLimitRps,
        };

        dbContext.IngestionKeys.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        var dto = new IngestionKeyDto(
            entity.Id,
            entity.ApplicationId,
            entity.Name,
            entity.KeyType,
            entity.KeyPrefix,
            entity.AllowedOrigins,
            entity.RateLimitRps,
            entity.RevokedAt,
            entity.LastUsedAt,
            entity.CreatedAt
        );
        return new CreatedIngestionKeyDto(dto, generated.PlaintextKey);
    }

    public async Task<IngestionKeyDto> RevokeIngestionKeyAsync(
        Guid applicationId,
        Guid keyId,
        CancellationToken cancellationToken = default
    )
    {
        var entity =
            await dbContext.IngestionKeys.FirstOrDefaultAsync(
                k => k.Id == keyId && k.ApplicationId == applicationId,
                cancellationToken
            ) ?? throw new NotFoundException($"Ingestion key '{keyId}' was not found.");

        entity.RevokedAt ??= DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        return new IngestionKeyDto(
            entity.Id,
            entity.ApplicationId,
            entity.Name,
            entity.KeyType,
            entity.KeyPrefix,
            entity.AllowedOrigins,
            entity.RateLimitRps,
            entity.RevokedAt,
            entity.LastUsedAt,
            entity.CreatedAt
        );
    }

    public async Task<Guid> EnsureSystemSelfMonitorSeededAsync(
        ApplicationEnvironment environment,
        CancellationToken cancellationToken = default
    )
    {
        using var _ = LenserSuppressionScope.Begin();

        var existing = await dbContext.Applications.FirstOrDefaultAsync(
            a => a.IsSystemSelfMonitor,
            cancellationToken
        );
        if (existing is not null)
        {
            return existing.Id;
        }

        var selfMonitor = new Application
        {
            Id = Guid.NewGuid(),
            Name = "Lenser",
            Slug = "lenser",
            Environment = environment,
            Description =
                "Built-in self-monitoring telemetry for this Lenser API and Angular SPA instance.",
            IsSystemSelfMonitor = true,
            HealthStatus = ApplicationHealthStatus.Healthy,
            LastSeenAt = DateTimeOffset.UtcNow,
        };

        dbContext.Applications.Add(selfMonitor);
        await dbContext.SaveChangesAsync(cancellationToken);

        return selfMonitor.Id;
    }

    private async Task<IReadOnlyList<ApplicationDto>> MapApplicationDtosAsync(
        IReadOnlyList<Application> apps,
        CancellationToken cancellationToken
    )
    {
        if (apps.Count == 0)
        {
            return [];
        }

        var appIds = apps.Select(a => a.Id).ToList();
        var now = DateTimeOffset.UtcNow;
        var windowStart = now.AddHours(-24);
        var recentCutoff = now.AddMinutes(-15);
        var offlineThreshold = now.AddMinutes(-2);

        var activeKeysByApp = await dbContext
            .IngestionKeys.AsNoTracking()
            .Where(k => appIds.Contains(k.ApplicationId) && k.RevokedAt == null)
            .GroupBy(k => k.ApplicationId)
            .Select(g => new { ApplicationId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ApplicationId, x => x.Count, cancellationToken);

        var reqAggs = await dbContext
            .InboundRequestEvents.AsNoTracking()
            .Where(r => appIds.Contains(r.ApplicationId) && r.Timestamp >= windowStart)
            .GroupBy(r => r.ApplicationId)
            .Select(g => new
            {
                ApplicationId = g.Key,
                Count = g.LongCount(),
                Errors = g.LongCount(x => x.StatusCode >= 500),
                Avg = g.Average(x => x.DurationMs),
                MaxTimestamp = g.Max(x => x.Timestamp),
            })
            .ToListAsync(cancellationToken);

        var latest5xxReqs = await dbContext
            .InboundRequestEvents.AsNoTracking()
            .Where(r =>
                appIds.Contains(r.ApplicationId)
                && r.Timestamp >= windowStart
                && r.StatusCode >= 500
            )
            .OrderByDescending(r => r.Timestamp)
            .Select(r => new
            {
                r.ApplicationId,
                r.Method,
                r.Path,
                r.StatusCode,
                r.Timestamp,
            })
            .Take(200)
            .ToListAsync(cancellationToken);

        var rollupP95ByApp = await dbContext
            .MetricRollups.AsNoTracking()
            .Where(r =>
                r.ApplicationId.HasValue
                && appIds.Contains(r.ApplicationId.Value)
                && r.HostNodeId == null
                && r.Granularity == MetricRollupGranularity.OneMinute
                && r.BucketStart >= windowStart
                && r.RequestCount > 0
            )
            .GroupBy(r => r.ApplicationId!.Value)
            .Select(g => new { ApplicationId = g.Key, P95 = g.Max(x => x.P95DurationMs) })
            .ToDictionaryAsync(x => x.ApplicationId, x => x.P95, cancellationToken);

        var missingP95AppIds = reqAggs
            .Where(a => a.Count > 0 && !rollupP95ByApp.ContainsKey(a.ApplicationId))
            .Select(a => a.ApplicationId)
            .ToList();
        if (missingP95AppIds.Count > 0)
        {
            var rawDurations = await dbContext
                .InboundRequestEvents.AsNoTracking()
                .Where(r =>
                    missingP95AppIds.Contains(r.ApplicationId) && r.Timestamp >= windowStart
                )
                .Select(r => new { r.ApplicationId, r.DurationMs })
                .ToListAsync(cancellationToken);
            foreach (var grp in rawDurations.GroupBy(x => x.ApplicationId))
            {
                var sorted = grp.Select(x => x.DurationMs).OrderBy(d => d).ToList();
                rollupP95ByApp[grp.Key] = Math.Round(ComputePercentile(sorted, 0.95), 2);
            }
        }

        var errorLogs = await dbContext
            .LogEntries.AsNoTracking()
            .Where(l =>
                appIds.Contains(l.ApplicationId)
                && l.Timestamp >= windowStart
                && l.Level >= TelemetryLogLevel.Error
            )
            .OrderByDescending(l => l.Timestamp)
            .Select(l => new
            {
                l.ApplicationId,
                l.Level,
                l.Category,
                l.Message,
                l.Timestamp,
            })
            .ToListAsync(cancellationToken);

        var openIssues = await dbContext
            .ExceptionIssues.AsNoTracking()
            .Where(i => appIds.Contains(i.ApplicationId) && i.Status == ExceptionIssueStatus.Open)
            .OrderByDescending(i => i.LastSeenAt)
            .Select(i => new
            {
                i.ApplicationId,
                i.Title,
                i.IsRegressed,
                i.OccurrenceCount,
            })
            .ToListAsync(cancellationToken);

        var activeIncidents = await dbContext
            .AlarmIncidents.AsNoTracking()
            .Where(i =>
                i.ApplicationId.HasValue
                && appIds.Contains(i.ApplicationId.Value)
                && i.Status != AlarmIncidentStatus.Resolved
            )
            .OrderByDescending(i => i.TriggeredAt)
            .Select(i => new
            {
                ApplicationId = i.ApplicationId!.Value,
                i.Severity,
                i.Title,
            })
            .ToListAsync(cancellationToken);

        var appHosts = await dbContext
            .HostNodes.AsNoTracking()
            .Where(h => h.ApplicationId.HasValue && appIds.Contains(h.ApplicationId.Value))
            .Select(h => new
            {
                ApplicationId = h.ApplicationId!.Value,
                h.HostName,
                h.LastHeartbeatAt,
            })
            .ToListAsync(cancellationToken);

        var latest5xxByApp = latest5xxReqs
            .GroupBy(x => x.ApplicationId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var x = g.First();
                    return (x.Method, x.Path, x.StatusCode);
                }
            );

        var statsByApp = reqAggs.ToDictionary(
            a => a.ApplicationId,
            a =>
            {
                var p95 = rollupP95ByApp.TryGetValue(a.ApplicationId, out var rP95)
                    ? Math.Round(rP95, 2)
                    : 0;
                latest5xxByApp.TryGetValue(a.ApplicationId, out var latest5xx);
                return (
                    Count: a.Count,
                    Errors: a.Errors,
                    Avg: Math.Round(a.Avg, 2),
                    P95: p95,
                    Latest5xx: latest5xx,
                    HasRecent15m: a.MaxTimestamp >= recentCutoff
                );
            }
        );

        var errorLogsByApp = errorLogs
            .GroupBy(l => l.ApplicationId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var openIssuesByApp = openIssues
            .GroupBy(i => i.ApplicationId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var incidentsByApp = activeIncidents
            .GroupBy(i => i.ApplicationId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var hostsByApp = appHosts
            .GroupBy(h => h.ApplicationId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return apps.Select(a =>
            {
                var appIdString = a.Id.ToString();
                var keyCount = activeKeysByApp.GetValueOrDefault(a.Id, 0);
                var stats = statsByApp.GetValueOrDefault(a.Id);
                var appErrorLogs = errorLogsByApp.GetValueOrDefault(a.Id);
                var appOpenIssues = openIssuesByApp.GetValueOrDefault(a.Id);
                var appIncidents = incidentsByApp.GetValueOrDefault(a.Id);
                var hostsForApp = hostsByApp.GetValueOrDefault(a.Id);

                var signals = new List<ApplicationHealthSignalDto>();

                if (appIncidents is { Count: > 0 })
                {
                    var hasCritical = appIncidents.Any(i => i.Severity == AlarmSeverity.Critical);
                    signals.Add(
                        new ApplicationHealthSignalDto(
                            Code: "active_incidents",
                            Severity: hasCritical ? "critical" : "warning",
                            Label: appIncidents.Count == 1
                                ? "1 active incident"
                                : $"{appIncidents.Count.ToString("N0", CultureInfo.InvariantCulture)} active incidents",
                            Detail: $"Latest: {TruncateText(appIncidents[0].Title, 90)}",
                            ActionRoute: "/alarms",
                            ActionQueryParams: new Dictionary<string, string>
                            {
                                ["appId"] = appIdString,
                                ["tab"] = "incidents",
                            }
                        )
                    );
                }

                if (appOpenIssues is { Count: > 0 })
                {
                    var regressedCount = appOpenIssues.Count(i => i.IsRegressed);
                    var issueQuery = new Dictionary<string, string>
                    {
                        ["appId"] = appIdString,
                        ["status"] = "0",
                    };
                    if (regressedCount > 0)
                    {
                        issueQuery["regressedOnly"] = "true";
                    }

                    var issueLabel =
                        $"{appOpenIssues.Count.ToString("N0", CultureInfo.InvariantCulture)} open issue{(appOpenIssues.Count == 1 ? "" : "s")}";
                    if (regressedCount > 0)
                    {
                        issueLabel =
                            $"{issueLabel} ({regressedCount.ToString("N0", CultureInfo.InvariantCulture)} regressed)";
                    }

                    signals.Add(
                        new ApplicationHealthSignalDto(
                            Code: "open_issues",
                            Severity: regressedCount > 0 ? "critical" : "warning",
                            Label: issueLabel,
                            Detail: $"Latest: {TruncateText(appOpenIssues[0].Title, 90)}",
                            ActionRoute: "/issues",
                            ActionQueryParams: issueQuery
                        )
                    );
                }

                if (stats.Errors > 0)
                {
                    var errorRatePct = Math.Round(
                        (double)stats.Errors / Math.Max(1, stats.Count) * 100.0,
                        1
                    );
                    signals.Add(
                        new ApplicationHealthSignalDto(
                            Code: "http_5xx",
                            Severity: stats.Errors >= 5 && errorRatePct >= 10.0
                                ? "critical"
                                : "warning",
                            Label: $"{stats.Errors.ToString("N0", CultureInfo.InvariantCulture)} HTTP 5xx ({errorRatePct.ToString("0.#", CultureInfo.InvariantCulture)}%)",
                            Detail: $"Latest: {stats.Latest5xx.Method} {TruncateText(stats.Latest5xx.Path ?? "/", 60)} ({stats.Latest5xx.StatusCode})",
                            ActionRoute: "/explorer",
                            ActionQueryParams: new Dictionary<string, string>
                            {
                                ["appId"] = appIdString,
                                ["tab"] = "requests",
                                ["statusGroup"] = "5xx",
                            }
                        )
                    );
                }

                if (appErrorLogs is { Count: > 0 })
                {
                    var criticalLogs = appErrorLogs.Count(l =>
                        l.Level == TelemetryLogLevel.Critical
                    );
                    signals.Add(
                        new ApplicationHealthSignalDto(
                            Code: "error_logs",
                            Severity: criticalLogs >= 5 ? "critical" : "warning",
                            Label: appErrorLogs.Count == 1
                                ? "1 error log (24h)"
                                : $"{appErrorLogs.Count.ToString("N0", CultureInfo.InvariantCulture)} error logs (24h)",
                            Detail: $"Latest: [{appErrorLogs[0].Level}] {TruncateText(appErrorLogs[0].Message, 80)}",
                            ActionRoute: "/explorer",
                            ActionQueryParams: new Dictionary<string, string>
                            {
                                ["appId"] = appIdString,
                                ["tab"] = "logs",
                                ["minLevel"] = "4",
                            }
                        )
                    );
                }

                if (stats.Count >= 3 && stats.P95 >= 1000.0)
                {
                    signals.Add(
                        new ApplicationHealthSignalDto(
                            Code: "high_latency",
                            Severity: "warning",
                            Label: $"P95 {stats.P95.ToString("#,0.#", CultureInfo.InvariantCulture)} ms",
                            Detail: "95th percentile response time exceeds 1,000 ms (24h).",
                            ActionRoute: "/traces",
                            ActionQueryParams: new Dictionary<string, string>
                            {
                                ["appId"] = appIdString,
                                ["minDurationMs"] = "1000",
                            }
                        )
                    );
                }

                if (hostsForApp is { Count: > 0 })
                {
                    var offlineHosts = hostsForApp
                        .Where(h =>
                            !h.LastHeartbeatAt.HasValue
                            || h.LastHeartbeatAt.Value < offlineThreshold
                        )
                        .ToList();
                    if (offlineHosts.Count > 0)
                    {
                        var allHostsOffline =
                            offlineHosts.Count == hostsForApp.Count
                            && !a.IsSystemSelfMonitor
                            && !stats.HasRecent15m;
                        signals.Add(
                            new ApplicationHealthSignalDto(
                                Code: "offline_hosts",
                                Severity: allHostsOffline ? "offline" : "warning",
                                Label: offlineHosts.Count == 1
                                    ? $"1 host offline ({offlineHosts[0].HostName})"
                                    : $"{offlineHosts.Count.ToString("N0", CultureInfo.InvariantCulture)} hosts offline",
                                Detail: $"Missed heartbeat (>2m) from {offlineHosts[0].HostName}.",
                                ActionRoute: "/hosts",
                                ActionQueryParams: new Dictionary<string, string>
                                {
                                    ["appId"] = appIdString,
                                }
                            )
                        );
                    }
                }

                ApplicationHealthStatus computedHealth;
                if (signals.Any(s => s.Severity == "critical"))
                {
                    computedHealth = ApplicationHealthStatus.Critical;
                }
                else if (signals.Count > 0 && signals.All(s => s.Severity == "offline"))
                {
                    computedHealth = ApplicationHealthStatus.Offline;
                }
                else if (signals.Count > 0)
                {
                    computedHealth = ApplicationHealthStatus.Warning;
                }
                else
                {
                    computedHealth = ApplicationHealthStatus.Healthy;
                }

                var healthSummary =
                    signals.Count == 0
                        ? "Healthy — no open issues, active incidents, HTTP 5xx responses, or error logs in the last 24h."
                        : $"{string.Join(" · ", signals.Select(s => s.Label))} — {signals[0].Detail}";

                return new ApplicationDto(
                    a.Id,
                    a.Name,
                    a.Slug,
                    a.Environment,
                    a.Description,
                    a.IsSystemSelfMonitor,
                    a.LogRetentionDays,
                    a.RequestRetentionDays,
                    a.IssueRetentionDays,
                    a.LastSeenAt,
                    computedHealth,
                    keyCount,
                    stats.Count,
                    stats.Errors,
                    stats.Avg,
                    stats.P95,
                    a.CreatedAt,
                    a.ModifiedAt,
                    appOpenIssues?.Count ?? 0,
                    appIncidents?.Count ?? 0,
                    appErrorLogs?.Count ?? 0,
                    healthSummary,
                    signals
                );
            })
            .ToList();
    }

    private static string TruncateText(string value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var normalized = value.Trim().ReplaceLineEndings(" ");
        return normalized.Length <= maxLength ? normalized : $"{normalized[..maxLength]}…";
    }

    private async Task<string> GenerateUniqueSlugAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        var baseSlug = NonSlugCharRegex().Replace(name.ToLowerInvariant(), "-").Trim('-');
        if (string.IsNullOrEmpty(baseSlug))
        {
            baseSlug = "app";
        }

        if (baseSlug.Length > 120)
        {
            baseSlug = baseSlug[..120].TrimEnd('-');
        }

        var candidate = baseSlug;
        var suffix = 2;
        while (
            await dbContext
                .Applications.AsNoTracking()
                .AnyAsync(a => a.Slug == candidate, cancellationToken)
        )
        {
            candidate = $"{baseSlug}-{suffix}";
            suffix++;
        }

        return candidate;
    }

    internal static double ComputePercentile(IReadOnlyList<double> sortedValues, double percentile)
    {
        if (sortedValues.Count == 0)
        {
            return 0;
        }

        if (sortedValues.Count == 1)
        {
            return sortedValues[0];
        }

        var index = (int)Math.Ceiling(percentile * sortedValues.Count) - 1;
        return sortedValues[Math.Clamp(index, 0, sortedValues.Count - 1)];
    }

    [GeneratedRegex("[^a-z0-9]+", RegexOptions.Compiled)]
    private static partial Regex NonSlugCharRegex();
}
