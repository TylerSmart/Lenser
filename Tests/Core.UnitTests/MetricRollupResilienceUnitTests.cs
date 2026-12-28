using App.Core.Applications;
using App.Core.Observability;
using App.Core.Rollups;
using App.Data;
using App.Data.Entities;
using App.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class MetricRollupResilienceUnitTests
{
    private sealed class ThrowingRollupService : IMetricRollupService
    {
        public Task<int> RefreshRollupsAsync(
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default
        ) =>
            throw new ArgumentException(
                "Simulated duplicate dictionary key failure in rollup refresh."
            );
    }

    private AppDbContext _db = null!;
    private MemoryCache _cache = null!;

    [TestInitialize]
    public void Setup()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"MetricRollupResilience_{Guid.NewGuid():N}")
            .Options;
        _db = new AppDbContext(options);
        _cache = new MemoryCache(new MemoryCacheOptions());
    }

    [TestCleanup]
    public void Cleanup()
    {
        _cache.Dispose();
        _db.Dispose();
    }

    [TestMethod]
    public async Task RefreshRollupsAsync_DeduplicatesExistingRollupRows_PreservesWebVitals_AndDoesNotThrow()
    {
        var appSvc = new ApplicationService(_db);
        var app = await appSvc.CreateApplicationAsync(
            new CreateApplicationRequest("DupApp", ApplicationEnvironment.Production)
        );
        var host = new HostNode
        {
            Id = Guid.NewGuid(),
            ApplicationId = app.Id,
            HostName = "dup-host",
            InstanceId = "dup-inst",
            Role = HostRole.DotNetApi,
        };
        _db.HostNodes.Add(host);

        var ts = DateTimeOffset.UtcNow.AddMinutes(-2);
        var minuteBucket = MetricRollupService.FloorToBucket(ts, MetricRollupGranularity.OneMinute);

        // Seed duplicate app-level rows (older one has web vitals, newer one doesn't) + duplicate host-level rows
        _db.MetricRollups.AddRange(
            new MetricRollup
            {
                Id = Guid.NewGuid(),
                ApplicationId = app.Id,
                HostNodeId = null,
                Granularity = MetricRollupGranularity.OneMinute,
                BucketStart = minuteBucket,
                RequestCount = 1,
                WebVitalSampleCount = 2,
                AvgLcpMs = 950,
                AvgInpMs = 35,
                AvgClsScore = 0.02,
                UpdatedAt = ts,
            },
            new MetricRollup
            {
                Id = Guid.NewGuid(),
                ApplicationId = app.Id,
                HostNodeId = null,
                Granularity = MetricRollupGranularity.OneMinute,
                BucketStart = minuteBucket,
                RequestCount = 1,
                WebVitalSampleCount = 0,
                UpdatedAt = ts.AddSeconds(10),
            },
            new MetricRollup
            {
                Id = Guid.NewGuid(),
                ApplicationId = app.Id,
                HostNodeId = host.Id,
                Granularity = MetricRollupGranularity.OneMinute,
                BucketStart = minuteBucket,
                SampleCount = 1,
                UpdatedAt = ts,
            },
            new MetricRollup
            {
                Id = Guid.NewGuid(),
                ApplicationId = app.Id,
                HostNodeId = host.Id,
                Granularity = MetricRollupGranularity.OneMinute,
                BucketStart = minuteBucket,
                SampleCount = 1,
                UpdatedAt = ts.AddSeconds(5),
            }
        );

        _db.InboundRequestEvents.Add(
            new InboundRequestEvent
            {
                Id = Guid.NewGuid(),
                ApplicationId = app.Id,
                TraceId = "00000000000000000000000000000001",
                SpanId = "0000000000000001",
                Timestamp = ts,
                Method = "GET",
                Path = "/api/ping",
                StatusCode = 200,
                DurationMs = 24.5,
            }
        );
        _db.MetricSamples.Add(
            new MetricSample
            {
                Id = Guid.NewGuid(),
                ApplicationId = app.Id,
                HostNodeId = host.Id,
                Timestamp = ts,
                CpuPercent = 33.3,
                RamUsedMb = 1024,
                RamTotalMb = 4096,
                RamPercent = 25.0,
            }
        );
        await _db.SaveChangesAsync();

        var rollupSvc = new MetricRollupService(_db);
        var updated = await rollupSvc.RefreshRollupsAsync(
            ts.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddMinutes(1)
        );
        Assert.IsGreaterThan(0, updated);

        var appMinuteRows = await _db
            .MetricRollups.Where(r =>
                r.ApplicationId == app.Id
                && r.HostNodeId == null
                && r.Granularity == MetricRollupGranularity.OneMinute
                && r.BucketStart == minuteBucket
            )
            .ToListAsync();
        Assert.HasCount(1, appMinuteRows);
        Assert.AreEqual(2, appMinuteRows[0].WebVitalSampleCount);
        Assert.AreEqual(950, appMinuteRows[0].AvgLcpMs);
        Assert.AreEqual(1, appMinuteRows[0].RequestCount);

        var hostMinuteRows = await _db
            .MetricRollups.Where(r =>
                r.ApplicationId == app.Id
                && r.HostNodeId == host.Id
                && r.Granularity == MetricRollupGranularity.OneMinute
                && r.BucketStart == minuteBucket
            )
            .ToListAsync();
        Assert.HasCount(1, hostMinuteRows);
    }

    [TestMethod]
    public async Task GetTimeSeriesAsync_WhenRefreshThrows_ServesExistingRollupsInsteadOfFailing()
    {
        var appSvc = new ApplicationService(_db);
        var app = await appSvc.CreateApplicationAsync(
            new CreateApplicationRequest("ResilientApp", ApplicationEnvironment.Production)
        );
        var bucket = MetricRollupService.FloorToBucket(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            MetricRollupGranularity.OneHour
        );

        _db.MetricRollups.Add(
            new MetricRollup
            {
                Id = Guid.NewGuid(),
                ApplicationId = app.Id,
                HostNodeId = null,
                Granularity = MetricRollupGranularity.OneHour,
                BucketStart = bucket,
                RequestCount = 7,
                AvgDurationMs = 15,
                P50DurationMs = 12,
                P95DurationMs = 28,
                P99DurationMs = 31,
            }
        );
        await _db.SaveChangesAsync();

        var querySvc = new TelemetryQueryService(_db, appSvc, new ThrowingRollupService(), _cache);
        var series = await querySvc.GetTimeSeriesAsync(app.Id, windowMinutes: 1440);

        Assert.IsNotEmpty(series.Points);
        Assert.AreEqual(7, series.Points.Sum(p => p.RequestCount));
    }

    [TestMethod]
    public async Task GetTimeSeriesAsync_WhenRollupsEmptyAndCacheGateWarm_BackfillsFromRawRequests()
    {
        var appSvc = new ApplicationService(_db);
        var app = await appSvc.CreateApplicationAsync(
            new CreateApplicationRequest("BackfillApp", ApplicationEnvironment.Production)
        );

        var querySvc = new TelemetryQueryService(_db, appSvc, new MetricRollupService(_db), _cache);

        // Warm the 15s cache gate as if another request just refreshed the recent 60m window
        await querySvc.GetTimeSeriesAsync(app.Id, windowMinutes: 60);

        // Request 3 hours ago (outside default 60m on-demand refresh) with no MetricRollups yet
        _db.InboundRequestEvents.Add(
            new InboundRequestEvent
            {
                Id = Guid.NewGuid(),
                ApplicationId = app.Id,
                TraceId = "00000000000000000000000000000002",
                SpanId = "0000000000000002",
                Timestamp = DateTimeOffset.UtcNow.AddHours(-3),
                Method = "GET",
                Path = "/api/backfill",
                StatusCode = 200,
                DurationMs = 42.0,
            }
        );
        await _db.SaveChangesAsync();

        var series = await querySvc.GetTimeSeriesAsync(app.Id, windowMinutes: 1440);

        Assert.IsNotEmpty(series.Points);
        Assert.AreEqual(1, series.Points.Sum(p => p.RequestCount));
    }

    [TestMethod]
    public async Task GetTimeSeriesAsync_FiltersByEnvironmentAndCustomRange_AndDeduplicatesDuplicateRows()
    {
        var appSvc = new ApplicationService(_db);
        var prodApp = await appSvc.CreateApplicationAsync(
            new CreateApplicationRequest("ProdSvc", ApplicationEnvironment.Production)
        );
        var stagingApp = await appSvc.CreateApplicationAsync(
            new CreateApplicationRequest("StagingSvc", ApplicationEnvironment.Staging)
        );

        var now = DateTimeOffset.UtcNow;
        var historicalBucket = MetricRollupService.FloorToBucket(
            now.AddHours(-10),
            MetricRollupGranularity.OneHour
        );
        var recentBucket = MetricRollupService.FloorToBucket(
            now.AddHours(-1),
            MetricRollupGranularity.OneHour
        );

        // Duplicate rows in historicalBucket for ProdSvc, plus a StagingSvc row in recentBucket
        _db.MetricRollups.AddRange(
            new MetricRollup
            {
                Id = Guid.NewGuid(),
                ApplicationId = prodApp.Id,
                HostNodeId = null,
                Granularity = MetricRollupGranularity.OneHour,
                BucketStart = historicalBucket,
                RequestCount = 5,
                UpdatedAt = now.AddMinutes(-2),
            },
            new MetricRollup
            {
                Id = Guid.NewGuid(),
                ApplicationId = prodApp.Id,
                HostNodeId = null,
                Granularity = MetricRollupGranularity.OneHour,
                BucketStart = historicalBucket,
                RequestCount = 5,
                UpdatedAt = now.AddMinutes(-1),
            },
            new MetricRollup
            {
                Id = Guid.NewGuid(),
                ApplicationId = prodApp.Id,
                HostNodeId = null,
                Granularity = MetricRollupGranularity.OneHour,
                BucketStart = recentBucket,
                RequestCount = 9,
                UpdatedAt = now,
            },
            new MetricRollup
            {
                Id = Guid.NewGuid(),
                ApplicationId = stagingApp.Id,
                HostNodeId = null,
                Granularity = MetricRollupGranularity.OneHour,
                BucketStart = recentBucket,
                RequestCount = 3,
                UpdatedAt = now,
            }
        );
        await _db.SaveChangesAsync();

        var querySvc = new TelemetryQueryService(_db, appSvc, rollupService: null, _cache);

        // Environment filter: Staging should see only 3 requests
        var stagingSeries = await querySvc.GetTimeSeriesAsync(
            windowMinutes: 1440,
            environment: ApplicationEnvironment.Staging
        );
        Assert.AreEqual(3, stagingSeries.Points.Sum(p => p.RequestCount));

        // Custom historical range + duplicate defense: should see 5 (NOT 10, and NOT recentBucket's 9)
        var customSeries = await querySvc.GetTimeSeriesAsync(
            applicationId: prodApp.Id,
            bucketMinutes: 60,
            from: historicalBucket.AddMinutes(-30),
            to: historicalBucket.AddMinutes(90)
        );
        Assert.AreEqual(5, customSeries.Points.Sum(p => p.RequestCount));
    }
}
