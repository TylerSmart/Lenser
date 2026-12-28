using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Ingestion;
using App.Core.Notifications;
using App.Core.Observability;
using App.Data;
using App.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class AlarmAndSecurityRadarTests
{
    private sealed class StubNotificationDispatcher : INotificationDispatcher
    {
        public Task<NotificationTransportOutcome> DispatchAsync(
            NotificationDispatchCommand command,
            CancellationToken cancellationToken = default
        ) =>
            Task.FromResult(
                new NotificationTransportOutcome(true, $"Simulated 200 OK ({command.ChannelType})")
            );
    }

    private AppDbContext _dbContext = null!;
    private MemoryCache _memoryCache = null!;
    private ApplicationService _appService = null!;
    private NotificationChannelService _channelService = null!;
    private AlarmService _alarmService = null!;
    private IngestionService _ingestionService = null!;
    private SecurityRadarService _securityRadarService = null!;

    [TestInitialize]
    public void Setup()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _dbContext = new AppDbContext(options);
        _memoryCache = new MemoryCache(new MemoryCacheOptions());
        var dispatcher = new StubNotificationDispatcher();

        _appService = new ApplicationService(_dbContext);
        _channelService = new NotificationChannelService(_dbContext, dispatcher);
        _alarmService = new AlarmService(_dbContext, _channelService);
        var sourceMapService = new SourceMapService(_dbContext, new ConfigurationBuilder().Build());
        _ingestionService = new IngestionService(
            _dbContext,
            _memoryCache,
            sourceMapService,
            alarmService: _alarmService
        );
        _securityRadarService = new SecurityRadarService(_dbContext);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _memoryCache.Dispose();
        _dbContext.Database.EnsureDeleted();
        _dbContext.Dispose();
    }

    [TestMethod]
    public async Task SeedDefaultPack_EvaluatesRulesWithDeduplicationCooldown_AndAggregatesRadar()
    {
        await _alarmService.EnsureDefaultAlarmPackSeededAsync();
        await _alarmService.EnsureDefaultAlarmPackSeededAsync(); // idempotent

        var rules = await _alarmService.GetRulesAsync();
        Assert.HasCount(10, rules);
        Assert.IsTrue(rules.All(r => r.IsBuiltInDefault && r.IsEnabled));

        await _channelService.CreateChannelAsync(
            new CreateNotificationChannelRequest(
                Name: "Ops Mock Ntfy",
                ChannelType: NotificationChannelType.Ntfy,
                EndpointUrl: "mock://ntfy.mock.local/lenser-ops",
                MinSeverity: AlarmSeverity.Warning
            )
        );

        var app = await _appService.CreateApplicationAsync(
            new CreateApplicationRequest("Public Gateway", ApplicationEnvironment.Production)
        );
        var key = await _appService.CreateIngestionKeyAsync(
            app.Id,
            new CreateIngestionKeyRequest("Gateway Key")
        );

        // Ingest 6 exploit probes from same IP (>= threshold 5) and 1 exception
        var reqs = Enumerable
            .Range(0, 6)
            .Select(i => new IngestInboundRequestItem(
                W3cTraceHelper.NewTraceId(),
                W3cTraceHelper.NewSpanId(),
                null,
                DateTimeOffset.UtcNow,
                "GET",
                "/.env",
                "/.env",
                null,
                404,
                3.5 + i,
                ClientIp: "203.0.113.55",
                UserAgent: "sqlmap/1.7"
            ))
            .ToList();

        await _ingestionService.IngestWithKeyAsync(
            key.PlaintextKey,
            null,
            null,
            new IngestBatchRequest(
                Requests: reqs,
                Exceptions:
                [
                    new IngestExceptionItem(
                        "InvalidOperationException",
                        "First unhandled crash",
                        "at Program.Main()"
                    ),
                ]
            )
        );

        // Security radar shows passive aggregations
        var radar = await _securityRadarService.GetRadarOverviewAsync(app.Id, 60);
        Assert.AreEqual(6L, radar.TotalThreatEvents);
        Assert.AreEqual(1, radar.DistinctOffendingIps);
        Assert.AreEqual("203.0.113.55", radar.TopOffendingIps[0].ClientIp);

        // First evaluation triggers ExploitProbeBurst (NewOrRegressedException already fired via IngestionService)
        var eval1 = await _alarmService.EvaluateRulesAsync();
        Assert.AreEqual(10, eval1.RulesEvaluated);
        Assert.IsGreaterThanOrEqualTo(1, eval1.IncidentsTriggered);

        // Immediate second evaluation respects deduplication + cooldown -> 0 new duplicate incidents
        var eval2 = await _alarmService.EvaluateRulesAsync();
        Assert.AreEqual(0, eval2.IncidentsTriggered);

        var incidents = await _alarmService.SearchIncidentsAsync(new AlarmIncidentQuery(app.Id));
        Assert.IsGreaterThanOrEqualTo(2, incidents.TotalCount);

        var firstInc = incidents.Items[0];
        var acked = await _alarmService.AcknowledgeIncidentAsync(firstInc.Id);
        Assert.AreEqual(AlarmIncidentStatus.Acknowledged, acked.Status);

        var resolved = await _alarmService.ResolveIncidentAsync(firstInc.Id);
        Assert.AreEqual(AlarmIncidentStatus.Resolved, resolved.Status);

        var logs = await _channelService.GetDeliveryLogsAsync();
        Assert.IsGreaterThanOrEqualTo(2, logs.Count);
        Assert.IsTrue(logs.All(l => l.Success));
    }
}
