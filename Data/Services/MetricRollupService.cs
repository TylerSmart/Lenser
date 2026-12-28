using App.Core.Observability;
using App.Core.Rollups;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class MetricRollupService(AppDbContext dbContext) : IMetricRollupService
{
    internal static readonly SemaphoreSlim RollupWriteLock = new(1, 1);

    public async Task<int> RefreshRollupsAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default
    )
    {
        if (toUtc < fromUtc)
        {
            return 0;
        }

        await RollupWriteLock.WaitAsync(cancellationToken);
        try
        {
            var minFloor = FloorToBucket(fromUtc, MetricRollupGranularity.OneHour);
            var minCeiling = toUtc.AddMinutes(1);

            var requests = await dbContext
                .InboundRequestEvents.AsNoTracking()
                .Where(r => r.Timestamp >= minFloor && r.Timestamp <= minCeiling)
                .Select(r => new
                {
                    r.ApplicationId,
                    r.Timestamp,
                    r.StatusCode,
                    r.DurationMs,
                })
                .ToListAsync(cancellationToken);

            var samples = await dbContext
                .MetricSamples.AsNoTracking()
                .Where(m => m.Timestamp >= minFloor && m.Timestamp <= minCeiling)
                .ToListAsync(cancellationToken);

            if (requests.Count == 0 && samples.Count == 0)
            {
                return 0;
            }

            var existingRollups = await dbContext
                .MetricRollups.Where(r => r.BucketStart >= minFloor && r.BucketStart <= minCeiling)
                .ToListAsync(cancellationToken);

            var lookup =
                new Dictionary<
                    (Guid?, Guid?, MetricRollupGranularity, DateTimeOffset),
                    MetricRollup
                >();
            var duplicatesRemoved = 0;

            foreach (
                var group in existingRollups.GroupBy(r =>
                    (r.ApplicationId, r.HostNodeId, r.Granularity, r.BucketStart)
                )
            )
            {
                var ordered = group
                    .OrderByDescending(r => r.UpdatedAt)
                    .ThenByDescending(r => r.WebVitalSampleCount)
                    .ThenByDescending(r => r.RequestCount)
                    .ThenByDescending(r => r.SampleCount)
                    .ThenBy(r => r.Id)
                    .ToList();

                var canonical = ordered[0];
                lookup[group.Key] = canonical;

                for (var i = 1; i < ordered.Count; i++)
                {
                    var dup = ordered[i];
                    if (canonical.WebVitalSampleCount == 0 && dup.WebVitalSampleCount > 0)
                    {
                        canonical.WebVitalSampleCount = dup.WebVitalSampleCount;
                        canonical.AvgLcpMs = dup.AvgLcpMs;
                        canonical.AvgInpMs = dup.AvgInpMs;
                        canonical.AvgClsScore = dup.AvgClsScore;
                    }
                    dbContext.MetricRollups.Remove(dup);
                    duplicatesRemoved++;
                }
            }

            var updatedCount = 0;
            var now = DateTimeOffset.UtcNow;

            foreach (
                var gran in new[]
                {
                    MetricRollupGranularity.OneMinute,
                    MetricRollupGranularity.OneHour,
                }
            )
            {
                // 1. Application-level buckets (HostNodeId == null): HTTP stats + averaged app host hardware
                var appReqGroups = requests
                    .GroupBy(r => (r.ApplicationId, Bucket: FloorToBucket(r.Timestamp, gran)))
                    .ToDictionary(g => g.Key, g => g.ToList());

                var appSampleGroups = samples
                    .Where(s => s.ApplicationId.HasValue)
                    .GroupBy(s =>
                        (
                            ApplicationId: s.ApplicationId!.Value,
                            Bucket: FloorToBucket(s.Timestamp, gran)
                        )
                    )
                    .ToDictionary(g => g.Key, g => g.ToList());

                var allAppKeys = appReqGroups.Keys.Union(appSampleGroups.Keys).ToList();
                foreach (var key in allAppKeys)
                {
                    var reqs = appReqGroups.GetValueOrDefault(key);
                    var samps = appSampleGroups.GetValueOrDefault(key);
                    var rollup = GetOrCreateRollup(
                        lookup,
                        key.ApplicationId,
                        null,
                        gran,
                        key.Bucket,
                        now
                    );

                    if (reqs is { Count: > 0 })
                    {
                        var durations = reqs.Select(x => x.DurationMs).OrderBy(d => d).ToList();
                        rollup.RequestCount = reqs.Count;
                        rollup.Http4xxCount = reqs.LongCount(x => x.StatusCode is >= 400 and < 500);
                        rollup.Http5xxCount = reqs.LongCount(x => x.StatusCode >= 500);
                        rollup.AvgDurationMs = Math.Round(durations.Average(), 2);
                        rollup.P50DurationMs = Math.Round(
                            ApplicationService.ComputePercentile(durations, 0.50),
                            2
                        );
                        rollup.P95DurationMs = Math.Round(
                            ApplicationService.ComputePercentile(durations, 0.95),
                            2
                        );
                        rollup.P99DurationMs = Math.Round(
                            ApplicationService.ComputePercentile(durations, 0.99),
                            2
                        );
                    }

                    if (samps is { Count: > 0 })
                    {
                        ApplySampleAggregates(rollup, samps);
                    }

                    rollup.UpdatedAt = now;
                    updatedCount++;
                }

                // 2. Host-level buckets (HostNodeId != null)
                var hostSampleGroups = samples
                    .Where(s => s.HostNodeId.HasValue)
                    .GroupBy(s =>
                        (HostNodeId: s.HostNodeId!.Value, Bucket: FloorToBucket(s.Timestamp, gran))
                    );

                foreach (var group in hostSampleGroups)
                {
                    var list = group.ToList();
                    var appId = list.Select(s => s.ApplicationId).FirstOrDefault(id => id.HasValue);
                    var rollup = GetOrCreateRollup(
                        lookup,
                        appId,
                        group.Key.HostNodeId,
                        gran,
                        group.Key.Bucket,
                        now
                    );
                    ApplySampleAggregates(rollup, list);
                    rollup.UpdatedAt = now;
                    updatedCount++;
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            return updatedCount + duplicatesRemoved;
        }
        finally
        {
            RollupWriteLock.Release();
        }
    }

    public static DateTimeOffset FloorToBucket(
        DateTimeOffset timestamp,
        MetricRollupGranularity granularity
    )
    {
        var utc = timestamp.ToUniversalTime();
        return granularity == MetricRollupGranularity.OneHour
            ? new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero)
            : new DateTimeOffset(
                utc.Year,
                utc.Month,
                utc.Day,
                utc.Hour,
                utc.Minute,
                0,
                TimeSpan.Zero
            );
    }

    private MetricRollup GetOrCreateRollup(
        Dictionary<(Guid?, Guid?, MetricRollupGranularity, DateTimeOffset), MetricRollup> lookup,
        Guid? applicationId,
        Guid? hostNodeId,
        MetricRollupGranularity granularity,
        DateTimeOffset bucketStart,
        DateTimeOffset now
    )
    {
        var cacheKey = (applicationId, hostNodeId, granularity, bucketStart);
        if (lookup.TryGetValue(cacheKey, out var existing))
        {
            return existing;
        }

        var created = new MetricRollup
        {
            Id = Guid.NewGuid(),
            ApplicationId = applicationId,
            HostNodeId = hostNodeId,
            Granularity = granularity,
            BucketStart = bucketStart,
            UpdatedAt = now,
        };
        dbContext.MetricRollups.Add(created);
        lookup[cacheKey] = created;
        return created;
    }

    private static void ApplySampleAggregates(
        MetricRollup rollup,
        IReadOnlyList<MetricSample> samples
    )
    {
        rollup.SampleCount = samples.Count;
        rollup.AvgCpuPercent = Math.Round(samples.Average(s => s.CpuPercent), 2);
        rollup.MaxCpuPercent = Math.Round(samples.Max(s => s.CpuPercent), 2);
        var procCpus = samples
            .Where(s => s.ProcessCpuPercent.HasValue)
            .Select(s => s.ProcessCpuPercent!.Value)
            .ToList();
        rollup.AvgProcessCpuPercent = procCpus.Count > 0 ? Math.Round(procCpus.Average(), 2) : 0;
        rollup.AvgRamUsedMb = Math.Round(samples.Average(s => s.RamUsedMb), 2);
        rollup.MaxRamUsedMb = Math.Round(samples.Max(s => s.RamUsedMb), 2);
        rollup.RamTotalMb = Math.Round(samples.Max(s => s.RamTotalMb), 2);
        rollup.AvgRamPercent = Math.Round(samples.Average(s => s.RamPercent), 2);
        rollup.MaxRamPercent = Math.Round(samples.Max(s => s.RamPercent), 2);
        var gcHeaps = samples
            .Where(s => s.GcHeapMb.HasValue)
            .Select(s => s.GcHeapMb!.Value)
            .ToList();
        rollup.AvgGcHeapMb = gcHeaps.Count > 0 ? Math.Round(gcHeaps.Average(), 2) : 0;
        rollup.MaxThreadPoolQueueLength = samples.Max(s => s.ThreadPoolQueueLength ?? 0);
        var disks = samples
            .Where(s => s.DiskUsedPercent.HasValue)
            .Select(s => s.DiskUsedPercent!.Value)
            .ToList();
        rollup.AvgDiskUsedPercent = disks.Count > 0 ? Math.Round(disks.Average(), 2) : 0;
        rollup.GpuMetricsJson = samples
            .OrderByDescending(s => s.Timestamp)
            .Select(s => s.GpuMetricsJson)
            .FirstOrDefault(g => !string.IsNullOrWhiteSpace(g));
    }
}
