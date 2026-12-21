using System.Text.Json;
using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Common;
using App.Core.Exceptions;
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
        int CooldownMinutes
    )[] DefaultPack =
    [
        (
            AlarmRuleType.ExploitProbeBurst,
            "Exploit / Scanner Probe Burst",
            AlarmSeverity.Warning,
            5,
            5,
            15
        ),
        (
            AlarmRuleType.AuthBruteForce,
            "Auth Brute-Force / Credential Stuffing",
            AlarmSeverity.Warning,
            8,
            5,
            15
        ),
        (AlarmRuleType.Http5xxSpike, "HTTP 5xx Error Spike", AlarmSeverity.Critical, 5, 5, 15),
        (
            AlarmRuleType.NewOrRegressedException,
            "New or Regressed Unhandled Exception",
            AlarmSeverity.Critical,
            1,
            10,
            30
        ),
        (
            AlarmRuleType.HighP95Latency,
            "High P95 Endpoint Latency (ms)",
            AlarmSeverity.Warning,
            2000,
            5,
            15
        ),
        (
            AlarmRuleType.ResourceSaturation,
            "CPU / RAM / GPU / Disk Saturation (%)",
            AlarmSeverity.Critical,
            90,
            5,
            15
        ),
        (
            AlarmRuleType.HeartbeatMissing,
            "Heartbeat Missing (App or Host Offline)",
            AlarmSeverity.Critical,
            2,
            10,
            30
        ),
    ];

    public async Task EnsureDefaultAlarmPackSeededAsync(
        CancellationToken cancellationToken = default
    )
    {
        using var _ = LenserSuppressionScope.Begin();

        var existingBuiltInTypes = await dbContext
            .AlarmRules.AsNoTracking()
            .Where(r => r.IsBuiltInDefault)
            .Select(r => r.RuleType)
            .ToListAsync(cancellationToken);

        var present = existingBuiltInTypes.ToHashSet();
        var added = false;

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
                }
            );
            added = true;
        }

        if (added)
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
                r.ModifiedAt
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
                i.ResolvedAt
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
                i.ResolvedAt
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
                    new LiveDashboardRefreshSignalDto(entity.ApplicationId, DateTimeOffset.UtcNow),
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
                new LiveDashboardRefreshSignalDto(entity.ApplicationId, DateTimeOffset.UtcNow),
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
                    var groups = recentRequests
                        .Where(r =>
                            r.Timestamp >= since
                            && (
                                !rule.ApplicationId.HasValue
                                || r.ApplicationId == rule.ApplicationId.Value
                            )
                        )
                        .GroupBy(r => (r.ApplicationId, Endpoint: r.RouteTemplate ?? r.Path));

                    foreach (var g in groups)
                    {
                        var durations = g.Select(x => x.DurationMs).OrderBy(d => d).ToList();
                        var p95 = ApplicationService.ComputePercentile(durations, 0.95);
                        if (p95 < rule.ThresholdValue)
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
                                    Title = $"High P95 latency on {g.Key.Endpoint}",
                                    Summary =
                                        $"P95 latency reached {p95:0.#} ms (threshold {rule.ThresholdValue:0.#} ms) across {durations.Count} request(s) in {appName}.",
                                    EvidenceJson = JsonSerializer.Serialize(
                                        new { p95DurationMs = p95, sampleTraceId = sample.TraceId }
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
                        .GroupBy(m => m.HostNodeId!.Value);

                    foreach (var g in hostSamples)
                    {
                        var latest = g.OrderByDescending(x => x.Timestamp).First();
                        var gpus = HostService.ParseGpus(latest.GpuMetricsJson);
                        var gpuPeak =
                            gpus.Count > 0
                                ? Math.Max(
                                    gpus.Max(x => x.UtilizationPercent),
                                    Math.Max(
                                        gpus.Max(x => x.VramPercent),
                                        gpus.Max(x => x.TemperatureC ?? 0)
                                    )
                                )
                                : 0;
                        var peak = Math.Max(
                            latest.CpuPercent,
                            Math.Max(
                                latest.RamPercent,
                                Math.Max(latest.DiskUsedPercent ?? 0, gpuPeak)
                            )
                        );

                        if (peak < rule.ThresholdValue)
                        {
                            continue;
                        }

                        var hostName = hosts.GetValueOrDefault(g.Key)?.HostName ?? "Host";
                        pendingIncidents.Add(
                            (
                                new AlarmIncident
                                {
                                    Id = Guid.NewGuid(),
                                    AlarmRuleId = rule.Id,
                                    ApplicationId = latest.ApplicationId,
                                    HostNodeId = g.Key,
                                    DeduplicationKey = $"sat:{g.Key}",
                                    Status = AlarmIncidentStatus.Triggered,
                                    Severity = rule.Severity,
                                    Title = $"Resource saturation on {hostName} ({peak:0.#}%)",
                                    Summary =
                                        $"CPU {latest.CpuPercent:0.#}%, RAM {latest.RamPercent:0.#}%, Disk {latest.DiskUsedPercent ?? 0:0.#}% (threshold {rule.ThresholdValue:0.#}).",
                                    EvidenceJson = JsonSerializer.Serialize(
                                        new
                                        {
                                            peak,
                                            latest.CpuPercent,
                                            latest.RamPercent,
                                            latest.DiskUsedPercent,
                                        }
                                    ),
                                    TriggeredAt = now,
                                },
                                hostName
                            )
                        );
                    }
                    break;
                }

                case AlarmRuleType.HeartbeatMissing:
                {
                    var offlineCutoff = now.AddMinutes(-Math.Max(1, rule.ThresholdValue));
                    foreach (var host in hosts.Values)
                    {
                        if (
                            (rule.HostNodeId.HasValue && host.Id != rule.HostNodeId.Value)
                            || (
                                rule.ApplicationId.HasValue
                                && host.ApplicationId != rule.ApplicationId.Value
                            )
                        )
                        {
                            continue;
                        }

                        if (
                            host.LastHeartbeatAt.HasValue
                            && host.LastHeartbeatAt.Value < offlineCutoff
                        )
                        {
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
                                        Title = $"Host heartbeat missing: {host.HostName}",
                                        Summary =
                                            $"No heartbeat received from {host.HostName} since {host.LastHeartbeatAt:O}.",
                                        EvidenceJson = JsonSerializer.Serialize(
                                            new
                                            {
                                                host.Id,
                                                host.HostName,
                                                host.LastHeartbeatAt,
                                            }
                                        ),
                                        TriggeredAt = now,
                                    },
                                    host.HostName
                                )
                            );
                        }
                    }
                    break;
                }
            }
        }

        return await PersistNewIncidentsAsync(pendingIncidents, rules, now, cancellationToken);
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
        CancellationToken cancellationToken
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

        var createdIncidents = new List<(AlarmIncident Incident, string Label)>();
        var batchKeys = new HashSet<(Guid, string)>();

        foreach (var (incident, label) in candidates)
        {
            if (!batchKeys.Add((incident.AlarmRuleId, incident.DeduplicationKey)))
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
                    new LiveDashboardRefreshSignalDto(appIds[0], now),
                    cancellationToken
                );
            }
            else
            {
                await _broadcaster.PublishDashboardRefreshSignalAsync(
                    new LiveDashboardRefreshSignalDto(null, now),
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
                r.ModifiedAt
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

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
