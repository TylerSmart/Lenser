using App.Core.Applications;
using App.Core.Exceptions;
using App.Core.Ingestion;
using App.Core.Observability;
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
}
