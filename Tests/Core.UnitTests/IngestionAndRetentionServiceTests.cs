using App.Core.Applications;
using App.Core.Exceptions;
using App.Core.Ingestion;
using App.Core.LiveTail;
using App.Core.Observability;
using App.Core.Retention;
using App.Core.Telemetry;
using App.Data;
using App.Data.Entities;
using App.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class IngestionAndRetentionServiceTests
{
    private AppDbContext _dbContext = null!;
    private MemoryCache _memoryCache = null!;
    private ApplicationService _appService = null!;
    private IngestionService _ingestionService = null!;
    private RetentionService _retentionService = null!;

    [TestInitialize]
    public void Setup()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _dbContext = new AppDbContext(options);
        _memoryCache = new MemoryCache(new MemoryCacheOptions());
        _appService = new ApplicationService(_dbContext);
        var sourceMapService = new SourceMapService(_dbContext, new ConfigurationBuilder().Build());
        _ingestionService = new IngestionService(_dbContext, _memoryCache, sourceMapService);
        _retentionService = new RetentionService(_dbContext);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _memoryCache.Dispose();
        _dbContext.Database.EnsureDeleted();
        _dbContext.Dispose();
    }

    [TestMethod]
    public void IngestionKeyGenerator_GeneratesWellFormedPrefixedKeyAndSha256Hash()
    {
        var generated = IngestionKeyGenerator.Generate();

        Assert.IsTrue(
            generated.PlaintextKey.StartsWith(
                IngestionKeyGenerator.Prefix,
                StringComparison.Ordinal
            )
        );
        Assert.IsTrue(IngestionKeyGenerator.IsWellFormedKey(generated.PlaintextKey));
        Assert.AreEqual(
            IngestionKeyGenerator.ComputeSha256Hex(generated.PlaintextKey),
            generated.KeyHash
        );
        Assert.AreEqual(15, generated.KeyPrefix.Length);
    }

    [TestMethod]
    public async Task PublicBrowserKey_EnforcesAllowedOrigins()
    {
        var app = await _appService.CreateApplicationAsync(
            new CreateApplicationRequest("Browser App", ApplicationEnvironment.Production)
        );
        var key = await _appService.CreateIngestionKeyAsync(
            app.Id,
            new CreateIngestionKeyRequest(
                "SPA Key",
                IngestionKeyType.PublicBrowser,
                "https://app.example.com"
            )
        );

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            _ingestionService.IngestWithKeyAsync(
                key.PlaintextKey,
                "https://evil.example.net",
                "127.0.0.1",
                new IngestBatchRequest(
                    Logs:
                    [
                        new IngestLogEntryItem(
                            TelemetrySourceRole.AngularClient,
                            TelemetryLogLevel.Error,
                            "Console",
                            "boom"
                        ),
                    ]
                )
            )
        );

        var allowed = await _ingestionService.IngestWithKeyAsync(
            key.PlaintextKey,
            "https://app.example.com",
            "127.0.0.1",
            new IngestBatchRequest(
                Logs:
                [
                    new IngestLogEntryItem(
                        TelemetrySourceRole.AngularClient,
                        TelemetryLogLevel.Error,
                        "Console",
                        "boom"
                    ),
                ]
            )
        );

        Assert.AreEqual(1, allowed.AcceptedLogs);
    }

    [TestMethod]
    public async Task PurgeExpiredAsync_HonorsAppOverridesAndPreservesFreshRows()
    {
        var appWithShortTtl = await _appService.CreateApplicationAsync(
            new CreateApplicationRequest(
                "Short Retention App",
                ApplicationEnvironment.Development,
                LogRetentionDays: 5,
                RequestRetentionDays: 5
            )
        );
        var appDefaultTtl = await _appService.CreateApplicationAsync(
            new CreateApplicationRequest("Default Retention App", ApplicationEnvironment.Production)
        );

        var now = DateTimeOffset.UtcNow;
        _dbContext.LogEntries.AddRange(
            new LogEntry
            {
                ApplicationId = appWithShortTtl.Id,
                SourceRole = TelemetrySourceRole.DotNetApi,
                Level = TelemetryLogLevel.Information,
                Category = "Test",
                Message = "expired-short",
                Timestamp = now.AddDays(-7),
            },
            new LogEntry
            {
                ApplicationId = appWithShortTtl.Id,
                SourceRole = TelemetrySourceRole.DotNetApi,
                Level = TelemetryLogLevel.Information,
                Category = "Test",
                Message = "fresh-short",
                Timestamp = now.AddDays(-2),
            },
            new LogEntry
            {
                ApplicationId = appDefaultTtl.Id,
                SourceRole = TelemetrySourceRole.DotNetApi,
                Level = TelemetryLogLevel.Information,
                Category = "Test",
                Message = "fresh-default",
                Timestamp = now.AddDays(-7),
            }
        );

        _dbContext.InboundRequestEvents.AddRange(
            new InboundRequestEvent
            {
                ApplicationId = appDefaultTtl.Id,
                TraceId = W3cTraceHelper.NewTraceId(),
                SpanId = W3cTraceHelper.NewSpanId(),
                Method = "GET",
                Path = "/old",
                StatusCode = 200,
                DurationMs = 10,
                Timestamp = now.AddDays(-40),
            },
            new InboundRequestEvent
            {
                ApplicationId = appDefaultTtl.Id,
                TraceId = W3cTraceHelper.NewTraceId(),
                SpanId = W3cTraceHelper.NewSpanId(),
                Method = "GET",
                Path = "/fresh",
                StatusCode = 200,
                DurationMs = 10,
                Timestamp = now.AddDays(-1),
            }
        );
        await _dbContext.SaveChangesAsync();

        var beforeInspection = await _retentionService.GetStorageInspectionAsync();
        Assert.AreEqual(2, beforeInspection.TotalExpiredRows);

        var purge = await _retentionService.PurgeExpiredAsync();
        Assert.AreEqual(1, purge.DeletedLogs);
        Assert.AreEqual(1, purge.DeletedRequests);
        Assert.AreEqual(2, purge.TotalDeleted);

        var remainingLogs = await _dbContext
            .LogEntries.Select(l => l.Message)
            .OrderBy(m => m)
            .ToListAsync();
        CollectionAssert.AreEqual(new[] { "fresh-default", "fresh-short" }, remainingLogs);
    }

    [TestMethod]
    public async Task PurgeExpiredAsync_HonorsMaxDurationBudget_AndSignalsContinuation()
    {
        var signal = new RetentionPurgeSignal();
        var retention = new RetentionService(_dbContext, null, signal);
        var app = await _appService.CreateApplicationAsync(
            new CreateApplicationRequest("Budget App", ApplicationEnvironment.Production)
        );

        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < 3; i++)
        {
            _dbContext.LogEntries.Add(
                new LogEntry
                {
                    ApplicationId = app.Id,
                    SourceRole = TelemetrySourceRole.DotNetApi,
                    Level = TelemetryLogLevel.Information,
                    Category = "BudgetTest",
                    Message = $"expired-log-{i}",
                    Timestamp = now.AddDays(-20),
                }
            );
            _dbContext.InboundRequestEvents.Add(
                new InboundRequestEvent
                {
                    ApplicationId = app.Id,
                    TraceId = W3cTraceHelper.NewTraceId(),
                    SpanId = W3cTraceHelper.NewSpanId(),
                    Method = "GET",
                    Path = $"/expired-{i}",
                    StatusCode = 200,
                    DurationMs = 5,
                    Timestamp = now.AddDays(-40),
                }
            );
        }

        _dbContext.LogEntries.Add(
            new LogEntry
            {
                ApplicationId = app.Id,
                SourceRole = TelemetrySourceRole.DotNetApi,
                Level = TelemetryLogLevel.Information,
                Category = "BudgetTest",
                Message = "fresh-log",
                Timestamp = now,
            }
        );
        await _dbContext.SaveChangesAsync();

        var firstPass = await retention.PurgeExpiredAsync(maxDuration: TimeSpan.Zero);
        Assert.IsTrue(firstPass.HasMoreExpired);
        Assert.AreEqual(3, firstPass.DeletedLogs);
        Assert.AreEqual(0, firstPass.DeletedRequests);
        Assert.AreEqual(3, firstPass.TotalDeleted);

        var settings = await _dbContext.SystemRetentionSettings.FirstAsync();
        Assert.IsNotNull(settings.LastPurgeAt);
        Assert.AreEqual(3, settings.LastPurgeDeletedRows);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await signal.WaitForTriggerOrDelayAsync(TimeSpan.FromSeconds(30), cts.Token);

        var secondPass = await retention.PurgeExpiredAsync();
        Assert.IsFalse(secondPass.HasMoreExpired);
        Assert.AreEqual(0, secondPass.DeletedLogs);
        Assert.AreEqual(3, secondPass.DeletedRequests);
        Assert.AreEqual(3, secondPass.TotalDeleted);

        Assert.AreEqual(1, await _dbContext.LogEntries.CountAsync());
        Assert.AreEqual(0, await _dbContext.InboundRequestEvents.CountAsync());
    }

    [TestMethod]
    public async Task RetentionPurgeSignal_WakesImmediatelyWhenSignaled()
    {
        var signal = new RetentionPurgeSignal();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));

        var waitTask = signal
            .WaitForTriggerOrDelayAsync(TimeSpan.FromMinutes(10), cts.Token)
            .AsTask();
        await Task.Delay(50, cts.Token);
        signal.RequestImmediateContinuation();

        await waitTask;
        Assert.IsFalse(cts.IsCancellationRequested);
    }

    [TestMethod]
    public async Task IngestWithKeyAsync_PublishesDashboardRefreshSignalForStandardAndWebVitalsBatches()
    {
        var broadcaster = new RecordingTelemetryStreamBroadcaster();
        var sourceMapService = new SourceMapService(_dbContext, new ConfigurationBuilder().Build());
        var ingestionWithBroadcaster = new IngestionService(
            _dbContext,
            _memoryCache,
            sourceMapService,
            broadcaster
        );

        var app = await _appService.CreateApplicationAsync(
            new CreateApplicationRequest("Live Dashboard App", ApplicationEnvironment.Production)
        );
        var key = await _appService.CreateIngestionKeyAsync(
            app.Id,
            new CreateIngestionKeyRequest("Live Key", IngestionKeyType.BackendOrRelay)
        );

        await ingestionWithBroadcaster.IngestWithKeyAsync(
            key.PlaintextKey,
            null,
            "127.0.0.1",
            new IngestBatchRequest(
                Requests:
                [
                    new IngestInboundRequestItem(
                        W3cTraceHelper.NewTraceId(),
                        W3cTraceHelper.NewSpanId(),
                        null,
                        DateTimeOffset.UtcNow,
                        "GET",
                        "/api/health",
                        "/api/health",
                        null,
                        200,
                        12.0
                    ),
                ],
                Metrics:
                [
                    new IngestMetricSampleItem(DateTimeOffset.UtcNow, 25.0, 10.0, 1024, 4096, 25.0),
                ]
            )
        );

        await ingestionWithBroadcaster.IngestWithKeyAsync(
            key.PlaintextKey,
            null,
            "127.0.0.1",
            new IngestBatchRequest(
                WebVitals: [new IngestWebVitalsItem(980, 32, 0.01, "/dashboard")]
            )
        );

        Assert.HasCount(2, broadcaster.DashboardRefreshSignals);
        Assert.IsTrue(
            broadcaster.DashboardRefreshSignals.All(s => s.ApplicationId == app.Id),
            "Expected all dashboard refresh signals to be scoped to the ingested application."
        );
    }

    [TestMethod]
    public void TimeSeriesBucketHelper_ResolvesAuto_Explicit24hAt5m_AndClampingBoundaries()
    {
        Assert.AreEqual(1, TimeSeriesBucketHelper.ResolveBucketMinutes(60, null));
        Assert.AreEqual(5, TimeSeriesBucketHelper.ResolveBucketMinutes(360, null));
        Assert.AreEqual(60, TimeSeriesBucketHelper.ResolveBucketMinutes(1440, null));
        Assert.AreEqual(360, TimeSeriesBucketHelper.ResolveBucketMinutes(43200, null));
        Assert.AreEqual(1440, TimeSeriesBucketHelper.ResolveBucketMinutes(129600, null));

        // Explicit 24h at 5-minute increments -> 5m (288 buckets)
        Assert.AreEqual(5, TimeSeriesBucketHelper.ResolveBucketMinutes(1440, 5));

        // Guard against excessive bucket counts on multi-month windows (e.g. 90d at 1m -> 60m)
        Assert.AreEqual(60, TimeSeriesBucketHelper.ResolveBucketMinutes(129600, 1));

        // Guard against bucket size >= window size (e.g. 15m window requesting 1h -> 5m)
        Assert.AreEqual(5, TimeSeriesBucketHelper.ResolveBucketMinutes(15, 60));

        var sampleTs = new DateTimeOffset(2026, 12, 5, 14, 23, 47, TimeSpan.Zero);
        var floored = TimeSeriesBucketHelper.FloorToBucketMinutes(sampleTs, 5);
        Assert.AreEqual(new DateTimeOffset(2026, 12, 5, 14, 20, 0, TimeSpan.Zero), floored);
    }

    private sealed class RecordingTelemetryStreamBroadcaster : ITelemetryStreamBroadcaster
    {
        public List<IReadOnlyList<LiveTelemetryEventDto>> Batches { get; } = [];
        public List<LiveDashboardRefreshSignalDto> DashboardRefreshSignals { get; } = [];

        public Task PublishBatchAsync(
            IReadOnlyList<LiveTelemetryEventDto> events,
            CancellationToken cancellationToken = default
        )
        {
            Batches.Add(events);
            return Task.CompletedTask;
        }

        public Task PublishDashboardRefreshSignalAsync(
            LiveDashboardRefreshSignalDto signal,
            CancellationToken cancellationToken = default
        )
        {
            DashboardRefreshSignals.Add(signal);
            return Task.CompletedTask;
        }
    }
}
