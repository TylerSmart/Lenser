using System.Text.Json;
using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Common;
using App.Core.Exceptions;
using App.Core.Hosts;
using App.Core.Interfaces;
using App.Core.LiveTail;
using App.Core.Notifications;
using App.Core.Observability;
using App.Core.Push;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class AlarmService(
    AppDbContext dbContext,
    INotificationChannelService? notificationChannelService = null,
    ITelemetryStreamBroadcaster? streamBroadcaster = null,
    IUserContext? userContext = null,
    IPushNotificationService? pushNotificationService = null,
    INotificationService? notificationService = null
) : IAlarmService
{
    private readonly ITelemetryStreamBroadcaster _broadcaster =
        streamBroadcaster ?? NoOpTelemetryStreamBroadcaster.Instance;

    private static readonly (
        AlarmRuleType RuleType,
        string Name,
        AlarmSeverity Severity,
        double Threshold,
        int WindowMinutes,
        int CooldownMinutes,
        bool AutoResolve,
        int MinSampleCount
    )[] DefaultPack =
    [
        (
            AlarmRuleType.ExploitProbeBurst,
            "Exploit / Scanner Probe Burst",
            AlarmSeverity.Warning,
            5,
            5,
            15,
            true,
            1
        ),
        (
            AlarmRuleType.AuthBruteForce,
            "Auth Brute-Force / Credential Stuffing",
            AlarmSeverity.Warning,
            8,
            5,
            15,
            true,
            1
        ),
        (
            AlarmRuleType.Http5xxSpike,
            "HTTP 5xx Error Spike",
            AlarmSeverity.Critical,
            5,
            5,
            15,
            true,
            1
        ),
        (
            AlarmRuleType.NewOrRegressedException,
            "New or Regressed Unhandled Exception",
            AlarmSeverity.Critical,
            1,
            10,
            30,
            false,
            1
        ),
        (
            AlarmRuleType.HighP95Latency,
            "High P95 Endpoint Latency (ms)",
            AlarmSeverity.Warning,
            2000,
            5,
            15,
            true,
            5
        ),
        (
            AlarmRuleType.ResourceSaturation,
            "CPU / RAM / GPU / Disk Saturation (%)",
            AlarmSeverity.Critical,
            90,
            5,
            15,
            true,
            1
        ),
        (
            AlarmRuleType.HeartbeatMissing,
            "Heartbeat Missing (App or Host Offline)",
            AlarmSeverity.Critical,
            2,
            10,
            30,
            true,
            1
        ),
        (
            AlarmRuleType.GpuThermalThreshold,
            "GPU Thermal Threshold (°C)",
            AlarmSeverity.Warning,
            85,
            5,
            15,
            true,
            1
        ),
        (
            AlarmRuleType.SyntheticMonitorDown,
            "Synthetic Monitor Down",
            AlarmSeverity.Critical,
            2,
            5,
            15,
            true,
            1
        ),
        (
            AlarmRuleType.SslCertificateExpiring,
            "TLS Certificate Expiring Soon (days)",
            AlarmSeverity.Warning,
            14,
            60,
            1440,
            true,
            1
        ),
    ];

    public async Task EnsureDefaultAlarmPackSeededAsync(
        CancellationToken cancellationToken = default
    )
    {
        using var _ = LenserSuppressionScope.Begin();

        var existingBuiltInRules = await dbContext
            .AlarmRules.Where(r => r.IsBuiltInDefault)
            .ToListAsync(cancellationToken);

        var present = existingBuiltInRules.Select(r => r.RuleType).ToHashSet();
        var changed = false;

        foreach (var existing in existingBuiltInRules)
        {
            if (existing.AutoResolveConsecutiveHealthyChecks <= 0)
            {
                var def = DefaultPack.FirstOrDefault(d => d.RuleType == existing.RuleType);
                existing.AutoResolveConsecutiveHealthyChecks = 2;
                if (def != default)
                {
                    existing.AutoResolve = def.AutoResolve;
                }
                changed = true;
            }

            if (existing.MinSampleCount <= 0)
            {
                var def = DefaultPack.FirstOrDefault(d => d.RuleType == existing.RuleType);
                existing.MinSampleCount = def != default ? def.MinSampleCount : 1;
                changed = true;
            }
        }

        foreach (var def in DefaultPack)
        {
            if (present.Contains(def.RuleType))
            {
                continue;
            }

            dbContext.AlarmRules.Add(
                new AlarmRule
                {
                    Id = Guid.NewGuid(),
                    Name = def.Name,
                    RuleType = def.RuleType,
                    Severity = def.Severity,
                    ThresholdValue = def.Threshold,
                    WindowMinutes = def.WindowMinutes,
                    CooldownMinutes = def.CooldownMinutes,
                    IsBuiltInDefault = true,
                    IsEnabled = true,
                    AutoResolve = def.AutoResolve,
                    AutoResolveConsecutiveHealthyChecks = 2,
                    MinSampleCount = def.MinSampleCount,
                }
            );
            changed = true;
        }

        if (changed)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<IReadOnlyList<AlarmRuleDto>> GetRulesAsync(
        Guid? applicationId = null,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    )
    {
        var query = dbContext.AlarmRules.AsNoTracking();
        var filterIds = ApplicationFilterHelper.Normalize(applicationId, applicationIds);
        if (filterIds is { Count: > 0 })
        {
            query = query.Where(r =>
                r.ApplicationId == null || filterIds.Contains(r.ApplicationId.Value)
            );
        }

        return await query
            .OrderByDescending(r => r.IsBuiltInDefault)
            .ThenBy(r => r.RuleType)
            .ThenBy(r => r.Name)
            .Select(r => new AlarmRuleDto(
                r.Id,
                r.ApplicationId,
                r.Application != null ? r.Application.Name : null,
                r.HostNodeId,
                r.HostNode != null ? r.HostNode.HostName : null,
                r.Name,
                r.RuleType,
                r.Severity,
                r.ThresholdValue,
                r.WindowMinutes,
                r.CooldownMinutes,
                r.IsBuiltInDefault,
                r.IsEnabled,
                r.CreatedAt,
                r.ModifiedAt,
                r.AutoResolve,
                r.AutoResolveConsecutiveHealthyChecks,
                r.MinSampleCount,
                r.UseMedianLatency,
                r.TargetPathPattern,
                r.ExcludedPathPatterns
            ))
            .ToListAsync(cancellationToken);
    }

    public async Task<AlarmRuleDto> CreateRuleAsync(
        CreateAlarmRuleRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var name = request.Name.Trim();
        if (name.Length < 2)
        {
            throw new DomainValidationException(
                "Alarm rule name must be at least 2 characters.",
                "Invalid alarm rule"
            );
        }

        var entity = new AlarmRule
        {
            Id = Guid.NewGuid(),
            Name = name,
            RuleType = request.RuleType,
            Severity = request.Severity,
            ThresholdValue = request.ThresholdValue,
            WindowMinutes = request.WindowMinutes,
            CooldownMinutes = request.CooldownMinutes,
            ApplicationId = request.ApplicationId,
            HostNodeId = request.HostNodeId,
            IsBuiltInDefault = false,
            IsEnabled = request.IsEnabled,
            AutoResolve = request.AutoResolve,
            AutoResolveConsecutiveHealthyChecks = request.AutoResolveConsecutiveHealthyChecks,
            MinSampleCount = Math.Clamp(request.MinSampleCount, 1, 10000),
            UseMedianLatency = request.UseMedianLatency,
            TargetPathPattern = AlarmPathMatcher.NormalizePatterns(request.TargetPathPattern),
            ExcludedPathPatterns = AlarmPathMatcher.NormalizePatterns(request.ExcludedPathPatterns),
        };

        dbContext.AlarmRules.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return (await GetRuleByIdAsync(entity.Id, cancellationToken))!;
    }

    public async Task<AlarmRuleDto> UpdateRuleAsync(
        Guid id,
        UpdateAlarmRuleRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var entity =
            await dbContext.AlarmRules.FirstOrDefaultAsync(r => r.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Alarm rule '{id}' was not found.");

        var name = request.Name.Trim();
        if (name.Length < 2)
        {
            throw new DomainValidationException(
                "Alarm rule name must be at least 2 characters.",
                "Invalid alarm rule"
            );
        }

        entity.Name = name;
        entity.RuleType = request.RuleType;
        entity.Severity = request.Severity;
        entity.ThresholdValue = request.ThresholdValue;
        entity.WindowMinutes = request.WindowMinutes;
        entity.CooldownMinutes = request.CooldownMinutes;
        entity.ApplicationId = request.ApplicationId;
        entity.HostNodeId = request.HostNodeId;
        entity.IsEnabled = request.IsEnabled;
        entity.AutoResolve = request.AutoResolve;
        entity.AutoResolveConsecutiveHealthyChecks = request.AutoResolveConsecutiveHealthyChecks;
        entity.MinSampleCount = Math.Clamp(request.MinSampleCount, 1, 10000);
        entity.UseMedianLatency = request.UseMedianLatency;
        entity.TargetPathPattern = AlarmPathMatcher.NormalizePatterns(request.TargetPathPattern);
        entity.ExcludedPathPatterns = AlarmPathMatcher.NormalizePatterns(
            request.ExcludedPathPatterns
        );

        await dbContext.SaveChangesAsync(cancellationToken);
        return (await GetRuleByIdAsync(entity.Id, cancellationToken))!;
    }

    public async Task<bool> DeleteRuleAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await dbContext.AlarmRules.FirstOrDefaultAsync(
            r => r.Id == id,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        dbContext.AlarmRules.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<PagedResultDto<AlarmIncidentDto>> SearchIncidentsAsync(
        AlarmIncidentQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);

        var q = dbContext.AlarmIncidents.AsNoTracking();
        var filterIds = ApplicationFilterHelper.Normalize(
            query.ApplicationId,
            query.ApplicationIds
        );
        if (filterIds is { Count: > 0 })
        {
            q = q.Where(i => i.ApplicationId.HasValue && filterIds.Contains(i.ApplicationId.Value));
        }

        if (query.Status.HasValue)
        {
            q = q.Where(i => i.Status == query.Status.Value);
        }

        if (query.Severity.HasValue)
        {
            q = q.Where(i => i.Severity == query.Severity.Value);
        }

        var totalCount = await q.CountAsync(cancellationToken);
        var items = await q.OrderByDescending(i => i.TriggeredAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(i => new AlarmIncidentDto(
                i.Id,
                i.AlarmRuleId,
                i.AlarmRule.Name,
                i.AlarmRule.RuleType,
                i.ApplicationId,
                i.Application != null ? i.Application.Name : null,
                i.HostNodeId,
                i.HostNode != null ? i.HostNode.HostName : null,
                i.DeduplicationKey,
                i.Status,
                i.Severity,
                i.Title,
                i.Summary,
                i.EvidenceJson,
                i.TriggeredAt,
                i.AcknowledgedAt,
                i.AcknowledgedByUserId,
                i.ResolvedAt,
                i.IsAutoResolved,
                i.ResolutionNote
            ))
            .ToListAsync(cancellationToken);

        return new PagedResultDto<AlarmIncidentDto>(items, totalCount, page, pageSize);
    }

    public async Task<AlarmIncidentDto?> GetIncidentByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return await dbContext
            .AlarmIncidents.AsNoTracking()
            .Where(i => i.Id == id)
            .Select(i => new AlarmIncidentDto(
                i.Id,
                i.AlarmRuleId,
                i.AlarmRule.Name,
                i.AlarmRule.RuleType,
                i.ApplicationId,
                i.Application != null ? i.Application.Name : null,
                i.HostNodeId,
                i.HostNode != null ? i.HostNode.HostName : null,
                i.DeduplicationKey,
                i.Status,
                i.Severity,
                i.Title,
                i.Summary,
                i.EvidenceJson,
                i.TriggeredAt,
                i.AcknowledgedAt,
                i.AcknowledgedByUserId,
                i.ResolvedAt,
                i.IsAutoResolved,
                i.ResolutionNote
            ))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<AlarmIncidentDto> AcknowledgeIncidentAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var entity =
            await dbContext.AlarmIncidents.FirstOrDefaultAsync(i => i.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Alarm incident '{id}' was not found.");

        if (entity.Status == AlarmIncidentStatus.Triggered)
        {
            entity.Status = AlarmIncidentStatus.Acknowledged;
            entity.AcknowledgedAt ??= DateTimeOffset.UtcNow;
            entity.AcknowledgedByUserId = TryResolveCurrentUserId();
            await dbContext.SaveChangesAsync(cancellationToken);

            try
            {
                await _broadcaster.PublishDashboardRefreshSignalAsync(
                    new LiveDashboardRefreshSignalDto(
                        entity.ApplicationId,
                        DateTimeOffset.UtcNow,
                        AffectsBadgeCounts: true
                    ),
                    cancellationToken
                );
            }
            catch
            {
                // Live dashboard signal failures must never block incident updates
            }
        }

        return (await GetIncidentByIdAsync(id, cancellationToken))!;
    }

    public async Task<AlarmIncidentDto> ResolveIncidentAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var entity =
            await dbContext.AlarmIncidents.FirstOrDefaultAsync(i => i.Id == id, cancellationToken)
            ?? throw new NotFoundException($"Alarm incident '{id}' was not found.");

        entity.Status = AlarmIncidentStatus.Resolved;
        entity.ResolvedAt ??= DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        try
        {
            await _broadcaster.PublishDashboardRefreshSignalAsync(
                new LiveDashboardRefreshSignalDto(
                    entity.ApplicationId,
                    DateTimeOffset.UtcNow,
                    AffectsBadgeCounts: true
                ),
                cancellationToken
            );
        }
        catch
        {
            // Live dashboard signal failures must never block incident updates
        }

        return (await GetIncidentByIdAsync(id, cancellationToken))!;
    }

    public async Task<AlarmEvaluationSummaryDto> EvaluateRulesAsync(
        CancellationToken cancellationToken = default
    )
    {
        using var _ = LenserSuppressionScope.Begin();

        var now = DateTimeOffset.UtcNow;
        var rules = await dbContext
            .AlarmRules.AsNoTracking()
            .Where(r => r.IsEnabled)
            .ToListAsync(cancellationToken);

        if (rules.Count == 0)
        {
            return new AlarmEvaluationSummaryDto(0, 0, 0, now);
        }

        var apps = await dbContext
            .Applications.AsNoTracking()
            .ToDictionaryAsync(a => a.Id, a => a, cancellationToken);
        var hosts = await dbContext
            .HostNodes.AsNoTracking()
            .ToDictionaryAsync(h => h.Id, h => h, cancellationToken);

        var maxWindow = rules.Max(r => r.WindowMinutes);
        var earliestSince = now.AddMinutes(-Math.Clamp(maxWindow, 1, 1440));

        var recentRequests = await dbContext
            .InboundRequestEvents.AsNoTracking()
            .Where(r => r.Timestamp >= earliestSince)
            .Select(r => new
            {
                r.ApplicationId,
                r.TraceId,
                r.Path,
                r.RouteTemplate,
                r.StatusCode,
                r.DurationMs,
                r.ClientIp,
                r.ThreatTags,
                r.Timestamp,
            })
            .ToListAsync(cancellationToken);

        var recentSamples = await dbContext
            .MetricSamples.AsNoTracking()
            .Where(m => m.Timestamp >= earliestSince)
            .OrderByDescending(m => m.Timestamp)
            .ToListAsync(cancellationToken);

        var recentIssues = await dbContext
            .ExceptionIssues.AsNoTracking()
            .Where(i =>
                i.Status == ExceptionIssueStatus.Open
                && (
                    i.FirstSeenAt >= earliestSince
                    || (i.IsRegressed && i.LastSeenAt >= earliestSince)
                )
            )
            .ToListAsync(cancellationToken);

        var syntheticMonitors = await dbContext
            .SyntheticMonitors.AsNoTracking()
            .Where(m => m.IsEnabled)
            .ToListAsync(cancellationToken);

        var pendingIncidents = new List<(AlarmIncident Incident, string AppOrHostLabel)>();

        foreach (var rule in rules)
        {
            var since = now.AddMinutes(-rule.WindowMinutes);
            switch (rule.RuleType)
            {
                case AlarmRuleType.ExploitProbeBurst:
                {
                    var groups = recentRequests
                        .Where(r =>
                            r.Timestamp >= since
                            && (
                                !rule.ApplicationId.HasValue
                                || r.ApplicationId == rule.ApplicationId.Value
                            )
                            && AlarmPathMatcher.MatchesRuleFilters(
                                rule.TargetPathPattern,
                                rule.ExcludedPathPatterns,
                                r.RouteTemplate,
                                r.Path
                            )
                            && (r.ThreatTags & ~ThreatTagFlags.AuthFailure) != 0
                        )
                        .GroupBy(r =>
                            (
                                r.ApplicationId,
                                Ip: string.IsNullOrWhiteSpace(r.ClientIp) ? "unknown" : r.ClientIp!
                            )
                        );

                    foreach (var g in groups)
                    {
                        var count = g.Count();
                        if (count < rule.ThresholdValue)
                        {
                            continue;
                        }

                        var appName =
                            apps.GetValueOrDefault(g.Key.ApplicationId)?.Name ?? "Application";
                        var sample = g.OrderByDescending(x => x.Timestamp).First();
                        var dedupKey = $"probe:{g.Key.ApplicationId}:{g.Key.Ip}";
                        var evidence = JsonSerializer.Serialize(
                            new
                            {
                                clientIp = g.Key.Ip,
                                count,
                                sampleTraceId = sample.TraceId,
                                samplePath = sample.Path,
                            }
                        );
                        pendingIncidents.Add(
                            (
                                new AlarmIncident
                                {
                                    Id = Guid.NewGuid(),
                                    AlarmRuleId = rule.Id,
                                    ApplicationId = g.Key.ApplicationId,
                                    DeduplicationKey = dedupKey,
                                    Status = AlarmIncidentStatus.Triggered,
                                    Severity = rule.Severity,
                                    Title = $"Exploit probes from {g.Key.Ip} on {appName}",
                                    Summary =
                                        $"{count} exploit/scanner probes observed within {rule.WindowMinutes}m (threshold {rule.ThresholdValue:0.##}). Latest path: {sample.Path}",
                                    EvidenceJson = evidence,
                                    TriggeredAt = now,
                                },
                                appName
                            )
                        );
                    }
                    break;
                }

                case AlarmRuleType.AuthBruteForce:
                {
                    var groups = recentRequests
                        .Where(r =>
                            r.Timestamp >= since
                            && (
                                !rule.ApplicationId.HasValue
                                || r.ApplicationId == rule.ApplicationId.Value
                            )
                            && AlarmPathMatcher.MatchesRuleFilters(
                                rule.TargetPathPattern,
                                rule.ExcludedPathPatterns,
                                r.RouteTemplate,
                                r.Path
                            )
                            && (
                                (r.ThreatTags & ThreatTagFlags.AuthFailure) != 0
                                || r.StatusCode is 401 or 403
                            )
                        )
                        .GroupBy(r =>
                            (
                                r.ApplicationId,
                                Ip: string.IsNullOrWhiteSpace(r.ClientIp) ? "unknown" : r.ClientIp!
                            )
                        );

                    foreach (var g in groups)
                    {
                        var count = g.Count();
                        if (count < rule.ThresholdValue)
                        {
                            continue;
                        }

                        var appName =
                            apps.GetValueOrDefault(g.Key.ApplicationId)?.Name ?? "Application";
                        var sample = g.OrderByDescending(x => x.Timestamp).First();
                        var dedupKey = $"auth:{g.Key.ApplicationId}:{g.Key.Ip}";
                        var evidence = JsonSerializer.Serialize(
                            new
                            {
                                clientIp = g.Key.Ip,
                                count,
                                sampleTraceId = sample.TraceId,
                                samplePath = sample.Path,
                            }
                        );
                        pendingIncidents.Add(
                            (
                                new AlarmIncident
                                {
                                    Id = Guid.NewGuid(),
                                    AlarmRuleId = rule.Id,
                                    ApplicationId = g.Key.ApplicationId,
                                    DeduplicationKey = dedupKey,
                                    Status = AlarmIncidentStatus.Triggered,
                                    Severity = rule.Severity,
                                    Title = $"Auth brute-force burst from {g.Key.Ip}",
                                    Summary =
                                        $"{count} 401/403 authentication failures from {g.Key.Ip} on {appName} within {rule.WindowMinutes}m.",
                                    EvidenceJson = evidence,
                                    TriggeredAt = now,
                                },
                                appName
                            )
                        );
                    }
                    break;
                }

                case AlarmRuleType.Http5xxSpike:
                {
                    var groups = recentRequests
                        .Where(r =>
                            r.Timestamp >= since
                            && (
                                !rule.ApplicationId.HasValue
                                || r.ApplicationId == rule.ApplicationId.Value
                            )
                            && AlarmPathMatcher.MatchesRuleFilters(
                                rule.TargetPathPattern,
                                rule.ExcludedPathPatterns,
                                r.RouteTemplate,
                                r.Path
                            )
                            && r.StatusCode >= 500
                        )
                        .GroupBy(r => r.ApplicationId);

                    foreach (var g in groups)
                    {
                        var count = g.Count();
                        if (count < rule.ThresholdValue)
                        {
                            continue;
                        }

                        var appName = apps.GetValueOrDefault(g.Key)?.Name ?? "Application";
                        var sample = g.OrderByDescending(x => x.Timestamp).First();
                        var dedupKey = $"5xx:{g.Key}";
                        var evidence = JsonSerializer.Serialize(
                            new
                            {
                                errorCount = count,
                                sampleTraceId = sample.TraceId,
                                samplePath = sample.Path,
                            }
                        );
                        pendingIncidents.Add(
                            (
                                new AlarmIncident
                                {
                                    Id = Guid.NewGuid(),
                                    AlarmRuleId = rule.Id,
                                    ApplicationId = g.Key,
                                    DeduplicationKey = dedupKey,
                                    Status = AlarmIncidentStatus.Triggered,
                                    Severity = rule.Severity,
                                    Title = $"HTTP 5xx spike in {appName}",
                                    Summary =
                                        $"{count} HTTP 5xx responses recorded within {rule.WindowMinutes}m (threshold {rule.ThresholdValue:0.##}).",
                                    EvidenceJson = evidence,
                                    TriggeredAt = now,
                                },
                                appName
                            )
                        );
                    }
                    break;
                }

                case AlarmRuleType.NewOrRegressedException:
                {
                    var matchingIssues = recentIssues.Where(i =>
                        (
                            !rule.ApplicationId.HasValue
                            || i.ApplicationId == rule.ApplicationId.Value
                        ) && (i.FirstSeenAt >= since || (i.IsRegressed && i.LastSeenAt >= since))
                    );

                    foreach (var issue in matchingIssues)
                    {
                        var appName =
                            apps.GetValueOrDefault(issue.ApplicationId)?.Name ?? "Application";
                        var label = issue.IsRegressed ? "Regressed exception" : "New exception";
                        pendingIncidents.Add(
                            (
                                new AlarmIncident
                                {
                                    Id = Guid.NewGuid(),
                                    AlarmRuleId = rule.Id,
                                    ApplicationId = issue.ApplicationId,
                                    DeduplicationKey = $"issue:{issue.Id}",
                                    Status = AlarmIncidentStatus.Triggered,
                                    Severity = rule.Severity,
                                    Title = $"{label}: {Truncate(issue.Title, 180)}",
                                    Summary =
                                        $"{label} detected in {appName} ({issue.OccurrenceCount} occurrence(s), regressionCount={issue.RegressionCount}).",
                                    EvidenceJson = JsonSerializer.Serialize(
                                        new
                                        {
                                            issueId = issue.Id,
                                            issue.IsRegressed,
                                            issue.OccurrenceCount,
                                        }
                                    ),
                                    TriggeredAt = now,
                                },
                                appName
                            )
                        );
                    }
                    break;
                }

                case AlarmRuleType.HighP95Latency:
                {
                    var minSamples = Math.Max(1, rule.MinSampleCount);
                    var percentile = rule.UseMedianLatency ? 0.50 : 0.95;
                    var metricLabel = rule.UseMedianLatency ? "Median (P50)" : "P95";
                    var titleMetric = rule.UseMedianLatency ? "median (P50)" : "P95";
                    var groups = recentRequests
                        .Where(r =>
                            r.Timestamp >= since
                            && (
                                !rule.ApplicationId.HasValue
                                || r.ApplicationId == rule.ApplicationId.Value
                            )
                            && AlarmPathMatcher.MatchesRuleFilters(
                                rule.TargetPathPattern,
                                rule.ExcludedPathPatterns,
                                r.RouteTemplate,
                                r.Path
                            )
                        )
                        .GroupBy(r => (r.ApplicationId, Endpoint: r.RouteTemplate ?? r.Path));

                    foreach (var g in groups)
                    {
                        var durations = g.Select(x => x.DurationMs).OrderBy(d => d).ToList();
                        if (durations.Count < minSamples)
                        {
                            continue;
                        }

                        var latency = ApplicationService.ComputePercentile(durations, percentile);
                        if (latency < rule.ThresholdValue)
                        {
                            continue;
                        }

                        var appName =
                            apps.GetValueOrDefault(g.Key.ApplicationId)?.Name ?? "Application";
                        var sample = g.OrderByDescending(x => x.DurationMs).First();
                        pendingIncidents.Add(
                            (
                                new AlarmIncident
                                {
                                    Id = Guid.NewGuid(),
                                    AlarmRuleId = rule.Id,
                                    ApplicationId = g.Key.ApplicationId,
                                    DeduplicationKey =
                                        $"p95:{g.Key.ApplicationId}:{g.Key.Endpoint}",
                                    Status = AlarmIncidentStatus.Triggered,
                                    Severity = rule.Severity,
                                    Title = $"High {titleMetric} latency on {g.Key.Endpoint}",
                                    Summary =
                                        $"{metricLabel} latency reached {latency:0.#} ms (threshold {rule.ThresholdValue:0.#} ms) across {durations.Count} request(s) in {appName}.",
                                    EvidenceJson = JsonSerializer.Serialize(
                                        new
                                        {
                                            endpoint = g.Key.Endpoint,
                                            p95DurationMs = latency,
                                            metric = rule.UseMedianLatency ? "P50" : "P95",
                                            sampleCount = durations.Count,
                                            sampleTraceId = sample.TraceId,
                                        }
                                    ),
                                    TriggeredAt = now,
                                },
                                appName
                            )
                        );
                    }
                    break;
                }

                case AlarmRuleType.ResourceSaturation:
                {
                    var onlineCutoff = now.AddMinutes(-2);
                    var hostSamples = recentSamples
                        .Where(m =>
                            m.Timestamp >= since
                            && m.HostNodeId.HasValue
                            && (!rule.HostNodeId.HasValue || m.HostNodeId == rule.HostNodeId.Value)
                            && (
                                !rule.ApplicationId.HasValue
                                || m.ApplicationId == rule.ApplicationId.Value
                            )
                        )
                        .GroupBy(m =>
                            ResolveHostGroupKey(
                                hosts.GetValueOrDefault(m.HostNodeId!.Value),
                                m.HostNodeId!.Value
                            )
                        );

                    foreach (var g in hostSamples)
                    {
                        var sampleList = g.OrderByDescending(x => x.Timestamp).ToList();
                        var groupHosts = hosts
                            .Values.Where(h =>
                                ResolveHostGroupKey(h, h.Id) == g.Key
                                && (!rule.HostNodeId.HasValue || h.Id == rule.HostNodeId.Value)
                                && (
                                    !rule.ApplicationId.HasValue
                                    || h.ApplicationId == rule.ApplicationId.Value
                                )
                            )
                            .ToList();
                        var primaryHost = SelectPrimaryHost(groupHosts, onlineCutoff);
                        var effectiveHostName = primaryHost is not null
                            ? HostGroupingHelper.ResolveEffectiveHostName(
                                primaryHost.HostName,
                                primaryHost.PhysicalHostName
                            )
                            : "Host";

                        var avgCpu = Math.Round(sampleList.Average(s => s.CpuPercent), 1);
                        var unboundedRamSamples = sampleList
                            .Where(s => !s.ContainerMemoryLimitMb.HasValue)
                            .ToList();
                        var avgRam =
                            unboundedRamSamples.Count > 0
                                ? Math.Round(unboundedRamSamples.Average(s => s.RamPercent), 1)
                            : groupHosts.Count <= 1
                                ? Math.Round(sampleList.Average(s => s.RamPercent), 1)
                            : 0;
                        var diskVals = sampleList
                            .Where(s => s.DiskUsedPercent.HasValue)
                            .Select(s => s.DiskUsedPercent!.Value)
                            .ToList();
                        var avgDisk = diskVals.Count > 0 ? Math.Round(diskVals.Average(), 1) : 0;

                        var gpuUtils = new List<double>();
                        var gpuVrams = new List<double>();
                        foreach (var s in sampleList)
                        {
                            var gpus = HostService.ParseGpus(s.GpuMetricsJson);
                            if (gpus.Count > 0)
                            {
                                gpuUtils.Add(gpus.Max(x => x.UtilizationPercent));
                                gpuVrams.Add(gpus.Max(x => x.VramPercent));
                            }
                        }

                        var hasGpu = gpuUtils.Count > 0;
                        var avgGpuUtil = hasGpu ? Math.Round(gpuUtils.Average(), 1) : 0;
                        var avgGpuVram = hasGpu ? Math.Round(gpuVrams.Average(), 1) : 0;

                        var candidates = new (string Resource, double Value)[]
                        {
                            ("CPU", avgCpu),
                            ("RAM", avgRam),
                            ("Disk", avgDisk),
                            ("GPU Compute", avgGpuUtil),
                            ("GPU VRAM", avgGpuVram),
                        };
                        var top = candidates.OrderByDescending(c => c.Value).First();
                        var peak = top.Value;

                        if (peak >= rule.ThresholdValue)
                        {
                            var hostNodeId = primaryHost?.Id ?? sampleList[0].HostNodeId;
                            var distinctAppIds = groupHosts
                                .Where(h => h.ApplicationId.HasValue)
                                .Select(h => h.ApplicationId!.Value)
                                .Distinct()
                                .ToList();
                            if (distinctAppIds.Count == 0)
                            {
                                distinctAppIds = sampleList
                                    .Where(s => s.ApplicationId.HasValue)
                                    .Select(s => s.ApplicationId!.Value)
                                    .Distinct()
                                    .ToList();
                            }

                            var incidentAppId =
                                rule.ApplicationId
                                ?? (distinctAppIds.Count == 1 ? distinctAppIds[0] : (Guid?)null);
                            var containerClause =
                                groupHosts.Count > 1
                                    ? $" across {groupHosts.Count} containers"
                                    : string.Empty;
                            var gpuClause = hasGpu
                                ? $", GPU {avgGpuUtil:0.#}%, VRAM {avgGpuVram:0.#}%"
                                : string.Empty;

                            pendingIncidents.Add(
                                (
                                    new AlarmIncident
                                    {
                                        Id = Guid.NewGuid(),
                                        AlarmRuleId = rule.Id,
                                        ApplicationId = incidentAppId,
                                        HostNodeId = hostNodeId,
                                        DeduplicationKey = $"sat:machine:{g.Key}",
                                        Status = AlarmIncidentStatus.Triggered,
                                        Severity = rule.Severity,
                                        Title =
                                            $"Resource saturation on {effectiveHostName} ({top.Resource} {peak:0.#}%)",
                                        Summary =
                                            $"Sustained {top.Resource} at {peak:0.#}% over {rule.WindowMinutes}m{containerClause} (CPU {avgCpu:0.#}%, RAM {avgRam:0.#}%, Disk {avgDisk:0.#}%{gpuClause}; threshold {rule.ThresholdValue:0.#}%).",
                                        EvidenceJson = JsonSerializer.Serialize(
                                            new
                                            {
                                                hostId = hostNodeId,
                                                physicalHostName = effectiveHostName,
                                                instanceCount = Math.Max(1, groupHosts.Count),
                                                saturatedResource = top.Resource,
                                                peak,
                                                avgCpuPercent = avgCpu,
                                                avgRamPercent = avgRam,
                                                avgDiskUsedPercent = avgDisk,
                                                avgGpuUtilPercent = avgGpuUtil,
                                                avgGpuVramPercent = avgGpuVram,
                                            }
                                        ),
                                        TriggeredAt = now,
                                    },
                                    effectiveHostName
                                )
                            );
                        }

                        if (groupHosts.Count > 1)
                        {
                            foreach (
                                var cgroupGroup in sampleList
                                    .Where(s =>
                                        s.ContainerMemoryLimitMb.HasValue && s.HostNodeId.HasValue
                                    )
                                    .GroupBy(s => s.HostNodeId!.Value)
                            )
                            {
                                var cgroupList = cgroupGroup.ToList();
                                var avgCgroupRam = Math.Round(
                                    cgroupList.Average(s => s.RamPercent),
                                    1
                                );
                                if (avgCgroupRam < rule.ThresholdValue)
                                {
                                    continue;
                                }

                                var node = hosts.GetValueOrDefault(cgroupGroup.Key);
                                var nodeAppId = node?.ApplicationId ?? cgroupList[0].ApplicationId;
                                var appLabel =
                                    (
                                        nodeAppId.HasValue
                                            ? apps.GetValueOrDefault(nodeAppId.Value)?.Name
                                            : null
                                    )
                                    ?? node?.InstanceId
                                    ?? "Container";
                                pendingIncidents.Add(
                                    (
                                        new AlarmIncident
                                        {
                                            Id = Guid.NewGuid(),
                                            AlarmRuleId = rule.Id,
                                            ApplicationId = nodeAppId,
                                            HostNodeId = cgroupGroup.Key,
                                            DeduplicationKey = $"sat:cgroup:{cgroupGroup.Key}",
                                            Status = AlarmIncidentStatus.Triggered,
                                            Severity = rule.Severity,
                                            Title =
                                                $"Container RAM saturation on {effectiveHostName} ({appLabel} {avgCgroupRam:0.#}%)",
                                            Summary =
                                                $"Container {appLabel} averaged {avgCgroupRam:0.#}% of its cgroup memory limit over {rule.WindowMinutes}m (threshold {rule.ThresholdValue:0.#}%).",
                                            EvidenceJson = JsonSerializer.Serialize(
                                                new
                                                {
                                                    hostId = cgroupGroup.Key,
                                                    physicalHostName = effectiveHostName,
                                                    saturatedResource = "Container RAM",
                                                    peak = avgCgroupRam,
                                                    avgRamPercent = avgCgroupRam,
                                                }
                                            ),
                                            TriggeredAt = now,
                                        },
                                        $"{effectiveHostName} ({appLabel})"
                                    )
                                );
                            }
                        }
                    }
                    break;
                }

                case AlarmRuleType.GpuThermalThreshold:
                {
                    var onlineCutoff = now.AddMinutes(-2);
                    var hostSamples = recentSamples
                        .Where(m =>
                            m.Timestamp >= since
                            && m.HostNodeId.HasValue
                            && (!rule.HostNodeId.HasValue || m.HostNodeId == rule.HostNodeId.Value)
                            && (
                                !rule.ApplicationId.HasValue
                                || m.ApplicationId == rule.ApplicationId.Value
                            )
                        )
                        .GroupBy(m =>
                            ResolveHostGroupKey(
                                hosts.GetValueOrDefault(m.HostNodeId!.Value),
                                m.HostNodeId!.Value
                            )
                        );

                    foreach (var g in hostSamples)
                    {
                        var sampleList = g.OrderByDescending(x => x.Timestamp).ToList();
                        var temps = new List<double>();
                        GpuDeviceDto? hottestGpu = null;

                        foreach (var s in sampleList)
                        {
                            var gpus = HostService.ParseGpus(s.GpuMetricsJson);
                            var withTemp = gpus.Where(x => x.TemperatureC.HasValue).ToList();
                            if (withTemp.Count > 0)
                            {
                                var sampleMaxGpu = withTemp
                                    .OrderByDescending(x => x.TemperatureC!.Value)
                                    .First();
                                temps.Add(sampleMaxGpu.TemperatureC!.Value);
                                hottestGpu ??= sampleMaxGpu;
                            }
                        }

                        if (temps.Count == 0 || hottestGpu is null)
                        {
                            continue;
                        }

                        var avgTemp = Math.Round(temps.Average(), 1);
                        if (avgTemp < rule.ThresholdValue)
                        {
                            continue;
                        }

                        var groupHosts = hosts
                            .Values.Where(h =>
                                ResolveHostGroupKey(h, h.Id) == g.Key
                                && (!rule.HostNodeId.HasValue || h.Id == rule.HostNodeId.Value)
                                && (
                                    !rule.ApplicationId.HasValue
                                    || h.ApplicationId == rule.ApplicationId.Value
                                )
                            )
                            .ToList();
                        var primaryHost = SelectPrimaryHost(groupHosts, onlineCutoff);
                        var effectiveHostName = primaryHost is not null
                            ? HostGroupingHelper.ResolveEffectiveHostName(
                                primaryHost.HostName,
                                primaryHost.PhysicalHostName
                            )
                            : "Host";
                        var hostNodeId = primaryHost?.Id ?? sampleList[0].HostNodeId;
                        var distinctAppIds = groupHosts
                            .Where(h => h.ApplicationId.HasValue)
                            .Select(h => h.ApplicationId!.Value)
                            .Distinct()
                            .ToList();
                        if (distinctAppIds.Count == 0)
                        {
                            distinctAppIds = sampleList
                                .Where(s => s.ApplicationId.HasValue)
                                .Select(s => s.ApplicationId!.Value)
                                .Distinct()
                                .ToList();
                        }

                        var incidentAppId =
                            rule.ApplicationId
                            ?? (distinctAppIds.Count == 1 ? distinctAppIds[0] : (Guid?)null);

                        pendingIncidents.Add(
                            (
                                new AlarmIncident
                                {
                                    Id = Guid.NewGuid(),
                                    AlarmRuleId = rule.Id,
                                    ApplicationId = incidentAppId,
                                    HostNodeId = hostNodeId,
                                    DeduplicationKey = $"gputemp:machine:{g.Key}",
                                    Status = AlarmIncidentStatus.Triggered,
                                    Severity = rule.Severity,
                                    Title =
                                        $"GPU thermal threshold on {effectiveHostName} ({avgTemp:0.#} °C)",
                                    Summary =
                                        $"{hottestGpu.Name} averaged {avgTemp:0.#} °C over {rule.WindowMinutes}m (threshold {rule.ThresholdValue:0.#} °C).",
                                    EvidenceJson = JsonSerializer.Serialize(
                                        new
                                        {
                                            hostId = hostNodeId,
                                            physicalHostName = effectiveHostName,
                                            gpuIndex = hottestGpu.Index,
                                            gpuName = hottestGpu.Name,
                                            temperatureC = avgTemp,
                                            powerDrawWatts = hottestGpu.PowerDrawWatts,
                                        }
                                    ),
                                    TriggeredAt = now,
                                },
                                effectiveHostName
                            )
                        );
                    }
                    break;
                }

                case AlarmRuleType.HeartbeatMissing:
                {
                    var offlineCutoff = now.AddMinutes(-Math.Max(1, rule.ThresholdValue));
                    var onlineCutoff = now.AddMinutes(-2);
                    var hostGroups = hosts
                        .Values.Where(host =>
                            host.LastHeartbeatAt.HasValue
                            && (!rule.HostNodeId.HasValue || host.Id == rule.HostNodeId.Value)
                            && (
                                !rule.ApplicationId.HasValue
                                || host.ApplicationId == rule.ApplicationId.Value
                            )
                        )
                        .GroupBy(host =>
                            HostGroupingHelper.NormalizeGroupKey(
                                host.HostName,
                                host.PhysicalHostName
                            )
                        );

                    foreach (var g in hostGroups)
                    {
                        var groupList = g.ToList();
                        var offlineNodes = groupList
                            .Where(h => h.LastHeartbeatAt!.Value < offlineCutoff)
                            .ToList();
                        if (offlineNodes.Count == 0)
                        {
                            continue;
                        }

                        if (groupList.Count == 1)
                        {
                            var host = offlineNodes[0];
                            var effectiveHostName = HostGroupingHelper.ResolveEffectiveHostName(
                                host.HostName,
                                host.PhysicalHostName
                            );
                            pendingIncidents.Add(
                                (
                                    new AlarmIncident
                                    {
                                        Id = Guid.NewGuid(),
                                        AlarmRuleId = rule.Id,
                                        ApplicationId = host.ApplicationId,
                                        HostNodeId = host.Id,
                                        DeduplicationKey = $"hb:host:{host.Id}",
                                        Status = AlarmIncidentStatus.Triggered,
                                        Severity = rule.Severity,
                                        Title = $"Host heartbeat missing: {effectiveHostName}",
                                        Summary =
                                            $"No heartbeat received from {effectiveHostName} since {host.LastHeartbeatAt!.Value.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC.",
                                        EvidenceJson = JsonSerializer.Serialize(
                                            new
                                            {
                                                hostId = host.Id,
                                                hostName = effectiveHostName,
                                                host.LastHeartbeatAt,
                                            }
                                        ),
                                        TriggeredAt = now,
                                    },
                                    effectiveHostName
                                )
                            );
                        }
                        else if (offlineNodes.Count == groupList.Count)
                        {
                            var primaryHost =
                                SelectPrimaryHost(groupList, onlineCutoff) ?? offlineNodes[0];
                            var effectiveHostName = HostGroupingHelper.ResolveEffectiveHostName(
                                primaryHost.HostName,
                                primaryHost.PhysicalHostName
                            );
                            var latestLastSeen = offlineNodes.Max(h => h.LastHeartbeatAt!.Value);
                            var distinctAppIds = groupList
                                .Where(h => h.ApplicationId.HasValue)
                                .Select(h => h.ApplicationId!.Value)
                                .Distinct()
                                .ToList();
                            var incidentAppId =
                                rule.ApplicationId
                                ?? (distinctAppIds.Count == 1 ? distinctAppIds[0] : (Guid?)null);

                            pendingIncidents.Add(
                                (
                                    new AlarmIncident
                                    {
                                        Id = Guid.NewGuid(),
                                        AlarmRuleId = rule.Id,
                                        ApplicationId = incidentAppId,
                                        HostNodeId = primaryHost.Id,
                                        DeduplicationKey = $"hb:machine:{g.Key}",
                                        Status = AlarmIncidentStatus.Triggered,
                                        Severity = rule.Severity,
                                        Title = $"Host heartbeat missing: {effectiveHostName}",
                                        Summary =
                                            $"No heartbeat received from any of the {groupList.Count} containers/agents on {effectiveHostName} since {latestLastSeen.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC.",
                                        EvidenceJson = JsonSerializer.Serialize(
                                            new
                                            {
                                                hostId = primaryHost.Id,
                                                physicalHostName = effectiveHostName,
                                                instanceCount = groupList.Count,
                                                lastHeartbeatAt = latestLastSeen,
                                            }
                                        ),
                                        TriggeredAt = now,
                                    },
                                    effectiveHostName
                                )
                            );
                        }
                        else
                        {
                            foreach (var host in offlineNodes)
                            {
                                var effectiveHostName = HostGroupingHelper.ResolveEffectiveHostName(
                                    host.HostName,
                                    host.PhysicalHostName
                                );
                                var appNameOrInstance =
                                    (
                                        host.ApplicationId.HasValue
                                            ? apps.GetValueOrDefault(host.ApplicationId.Value)?.Name
                                            : null
                                    ) ?? host.InstanceId;
                                pendingIncidents.Add(
                                    (
                                        new AlarmIncident
                                        {
                                            Id = Guid.NewGuid(),
                                            AlarmRuleId = rule.Id,
                                            ApplicationId = host.ApplicationId,
                                            HostNodeId = host.Id,
                                            DeduplicationKey = $"hb:host:{host.Id}",
                                            Status = AlarmIncidentStatus.Triggered,
                                            Severity = rule.Severity,
                                            Title =
                                                $"Container heartbeat missing: {appNameOrInstance} on {effectiveHostName}",
                                            Summary =
                                                $"No heartbeat received from {appNameOrInstance} ({host.InstanceId}) on {effectiveHostName} since {host.LastHeartbeatAt!.Value.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC.",
                                            EvidenceJson = JsonSerializer.Serialize(
                                                new
                                                {
                                                    hostId = host.Id,
                                                    hostName = effectiveHostName,
                                                    instanceId = host.InstanceId,
                                                    host.LastHeartbeatAt,
                                                }
                                            ),
                                            TriggeredAt = now,
                                        },
                                        $"{effectiveHostName} ({appNameOrInstance})"
                                    )
                                );
                            }
                        }
                    }
                    break;
                }

                case AlarmRuleType.SyntheticMonitorDown:
                {
                    foreach (var mon in syntheticMonitors)
                    {
                        if (
                            rule.ApplicationId.HasValue
                            && mon.ApplicationId != rule.ApplicationId.Value
                        )
                        {
                            continue;
                        }

                        if (
                            mon.LastStatus == SyntheticCheckStatus.Down
                            && mon.ConsecutiveFailures >= rule.ThresholdValue
                        )
                        {
                            pendingIncidents.Add(
                                (
                                    new AlarmIncident
                                    {
                                        Id = Guid.NewGuid(),
                                        AlarmRuleId = rule.Id,
                                        ApplicationId = mon.ApplicationId,
                                        DeduplicationKey = $"synth:down:{mon.Id}",
                                        Status = AlarmIncidentStatus.Triggered,
                                        Severity = rule.Severity,
                                        Title = $"Synthetic monitor down: {mon.Name}",
                                        Summary =
                                            $"{mon.TargetUrlOrHost} failed {mon.ConsecutiveFailures} consecutive check(s): {mon.LastError ?? "Unavailable"}.",
                                        EvidenceJson = JsonSerializer.Serialize(
                                            new
                                            {
                                                monitorId = mon.Id,
                                                monitorName = mon.Name,
                                                target = mon.TargetUrlOrHost,
                                                lastStatusCode = mon.LastStatusCode,
                                                lastError = mon.LastError,
                                            }
                                        ),
                                        TriggeredAt = now,
                                    },
                                    mon.Name
                                )
                            );
                        }
                    }
                    break;
                }

                case AlarmRuleType.SslCertificateExpiring:
                {
                    foreach (var mon in syntheticMonitors)
                    {
                        if (
                            (
                                rule.ApplicationId.HasValue
                                && mon.ApplicationId != rule.ApplicationId.Value
                            ) || !mon.SslExpiresAt.HasValue
                        )
                        {
                            continue;
                        }

                        var daysLeft = Math.Round(
                            (mon.SslExpiresAt.Value - now).TotalDays,
                            MidpointRounding.AwayFromZero
                        );
                        var thresholdDays = mon.SslWarningDays ?? rule.ThresholdValue;
                        if (daysLeft <= thresholdDays)
                        {
                            pendingIncidents.Add(
                                (
                                    new AlarmIncident
                                    {
                                        Id = Guid.NewGuid(),
                                        AlarmRuleId = rule.Id,
                                        ApplicationId = mon.ApplicationId,
                                        DeduplicationKey = $"synth:ssl:{mon.Id}",
                                        Status = AlarmIncidentStatus.Triggered,
                                        Severity = rule.Severity,
                                        Title = $"TLS certificate expiring: {mon.Name}",
                                        Summary =
                                            $"Certificate for {mon.TargetUrlOrHost} expires in {Math.Max(0, daysLeft):0} day(s) ({mon.SslExpiresAt.Value:yyyy-MM-dd}).",
                                        EvidenceJson = JsonSerializer.Serialize(
                                            new
                                            {
                                                monitorId = mon.Id,
                                                monitorName = mon.Name,
                                                target = mon.TargetUrlOrHost,
                                                sslExpiresAt = mon.SslExpiresAt,
                                                daysRemaining = daysLeft,
                                            }
                                        ),
                                        TriggeredAt = now,
                                    },
                                    mon.Name
                                )
                            );
                        }
                    }
                    break;
                }
            }
        }

        var activeFiringKeys = pendingIncidents
            .Select(p => (p.Incident.AlarmRuleId, p.Incident.DeduplicationKey))
            .ToHashSet();

        var autoResolvedCount = await AutoResolveRecoveredIncidentsAsync(
            activeFiringKeys,
            hosts,
            now,
            cancellationToken
        );

        var persisted = await PersistNewIncidentsAsync(
            pendingIncidents,
            rules,
            now,
            cancellationToken,
            hosts
        );

        return persisted with
        {
            IncidentsAutoResolved = autoResolvedCount,
        };
    }

    public async Task<BulkIncidentActionResultDto> BulkAcknowledgeIncidentsAsync(
        BulkIncidentActionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var query = dbContext.AlarmIncidents.Where(i => i.Status == AlarmIncidentStatus.Triggered);
        if (request.IncidentIds is { Count: > 0 })
        {
            var ids = request.IncidentIds.Distinct().ToList();
            query = query.Where(i => ids.Contains(i.Id));
        }
        else if (request.ApplicationIds is { Length: > 0 })
        {
            var appIds = request.ApplicationIds.ToList();
            query = query.Where(i =>
                i.ApplicationId.HasValue && appIds.Contains(i.ApplicationId.Value)
            );
        }

        var items = await query.ToListAsync(cancellationToken);
        if (items.Count == 0)
        {
            return new BulkIncidentActionResultDto(0);
        }

        var now = DateTimeOffset.UtcNow;
        var userId = TryResolveCurrentUserId();
        foreach (var item in items)
        {
            item.Status = AlarmIncidentStatus.Acknowledged;
            item.AcknowledgedAt ??= now;
            item.AcknowledgedByUserId ??= userId;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await PublishBulkRefreshAsync(items, now, cancellationToken);
        return new BulkIncidentActionResultDto(items.Count);
    }

    public async Task<BulkIncidentActionResultDto> BulkResolveIncidentsAsync(
        BulkIncidentActionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var query = dbContext.AlarmIncidents.Where(i => i.Status != AlarmIncidentStatus.Resolved);
        if (request.IncidentIds is { Count: > 0 })
        {
            var ids = request.IncidentIds.Distinct().ToList();
            query = query.Where(i => ids.Contains(i.Id));
        }
        else
        {
            if (request.StatusFilter.HasValue)
            {
                query = query.Where(i => i.Status == request.StatusFilter.Value);
            }
            if (request.ApplicationIds is { Length: > 0 })
            {
                var appIds = request.ApplicationIds.ToList();
                query = query.Where(i =>
                    i.ApplicationId.HasValue && appIds.Contains(i.ApplicationId.Value)
                );
            }
        }

        var items = await query.ToListAsync(cancellationToken);
        if (items.Count == 0)
        {
            return new BulkIncidentActionResultDto(0);
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var item in items)
        {
            item.Status = AlarmIncidentStatus.Resolved;
            item.ResolvedAt ??= now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await PublishBulkRefreshAsync(items, now, cancellationToken);
        return new BulkIncidentActionResultDto(items.Count);
    }

    public async Task<ExcludeIncidentEndpointResultDto> ExcludeIncidentEndpointAsync(
        Guid incidentId,
        CancellationToken cancellationToken = default
    )
    {
        var incident =
            await dbContext
                .AlarmIncidents.Include(i => i.AlarmRule)
                .FirstOrDefaultAsync(i => i.Id == incidentId, cancellationToken)
            ?? throw new NotFoundException($"Alarm incident '{incidentId}' was not found.");

        var endpoint = ExtractEndpointFromIncident(incident);
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            throw new DomainValidationException(
                "This incident is not tied to a specific endpoint path.",
                "No endpoint to exclude"
            );
        }

        incident.AlarmRule.ExcludedPathPatterns = AlarmPathMatcher.AppendExcludedPattern(
            incident.AlarmRule.ExcludedPathPatterns,
            endpoint
        );

        var now = DateTimeOffset.UtcNow;
        var note = $"Excluded endpoint '{endpoint}' from rule '{incident.AlarmRule.Name}'.";

        var toResolve = await dbContext
            .AlarmIncidents.Where(i =>
                i.AlarmRuleId == incident.AlarmRuleId
                && i.DeduplicationKey == incident.DeduplicationKey
                && i.Status != AlarmIncidentStatus.Resolved
            )
            .ToListAsync(cancellationToken);

        if (!toResolve.Any(i => i.Id == incident.Id))
        {
            toResolve.Add(incident);
        }

        foreach (var item in toResolve)
        {
            item.Status = AlarmIncidentStatus.Resolved;
            item.ResolvedAt ??= now;
            item.ResolutionNote = note;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await PublishBulkRefreshAsync(toResolve, now, cancellationToken);

        var updatedIncident = (await GetIncidentByIdAsync(incident.Id, cancellationToken))!;
        var updatedRule = (await GetRuleByIdAsync(incident.AlarmRuleId, cancellationToken))!;
        return new ExcludeIncidentEndpointResultDto(updatedIncident, updatedRule, endpoint);
    }

    private static string? ExtractEndpointFromIncident(AlarmIncident incident)
    {
        if (!string.IsNullOrWhiteSpace(incident.EvidenceJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(incident.EvidenceJson);
                if (
                    doc.RootElement.ValueKind == JsonValueKind.Object
                    && (
                        doc.RootElement.TryGetProperty("endpoint", out var epProp)
                        || doc.RootElement.TryGetProperty("Endpoint", out epProp)
                    )
                    && epProp.ValueKind == JsonValueKind.String
                )
                {
                    var val = epProp.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        return val;
                    }
                }
            }
            catch (JsonException)
            {
                // Fall back to deduplication key or title parsing
            }
        }

        if (incident.DeduplicationKey.StartsWith("p95:", StringComparison.OrdinalIgnoreCase))
        {
            var firstColon = incident.DeduplicationKey.IndexOf(':');
            var secondColon =
                firstColon >= 0 ? incident.DeduplicationKey.IndexOf(':', firstColon + 1) : -1;
            if (secondColon >= 0 && secondColon + 1 < incident.DeduplicationKey.Length)
            {
                var fromKey = incident.DeduplicationKey[(secondColon + 1)..].Trim();
                if (!string.IsNullOrWhiteSpace(fromKey))
                {
                    return fromKey;
                }
            }
        }

        const string p95Prefix = "High P95 latency on ";
        if (incident.Title.StartsWith(p95Prefix, StringComparison.OrdinalIgnoreCase))
        {
            var fromTitle = incident.Title[p95Prefix.Length..].Trim();
            if (!string.IsNullOrWhiteSpace(fromTitle))
            {
                return fromTitle;
            }
        }

        const string medianPrefix = "High median (P50) latency on ";
        if (incident.Title.StartsWith(medianPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var fromTitle = incident.Title[medianPrefix.Length..].Trim();
            if (!string.IsNullOrWhiteSpace(fromTitle))
            {
                return fromTitle;
            }
        }

        return null;
    }

    public async Task<IReadOnlyList<AlarmSilenceWindowDto>> GetSilenceWindowsAsync(
        bool activeOnly = false,
        CancellationToken cancellationToken = default
    )
    {
        var now = DateTimeOffset.UtcNow;
        var query = dbContext.AlarmSilenceWindows.AsNoTracking();
        if (activeOnly)
        {
            query = query.Where(w => w.StartsAt <= now && w.EndsAt >= now);
        }

        return await query
            .OrderByDescending(w => w.EndsAt)
            .Select(w => new AlarmSilenceWindowDto(
                w.Id,
                w.Name,
                w.ApplicationId,
                w.Application != null ? w.Application.Name : null,
                w.HostNodeId,
                w.HostNode != null ? w.HostNode.HostName : null,
                w.AlarmRuleId,
                w.AlarmRule != null ? w.AlarmRule.Name : null,
                w.StartsAt,
                w.EndsAt,
                w.Reason,
                w.StartsAt <= now && w.EndsAt >= now,
                w.CreatedAt
            ))
            .ToListAsync(cancellationToken);
    }

    public async Task<AlarmSilenceWindowDto> CreateSilenceWindowAsync(
        CreateAlarmSilenceWindowRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var name = request.Name.Trim();
        if (name.Length < 2)
        {
            throw new DomainValidationException(
                "Silence window name must be at least 2 characters.",
                "Invalid silence window"
            );
        }

        var startsAt = request.StartsAt ?? DateTimeOffset.UtcNow;
        var endsAt = startsAt.AddMinutes(Math.Clamp(request.DurationMinutes, 1, 43200));
        var entity = new AlarmSilenceWindow
        {
            Id = Guid.NewGuid(),
            Name = name,
            ApplicationId = request.ApplicationId,
            HostNodeId = request.HostNodeId,
            AlarmRuleId = request.AlarmRuleId,
            StartsAt = startsAt,
            EndsAt = endsAt,
            Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
        };

        dbContext.AlarmSilenceWindows.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return (await GetSilenceWindowsAsync(false, cancellationToken)).First(w =>
            w.Id == entity.Id
        );
    }

    public async Task<bool> DeleteSilenceWindowAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.AlarmSilenceWindows.FirstOrDefaultAsync(
            w => w.Id == id,
            cancellationToken
        );
        if (entity is null)
        {
            return false;
        }

        dbContext.AlarmSilenceWindows.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<int> AutoResolveRecoveredIncidentsAsync(
        HashSet<(Guid RuleId, string DeduplicationKey)> activeFiringKeys,
        IReadOnlyDictionary<Guid, HostNode> hosts,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        var openIncidents = await dbContext
            .AlarmIncidents.Include(i => i.AlarmRule)
            .Where(i =>
                i.Status != AlarmIncidentStatus.Resolved
                && i.AlarmRule.AutoResolve
                && i.AlarmRule.RuleType != AlarmRuleType.NewOrRegressedException
            )
            .ToListAsync(cancellationToken);

        if (openIncidents.Count == 0)
        {
            return 0;
        }

        var autoResolved = new List<AlarmIncident>();
        var dirty = false;

        foreach (var inc in openIncidents)
        {
            if (activeFiringKeys.Contains((inc.AlarmRuleId, inc.DeduplicationKey)))
            {
                if (inc.ConsecutiveHealthyChecks != 0)
                {
                    inc.ConsecutiveHealthyChecks = 0;
                    dirty = true;
                }
                continue;
            }

            var resolveImmediately = false;
            if (inc.AlarmRule.RuleType == AlarmRuleType.HeartbeatMissing)
            {
                var cutoff = now.AddMinutes(-Math.Max(1, inc.AlarmRule.ThresholdValue));
                if (
                    inc.DeduplicationKey.StartsWith(
                        "hb:machine:",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    var machineKey = inc.DeduplicationKey["hb:machine:".Length..];
                    var machineHosts = hosts
                        .Values.Where(h =>
                            HostGroupingHelper.NormalizeGroupKey(h.HostName, h.PhysicalHostName)
                            == machineKey
                        )
                        .ToList();
                    if (
                        machineHosts.Count == 0
                        || machineHosts.Any(h =>
                            h.LastHeartbeatAt.HasValue && h.LastHeartbeatAt.Value >= cutoff
                        )
                    )
                    {
                        resolveImmediately = true;
                    }
                }
                else if (
                    !inc.HostNodeId.HasValue
                    || !hosts.TryGetValue(inc.HostNodeId.Value, out var host)
                    || (host.LastHeartbeatAt.HasValue && host.LastHeartbeatAt.Value >= cutoff)
                )
                {
                    resolveImmediately = true;
                }
            }

            inc.ConsecutiveHealthyChecks++;
            dirty = true;
            var requiredChecks = Math.Max(1, inc.AlarmRule.AutoResolveConsecutiveHealthyChecks);
            if (resolveImmediately || inc.ConsecutiveHealthyChecks >= requiredChecks)
            {
                inc.Status = AlarmIncidentStatus.Resolved;
                inc.IsAutoResolved = true;
                inc.ResolvedAt = now;
                inc.ResolutionNote = "Auto-resolved after returning to healthy state.";
                autoResolved.Add(inc);
            }
        }

        if (!dirty)
        {
            return 0;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (autoResolved.Count > 0)
        {
            await PublishBulkRefreshAsync(autoResolved, now, cancellationToken);
            if (notificationChannelService is not null)
            {
                foreach (var inc in autoResolved)
                {
                    try
                    {
                        await notificationChannelService.DispatchAlarmIncidentResolvedAsync(
                            inc.Severity,
                            $"[Resolved] {inc.Title}",
                            $"{inc.Title} automatically resolved at {now.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC.",
                            cancellationToken
                        );
                    }
                    catch
                    {
                        // Recovery notification failures must never fail evaluation
                    }
                }
            }
        }

        return autoResolved.Count;
    }

    private async Task PublishBulkRefreshAsync(
        IReadOnlyList<AlarmIncident> incidents,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var appIds = incidents.Select(i => i.ApplicationId).Distinct().ToList();
            if (appIds.Count == 1)
            {
                await _broadcaster.PublishDashboardRefreshSignalAsync(
                    new LiveDashboardRefreshSignalDto(appIds[0], now, AffectsBadgeCounts: true),
                    cancellationToken
                );
            }
            else
            {
                await _broadcaster.PublishDashboardRefreshSignalAsync(
                    new LiveDashboardRefreshSignalDto(null, now, AffectsBadgeCounts: true),
                    cancellationToken
                );
            }
        }
        catch
        {
            // Live dashboard signal failures must never block incident updates
        }
    }

    public async Task NotifyNewOrRegressedIssueAsync(
        Guid applicationId,
        string applicationName,
        Guid issueId,
        string title,
        bool isRegressed,
        string? traceId,
        CancellationToken cancellationToken = default
    )
    {
        using var _ = LenserSuppressionScope.Begin();

        var rule = await dbContext
            .AlarmRules.AsNoTracking()
            .Where(r =>
                r.IsEnabled
                && r.RuleType == AlarmRuleType.NewOrRegressedException
                && (r.ApplicationId == null || r.ApplicationId == applicationId)
            )
            .OrderByDescending(r => r.ApplicationId.HasValue)
            .FirstOrDefaultAsync(cancellationToken);

        if (rule is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var label = isRegressed ? "Regressed exception" : "New exception";
        var incident = new AlarmIncident
        {
            Id = Guid.NewGuid(),
            AlarmRuleId = rule.Id,
            ApplicationId = applicationId,
            DeduplicationKey = $"issue:{issueId}",
            Status = AlarmIncidentStatus.Triggered,
            Severity = rule.Severity,
            Title = Truncate($"{label}: {title}", 500)!,
            Summary = $"{label} triggered in {applicationName}: {title}",
            EvidenceJson = JsonSerializer.Serialize(
                new
                {
                    issueId,
                    isRegressed,
                    traceId,
                }
            ),
            TriggeredAt = now,
        };

        await PersistNewIncidentsAsync(
            [(incident, applicationName)],
            [rule],
            now,
            cancellationToken
        );
    }

    private async Task<AlarmEvaluationSummaryDto> PersistNewIncidentsAsync(
        List<(AlarmIncident Incident, string AppOrHostLabel)> candidates,
        IReadOnlyList<AlarmRule> rules,
        DateTimeOffset now,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<Guid, HostNode>? hostsById = null
    )
    {
        if (candidates.Count == 0)
        {
            return new AlarmEvaluationSummaryDto(rules.Count, 0, 0, now);
        }

        var ruleById = rules.ToDictionary(r => r.Id);
        var ruleIds = ruleById.Keys.ToList();

        var existingIncidents = await dbContext
            .AlarmIncidents.AsNoTracking()
            .Where(i => ruleIds.Contains(i.AlarmRuleId))
            .Select(i => new
            {
                i.AlarmRuleId,
                i.DeduplicationKey,
                i.Status,
                i.TriggeredAt,
            })
            .ToListAsync(cancellationToken);

        var activeSilences = await dbContext
            .AlarmSilenceWindows.AsNoTracking()
            .Where(w => w.StartsAt <= now && w.EndsAt >= now)
            .ToListAsync(cancellationToken);

        if (hostsById is null && activeSilences.Any(w => w.HostNodeId.HasValue))
        {
            hostsById = await dbContext
                .HostNodes.AsNoTracking()
                .ToDictionaryAsync(h => h.Id, h => h, cancellationToken);
        }

        var createdIncidents = new List<(AlarmIncident Incident, string Label)>();
        var batchKeys = new HashSet<(Guid, string)>();

        foreach (var (incident, label) in candidates)
        {
            if (!batchKeys.Add((incident.AlarmRuleId, incident.DeduplicationKey)))
            {
                continue;
            }

            var isSilenced = activeSilences.Any(w =>
            {
                if (w.ApplicationId.HasValue && w.ApplicationId != incident.ApplicationId)
                {
                    return false;
                }

                if (w.AlarmRuleId.HasValue && w.AlarmRuleId != incident.AlarmRuleId)
                {
                    return false;
                }

                if (!w.HostNodeId.HasValue)
                {
                    return true;
                }

                if (w.HostNodeId == incident.HostNodeId)
                {
                    return true;
                }

                if (
                    incident.HostNodeId.HasValue
                    && hostsById is not null
                    && (
                        incident.DeduplicationKey.StartsWith(
                            "sat:machine:",
                            StringComparison.OrdinalIgnoreCase
                        )
                        || incident.DeduplicationKey.StartsWith(
                            "gputemp:machine:",
                            StringComparison.OrdinalIgnoreCase
                        )
                        || incident.DeduplicationKey.StartsWith(
                            "hb:machine:",
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    && hostsById.TryGetValue(w.HostNodeId.Value, out var silenceHost)
                    && hostsById.TryGetValue(incident.HostNodeId.Value, out var incidentHost)
                )
                {
                    return HostGroupingHelper.NormalizeGroupKey(
                            silenceHost.HostName,
                            silenceHost.PhysicalHostName
                        )
                        == HostGroupingHelper.NormalizeGroupKey(
                            incidentHost.HostName,
                            incidentHost.PhysicalHostName
                        );
                }

                return false;
            });
            if (isSilenced)
            {
                continue;
            }

            var cooldownCutoff = now.AddMinutes(
                -Math.Max(1, ruleById[incident.AlarmRuleId].CooldownMinutes)
            );
            var suppressed = existingIncidents.Any(e =>
                e.AlarmRuleId == incident.AlarmRuleId
                && e.DeduplicationKey == incident.DeduplicationKey
                && (e.Status != AlarmIncidentStatus.Resolved || e.TriggeredAt >= cooldownCutoff)
            );

            if (suppressed)
            {
                continue;
            }

            dbContext.AlarmIncidents.Add(incident);
            createdIncidents.Add((incident, label));
        }

        if (createdIncidents.Count == 0)
        {
            return new AlarmEvaluationSummaryDto(rules.Count, 0, 0, now);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var liveEvents = createdIncidents
            .Select(item => new LiveTelemetryEventDto(
                Id: $"alarm-{item.Incident.Id}",
                Kind: LiveTelemetryEventKind.Alarm,
                ApplicationId: item.Incident.ApplicationId,
                ApplicationName: item.Label,
                Timestamp: item.Incident.TriggeredAt,
                Severity: item.Incident.Severity == AlarmSeverity.Critical ? "error" : "warning",
                Title: item.Incident.Title,
                Summary: item.Incident.Summary,
                IncidentId: item.Incident.Id,
                HostNodeId: item.Incident.HostNodeId
            ))
            .ToList();

        try
        {
            await _broadcaster.PublishBatchAsync(liveEvents, cancellationToken);
            var appIds = createdIncidents
                .Select(item => item.Incident.ApplicationId)
                .Distinct()
                .ToList();
            if (appIds.Count == 1)
            {
                await _broadcaster.PublishDashboardRefreshSignalAsync(
                    new LiveDashboardRefreshSignalDto(appIds[0], now, AffectsBadgeCounts: true),
                    cancellationToken
                );
            }
            else
            {
                await _broadcaster.PublishDashboardRefreshSignalAsync(
                    new LiveDashboardRefreshSignalDto(null, now, AffectsBadgeCounts: true),
                    cancellationToken
                );
            }
        }
        catch
        {
            // Never let SignalR broadcast failure drop incident persistence
        }

        var dispatched = 0;
        if (notificationChannelService is not null || pushNotificationService is not null)
        {
            foreach (var (incident, _) in createdIncidents)
            {
                if (notificationChannelService is not null)
                {
                    try
                    {
                        dispatched += await notificationChannelService.DispatchAlarmIncidentAsync(
                            incident.Severity,
                            incident.Title,
                            incident.Summary,
                            cancellationToken
                        );
                    }
                    catch
                    {
                        // Delivery failures are logged or non-fatal
                    }
                }

                if (notificationService is not null)
                {
                    try
                    {
                        var notifType = incident.Severity switch
                        {
                            AlarmSeverity.Critical => NotificationType.AlarmCritical,
                            AlarmSeverity.Warning => NotificationType.AlarmWarning,
                            _ => NotificationType.AlarmInfo,
                        };
                        var urgency =
                            incident.Severity == AlarmSeverity.Critical
                                ? PushNotificationUrgency.High
                                : PushNotificationUrgency.Normal;
                        dispatched += await notificationService.NotifyAllUsersAsync(
                            new BroadcastNotificationInput(
                                notifType,
                                $"[{incident.Severity}] {incident.Title}",
                                incident.Summary,
                                ActionUrl: $"/alarms?incidentId={incident.Id}",
                                DeduplicationKey: $"lenser-incident-{incident.Id}",
                                BridgeToWebPush: true,
                                PushTag: $"lenser-incident-{incident.Id}",
                                Urgency: urgency
                            ),
                            cancellationToken
                        );
                    }
                    catch
                    {
                        // Push delivery failures are non-fatal
                    }
                }
                else if (pushNotificationService is not null)
                {
                    try
                    {
                        var pushResult =
                            await pushNotificationService.SendToAllSubscribedUsersAsync(
                                new PushNotificationMessage(
                                    Title: $"[{incident.Severity}] {incident.Title}",
                                    Body: incident.Summary,
                                    Url: $"/alarms?incidentId={incident.Id}",
                                    Tag: $"lenser-incident-{incident.Id}",
                                    Urgency: incident.Severity == AlarmSeverity.Critical
                                        ? PushNotificationUrgency.High
                                        : PushNotificationUrgency.Normal
                                ),
                                cancellationToken
                            );
                        dispatched += pushResult.SuccessCount;
                    }
                    catch
                    {
                        // Push delivery failures are non-fatal
                    }
                }
            }
        }

        return new AlarmEvaluationSummaryDto(rules.Count, createdIncidents.Count, dispatched, now);
    }

    private async Task<AlarmRuleDto?> GetRuleByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return await dbContext
            .AlarmRules.AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new AlarmRuleDto(
                r.Id,
                r.ApplicationId,
                r.Application != null ? r.Application.Name : null,
                r.HostNodeId,
                r.HostNode != null ? r.HostNode.HostName : null,
                r.Name,
                r.RuleType,
                r.Severity,
                r.ThresholdValue,
                r.WindowMinutes,
                r.CooldownMinutes,
                r.IsBuiltInDefault,
                r.IsEnabled,
                r.CreatedAt,
                r.ModifiedAt,
                r.AutoResolve,
                r.AutoResolveConsecutiveHealthyChecks,
                r.MinSampleCount,
                r.UseMedianLatency,
                r.TargetPathPattern,
                r.ExcludedPathPatterns
            ))
            .FirstOrDefaultAsync(cancellationToken);
    }

    private Guid? TryResolveCurrentUserId()
    {
        if (userContext is null)
        {
            return null;
        }

        try
        {
            return Guid.TryParse(userContext.UserId, out var parsed) ? parsed : null;
        }
        catch
        {
            return null;
        }
    }

    private static string ResolveHostGroupKey(HostNode? host, Guid hostNodeId) =>
        host is not null
            ? HostGroupingHelper.NormalizeGroupKey(host.HostName, host.PhysicalHostName)
            : $"id:{hostNodeId}";

    private static HostNode? SelectPrimaryHost(
        IEnumerable<HostNode> groupHosts,
        DateTimeOffset onlineCutoff
    ) =>
        groupHosts
            .OrderByDescending(h =>
                h.LastHeartbeatAt.HasValue && h.LastHeartbeatAt.Value >= onlineCutoff
            )
            .ThenByDescending(h => h.Role == HostRole.HostAgent)
            .ThenByDescending(h => h.LastHeartbeatAt)
            .ThenBy(h => h.Id)
            .FirstOrDefault();

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
