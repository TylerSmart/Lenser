using System.Text.Json;
using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Exceptions;
using App.Core.Hosts;
using App.Core.Observability;
using App.Core.Telemetry;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class HostService(AppDbContext dbContext) : IHostService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan OnlineThreshold = TimeSpan.FromMinutes(2);

    private sealed record HostNodeProjection(
        Guid Id,
        Guid? ApplicationId,
        string? ApplicationName,
        string HostName,
        string? PhysicalHostName,
        string InstanceId,
        HostRole Role,
        string? OsDescription,
        string? Architecture,
        string? CpuModel,
        int? LogicalCores,
        long? TotalMemoryMb,
        string? GpuSummaryJson,
        string? SdkVersion,
        DateTimeOffset? LastHeartbeatAt
    );

    public async Task<IReadOnlyList<HostNodeSummaryDto>> GetHostsAsync(
        Guid? applicationId = null,
        HostRole? role = null,
        bool onlineOnly = false,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    )
    {
        var query = dbContext.HostNodes.AsNoTracking();
        var filterIds = ApplicationFilterHelper.Normalize(applicationId, applicationIds);
        if (filterIds is { Count: > 0 })
        {
            query = query.Where(h =>
                h.ApplicationId.HasValue && filterIds.Contains(h.ApplicationId.Value)
            );
        }

        if (role.HasValue)
        {
            query = query.Where(h => h.Role == role.Value);
        }

        var nodes = await query
            .OrderByDescending(h => h.LastHeartbeatAt)
            .ThenBy(h => h.HostName)
            .Select(h => new HostNodeProjection(
                h.Id,
                h.ApplicationId,
                h.Application != null ? h.Application.Name : null,
                h.HostName,
                h.PhysicalHostName,
                h.InstanceId,
                h.Role,
                h.OsDescription,
                h.Architecture,
                h.CpuModel,
                h.LogicalCores,
                h.TotalMemoryMb,
                h.GpuSummaryJson,
                h.SdkVersion,
                h.LastHeartbeatAt
            ))
            .ToListAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var latestByHost = new Dictionary<Guid, Entities.MetricSample>(nodes.Count);
        foreach (var node in nodes)
        {
            var latest = await dbContext
                .MetricSamples.AsNoTracking()
                .Where(m => m.HostNodeId == node.Id)
                .OrderByDescending(m => m.Timestamp)
                .FirstOrDefaultAsync(cancellationToken);
            if (latest is not null)
            {
                latestByHost[node.Id] = latest;
            }
        }

        var summaries = new List<HostNodeSummaryDto>(nodes.Count);
        foreach (var node in nodes)
        {
            latestByHost.TryGetValue(node.Id, out var latest);
            var summary = BuildSummaryDto(node, latest, now);
            if (onlineOnly && !summary.IsOnline)
            {
                continue;
            }

            summaries.Add(summary);
        }

        return summaries;
    }

    public async Task<HostNodeDetailDto?> GetHostDetailAsync(
        Guid id,
        int windowMinutes = 60,
        int? bucketMinutes = null,
        CancellationToken cancellationToken = default
    )
    {
        var node = await dbContext
            .HostNodes.AsNoTracking()
            .Where(h => h.Id == id)
            .Select(h => new HostNodeProjection(
                h.Id,
                h.ApplicationId,
                h.Application != null ? h.Application.Name : null,
                h.HostName,
                h.PhysicalHostName,
                h.InstanceId,
                h.Role,
                h.OsDescription,
                h.Architecture,
                h.CpuModel,
                h.LogicalCores,
                h.TotalMemoryMb,
                h.GpuSummaryJson,
                h.SdkVersion,
                h.LastHeartbeatAt
            ))
            .FirstOrDefaultAsync(cancellationToken);

        if (node is null)
        {
            return null;
        }

        var clampedWindow = Math.Clamp(windowMinutes, 5, 60 * 24 * 90);
        var since = DateTimeOffset.UtcNow.AddMinutes(-clampedWindow);
        var isBucketed = bucketMinutes is > 0 || clampedWindow > 60;

        List<Entities.MetricSample> samples;
        if (isBucketed)
        {
            samples = await dbContext
                .MetricSamples.AsNoTracking()
                .Where(m => m.HostNodeId == id && m.Timestamp >= since)
                .OrderBy(m => m.Timestamp)
                .ToListAsync(cancellationToken);
        }
        else
        {
            samples = await dbContext
                .MetricSamples.AsNoTracking()
                .Where(m => m.HostNodeId == id && m.Timestamp >= since)
                .OrderByDescending(m => m.Timestamp)
                .Take(240)
                .ToListAsync(cancellationToken);
        }

        // If no samples within short window, fetch the latest sample for card state
        var usedFallbackSamples = false;
        if (samples.Count == 0)
        {
            usedFallbackSamples = true;
            samples = await dbContext
                .MetricSamples.AsNoTracking()
                .Where(m => m.HostNodeId == id)
                .OrderByDescending(m => m.Timestamp)
                .Take(20)
                .ToListAsync(cancellationToken);
        }

        var now = DateTimeOffset.UtcNow;
        var latest = samples.OrderByDescending(s => s.Timestamp).FirstOrDefault();
        var latestGpus = ParseGpus(latest?.GpuMetricsJson ?? node.GpuSummaryJson);
        var summary = BuildSummaryDto(node, latest, now);

        var targetGroupKey = HostGroupingHelper.NormalizeGroupKey(
            node.HostName,
            node.PhysicalHostName
        );
        var allNodes = await dbContext
            .HostNodes.AsNoTracking()
            .Select(h => new HostNodeProjection(
                h.Id,
                h.ApplicationId,
                h.Application != null ? h.Application.Name : null,
                h.HostName,
                h.PhysicalHostName,
                h.InstanceId,
                h.Role,
                h.OsDescription,
                h.Architecture,
                h.CpuModel,
                h.LogicalCores,
                h.TotalMemoryMb,
                h.GpuSummaryJson,
                h.SdkVersion,
                h.LastHeartbeatAt
            ))
            .ToListAsync(cancellationToken);

        var matchingNodes = allNodes
            .Where(h =>
                HostGroupingHelper.NormalizeGroupKey(h.HostName, h.PhysicalHostName)
                == targetGroupKey
            )
            .ToList();

        var latestByHost = new Dictionary<Guid, Entities.MetricSample>();
        if (latest is not null)
        {
            latestByHost[id] = latest;
        }

        foreach (var sibling in matchingNodes)
        {
            if (sibling.Id == id)
            {
                continue;
            }

            var siblingLatest = await dbContext
                .MetricSamples.AsNoTracking()
                .Where(m => m.HostNodeId == sibling.Id)
                .OrderByDescending(m => m.Timestamp)
                .FirstOrDefaultAsync(cancellationToken);
            if (siblingLatest is not null)
            {
                latestByHost[sibling.Id] = siblingLatest;
            }
        }

        var siblingInstances = matchingNodes
            .Select(n => BuildSummaryDto(n, latestByHost.GetValueOrDefault(n.Id), now))
            .OrderByDescending(s => s.IsOnline)
            .ThenByDescending(s => s.Role == HostRole.HostAgent)
            .ThenBy(s => s.ApplicationName ?? s.InstanceId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.HostName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        List<HostMetricPointDto> points;
        if (isBucketed && !usedFallbackSamples)
        {
            var effectiveBucketMinutes = TimeSeriesBucketHelper.ResolveBucketMinutes(
                clampedWindow,
                bucketMinutes
            );
            points = samples
                .GroupBy(s =>
                    TimeSeriesBucketHelper.FloorToBucketMinutes(s.Timestamp, effectiveBucketMinutes)
                )
                .OrderBy(g => g.Key)
                .Select(g =>
                {
                    var list = g.OrderBy(s => s.Timestamp).ToList();
                    var procCpus = list.Where(s => s.ProcessCpuPercent.HasValue)
                        .Select(s => s.ProcessCpuPercent!.Value)
                        .ToList();
                    var gcHeaps = list.Where(s => s.GcHeapMb.HasValue)
                        .Select(s => s.GcHeapMb!.Value)
                        .ToList();
                    var queueLengths = list.Where(s => s.ThreadPoolQueueLength.HasValue)
                        .Select(s => s.ThreadPoolQueueLength!.Value)
                        .ToList();
                    var disks = list.Where(s => s.DiskUsedPercent.HasValue)
                        .Select(s => s.DiskUsedPercent!.Value)
                        .ToList();
                    var containerMem = list.Where(s => s.ContainerMemoryLimitMb.HasValue)
                        .Select(s => s.ContainerMemoryLimitMb)
                        .LastOrDefault();
                    var containerCpu = list.Where(s => s.ContainerCpuLimitCores.HasValue)
                        .Select(s => s.ContainerCpuLimitCores)
                        .LastOrDefault();
                    var latestGpuJson = list.OrderByDescending(s => s.Timestamp)
                        .Select(s => s.GpuMetricsJson)
                        .FirstOrDefault(j => !string.IsNullOrWhiteSpace(j));

                    return new HostMetricPointDto(
                        Timestamp: g.Key,
                        CpuPercent: Math.Round(list.Average(s => s.CpuPercent), 2),
                        ProcessCpuPercent: procCpus.Count > 0
                            ? Math.Round(procCpus.Average(), 2)
                            : null,
                        RamUsedMb: Math.Round(list.Average(s => s.RamUsedMb), 2),
                        RamTotalMb: Math.Round(list.Max(s => s.RamTotalMb), 2),
                        RamPercent: Math.Round(list.Average(s => s.RamPercent), 2),
                        ContainerMemoryLimitMb: containerMem,
                        ContainerCpuLimitCores: containerCpu,
                        GcHeapMb: gcHeaps.Count > 0 ? Math.Round(gcHeaps.Average(), 2) : null,
                        ThreadPoolQueueLength: queueLengths.Count > 0 ? queueLengths.Max() : null,
                        DiskUsedPercent: disks.Count > 0 ? Math.Round(disks.Average(), 2) : null,
                        Gpus: ParseGpus(latestGpuJson)
                    );
                })
                .ToList();
        }
        else
        {
            points = samples
                .OrderBy(s => s.Timestamp)
                .Select(s => new HostMetricPointDto(
                    s.Timestamp,
                    s.CpuPercent,
                    s.ProcessCpuPercent,
                    s.RamUsedMb,
                    s.RamTotalMb,
                    s.RamPercent,
                    s.ContainerMemoryLimitMb,
                    s.ContainerCpuLimitCores,
                    s.GcHeapMb,
                    s.ThreadPoolQueueLength,
                    s.DiskUsedPercent,
                    ParseGpus(s.GpuMetricsJson)
                ))
                .ToList();
        }

        return new HostNodeDetailDto(
            summary,
            latest?.RamUsedMb,
            latest?.ContainerMemoryLimitMb,
            latest?.ContainerCpuLimitCores,
            latest?.GcHeapMb,
            latest?.Gen0Collections,
            latest?.Gen1Collections,
            latest?.Gen2Collections,
            latest?.ThreadPoolQueueLength,
            latestGpus,
            points,
            siblingInstances
        );
    }

    public async Task<bool> DeleteHostAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var node = await dbContext.HostNodes.FirstOrDefaultAsync(
            h => h.Id == id,
            cancellationToken
        );
        if (node is null)
        {
            return false;
        }

        if (dbContext.Database.IsRelational())
        {
            await dbContext
                .InboundRequestEvents.Where(r => r.HostNodeId == id)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(r => r.HostNodeId, (Guid?)null),
                    cancellationToken
                );
            await dbContext
                .LogEntries.Where(l => l.HostNodeId == id)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(l => l.HostNodeId, (Guid?)null),
                    cancellationToken
                );
            await dbContext
                .MetricSamples.Where(m => m.HostNodeId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .MetricRollups.Where(r => r.HostNodeId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .AlarmSilenceWindows.Where(w => w.HostNodeId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .AlarmIncidents.Where(i => i.HostNodeId == id)
                .ExecuteDeleteAsync(cancellationToken);
            await dbContext
                .AlarmRules.Where(r => r.HostNodeId == id)
                .ExecuteDeleteAsync(cancellationToken);
        }
        else
        {
            var reqs = await dbContext
                .InboundRequestEvents.Where(r => r.HostNodeId == id)
                .ToListAsync(cancellationToken);
            foreach (var r in reqs)
            {
                r.HostNodeId = null;
            }

            var logs = await dbContext
                .LogEntries.Where(l => l.HostNodeId == id)
                .ToListAsync(cancellationToken);
            foreach (var l in logs)
            {
                l.HostNodeId = null;
            }

            var samples = await dbContext
                .MetricSamples.Where(m => m.HostNodeId == id)
                .ToListAsync(cancellationToken);
            dbContext.MetricSamples.RemoveRange(samples);

            var rollups = await dbContext
                .MetricRollups.Where(r => r.HostNodeId == id)
                .ToListAsync(cancellationToken);
            dbContext.MetricRollups.RemoveRange(rollups);

            var silences = await dbContext
                .AlarmSilenceWindows.Where(w => w.HostNodeId == id)
                .ToListAsync(cancellationToken);
            dbContext.AlarmSilenceWindows.RemoveRange(silences);

            var incidents = await dbContext
                .AlarmIncidents.Where(i => i.HostNodeId == id)
                .ToListAsync(cancellationToken);
            dbContext.AlarmIncidents.RemoveRange(incidents);

            var rules = await dbContext
                .AlarmRules.Where(r => r.HostNodeId == id)
                .ToListAsync(cancellationToken);
            dbContext.AlarmRules.RemoveRange(rules);
        }

        dbContext.HostNodes.Remove(node);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<HostPruneResultDto> PruneOfflineHostsAsync(
        Guid? applicationId = null,
        IReadOnlyList<Guid>? applicationIds = null,
        CancellationToken cancellationToken = default
    )
    {
        var cutoff = DateTimeOffset.UtcNow - OnlineThreshold;
        var filterIds = ApplicationFilterHelper.Normalize(applicationId, applicationIds);
        var offlineIds = await dbContext
            .HostNodes.AsNoTracking()
            .Where(h =>
                (
                    filterIds == null
                    || (h.ApplicationId.HasValue && filterIds.Contains(h.ApplicationId.Value))
                ) && (!h.LastHeartbeatAt.HasValue || h.LastHeartbeatAt.Value < cutoff)
            )
            .Select(h => h.Id)
            .ToListAsync(cancellationToken);

        var deleted = 0;
        foreach (var id in offlineIds)
        {
            if (await DeleteHostAsync(id, cancellationToken))
            {
                deleted++;
            }
        }

        return new HostPruneResultDto(deleted);
    }

    public async Task<AssignPhysicalHostResultDto> AssignPhysicalHostAsync(
        AssignPhysicalHostRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var distinctIds = request.HostIds?.Where(id => id != Guid.Empty).Distinct().ToList() ?? [];
        if (distinctIds.Count == 0)
        {
            throw new DomainValidationException(
                "Select at least one host node to update.",
                "No hosts selected"
            );
        }

        string? normalized = null;
        if (!string.IsNullOrWhiteSpace(request.PhysicalHostName))
        {
            var trimmed = request.PhysicalHostName.Trim();
            if (trimmed.Length is < 2 or > 256)
            {
                throw new DomainValidationException(
                    "Physical host name must be between 2 and 256 characters.",
                    "Invalid physical host name"
                );
            }

            normalized = trimmed;
        }

        var nodes = await dbContext
            .HostNodes.Where(h => distinctIds.Contains(h.Id))
            .ToListAsync(cancellationToken);

        if (nodes.Count == 0)
        {
            throw new NotFoundException("No matching host nodes were found.");
        }

        foreach (var node in nodes)
        {
            node.PhysicalHostName = normalized;
        }

        if (normalized is not null)
        {
            var targetKey = normalized.ToLowerInvariant();
            var updatedIdSet = nodes.Select(n => n.Id).ToHashSet();
            var allNodes = await dbContext
                .HostNodes.AsNoTracking()
                .Select(h => new
                {
                    h.Id,
                    h.HostName,
                    h.PhysicalHostName,
                })
                .ToListAsync(cancellationToken);

            var groupNodeIds = allNodes
                .Where(h =>
                {
                    var effectivePhysical = updatedIdSet.Contains(h.Id)
                        ? normalized
                        : h.PhysicalHostName;
                    return HostGroupingHelper.NormalizeGroupKey(h.HostName, effectivePhysical)
                        == targetKey;
                })
                .Select(h => h.Id)
                .ToList();

            if (groupNodeIds.Count > 1)
            {
                var legacyKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var gid in groupNodeIds)
                {
                    legacyKeys.Add($"sat:{gid}");
                    legacyKeys.Add($"gputemp:{gid}");
                }

                var openHostIncidents = await dbContext
                    .AlarmIncidents.Where(i =>
                        i.HostNodeId.HasValue
                        && groupNodeIds.Contains(i.HostNodeId.Value)
                        && i.Status != AlarmIncidentStatus.Resolved
                    )
                    .ToListAsync(cancellationToken);

                var now = DateTimeOffset.UtcNow;
                foreach (var inc in openHostIncidents)
                {
                    if (!legacyKeys.Contains(inc.DeduplicationKey))
                    {
                        continue;
                    }

                    inc.Status = AlarmIncidentStatus.Resolved;
                    inc.IsAutoResolved = true;
                    inc.ResolvedAt ??= now;
                    inc.ResolutionNote = $"Consolidated into physical host '{normalized}'.";
                }
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return new AssignPhysicalHostResultDto(nodes.Count, normalized);
    }

    private static HostNodeSummaryDto BuildSummaryDto(
        HostNodeProjection node,
        Entities.MetricSample? latest,
        DateTimeOffset now
    )
    {
        var isOnline =
            node.LastHeartbeatAt.HasValue && (now - node.LastHeartbeatAt.Value) <= OnlineThreshold;
        var gpus = ParseGpus(latest?.GpuMetricsJson ?? node.GpuSummaryJson);

        return new HostNodeSummaryDto(
            node.Id,
            node.ApplicationId,
            node.ApplicationName,
            node.HostName,
            node.InstanceId,
            node.Role,
            node.OsDescription,
            node.Architecture,
            node.CpuModel,
            node.LogicalCores,
            node.TotalMemoryMb,
            node.SdkVersion,
            node.LastHeartbeatAt,
            isOnline,
            latest?.CpuPercent,
            latest?.RamPercent,
            latest?.DiskUsedPercent,
            gpus.Count,
            gpus.Count > 0 ? gpus.Max(g => g.UtilizationPercent) : null,
            gpus.Count > 0 ? gpus.Max(g => g.VramPercent) : null,
            node.PhysicalHostName,
            latest?.ProcessCpuPercent,
            latest?.GcHeapMb,
            latest?.ContainerMemoryLimitMb
        );
    }

    internal static IReadOnlyList<GpuDeviceDto> ParseGpus(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<GpuDeviceDto>>(json, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }
}
