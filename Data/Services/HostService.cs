using System.Text.Json;
using App.Core.Applications;
using App.Core.Hosts;
using App.Core.Observability;
using App.Core.Telemetry;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class HostService(AppDbContext dbContext) : IHostService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan OnlineThreshold = TimeSpan.FromMinutes(2);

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
            .Select(h => new
            {
                h.Id,
                h.ApplicationId,
                ApplicationName = h.Application != null ? h.Application.Name : null,
                h.HostName,
                h.InstanceId,
                h.Role,
                h.OsDescription,
                h.Architecture,
                h.CpuModel,
                h.LogicalCores,
                h.TotalMemoryMb,
                h.GpuSummaryJson,
                h.SdkVersion,
                h.LastHeartbeatAt,
            })
            .OrderByDescending(h => h.LastHeartbeatAt)
            .ThenBy(h => h.HostName)
            .ToListAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var hostIds = nodes.Select(n => n.Id).ToList();

        var latestSamples = await dbContext
            .MetricSamples.AsNoTracking()
            .Where(m => m.HostNodeId.HasValue && hostIds.Contains(m.HostNodeId.Value))
            .OrderByDescending(m => m.Timestamp)
            .ToListAsync(cancellationToken);

        var latestByHost = latestSamples
            .GroupBy(m => m.HostNodeId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        var summaries = new List<HostNodeSummaryDto>(nodes.Count);
        foreach (var node in nodes)
        {
            var isOnline =
                node.LastHeartbeatAt.HasValue
                && (now - node.LastHeartbeatAt.Value) <= OnlineThreshold;
            if (onlineOnly && !isOnline)
            {
                continue;
            }

            latestByHost.TryGetValue(node.Id, out var latest);
            var gpus = ParseGpus(latest?.GpuMetricsJson ?? node.GpuSummaryJson);

            summaries.Add(
                new HostNodeSummaryDto(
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
                    gpus.Count > 0 ? gpus.Max(g => g.VramPercent) : null
                )
            );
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
            .Select(h => new
            {
                h.Id,
                h.ApplicationId,
                ApplicationName = h.Application != null ? h.Application.Name : null,
                h.HostName,
                h.InstanceId,
                h.Role,
                h.OsDescription,
                h.Architecture,
                h.CpuModel,
                h.LogicalCores,
                h.TotalMemoryMb,
                h.GpuSummaryJson,
                h.SdkVersion,
                h.LastHeartbeatAt,
            })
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

        var latest = samples.OrderByDescending(s => s.Timestamp).FirstOrDefault();
        var latestGpus = ParseGpus(latest?.GpuMetricsJson ?? node.GpuSummaryJson);
        var isOnline =
            node.LastHeartbeatAt.HasValue
            && (DateTimeOffset.UtcNow - node.LastHeartbeatAt.Value) <= OnlineThreshold;

        var summary = new HostNodeSummaryDto(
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
            latestGpus.Count,
            latestGpus.Count > 0 ? latestGpus.Max(g => g.UtilizationPercent) : null,
            latestGpus.Count > 0 ? latestGpus.Max(g => g.VramPercent) : null
        );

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
            points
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
