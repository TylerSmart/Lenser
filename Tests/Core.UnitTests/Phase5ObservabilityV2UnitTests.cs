using System.Net;
using System.Text;
using System.Text.Json;
using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Ingestion;
using App.Core.Issues;
using App.Core.Notifications;
using App.Core.Observability;
using App.Core.SourceMaps;
using App.Core.Synthetics;
using App.Core.Telemetry;
using App.Data;
using App.Data.Entities;
using App.Data.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TylerSmart.Lenser.AspNetCore;
using TylerSmart.Lenser.Protocol;

namespace App.Core.UnitTests;

[TestClass]
public sealed class Phase5ObservabilityV2UnitTests
{
    private sealed class RecordingDispatcher : INotificationDispatcher
    {
        public List<NotificationDispatchCommand> Commands { get; } = [];

        public Task<NotificationTransportOutcome> DispatchAsync(
            NotificationDispatchCommand command,
            CancellationToken cancellationToken = default
        )
        {
            Commands.Add(command);
            return Task.FromResult(new NotificationTransportOutcome(true, "Simulated 200 OK"));
        }
    }

    private AppDbContext _db = null!;
    private MemoryCache _cache = null!;

    [TestInitialize]
    public void Setup()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Phase5_Unit_{Guid.NewGuid():N}")
            .Options;
        _db = new AppDbContext(options);
        _cache = new MemoryCache(new MemoryCacheOptions());
    }

    [TestCleanup]
    public void Cleanup()
    {
        _cache.Dispose();
        _db.Database.EnsureDeleted();
        _db.Dispose();
    }

    [TestMethod]
    public void SqlNPlusOneDetector_NormalizesAndFlagsRepeatedQueries()
    {
        var spans = Enumerable
            .Range(1, 4)
            .Select(i => new SqlNPlusOneDetector.SqlSpanInput(
                $"span-{i}",
                DependencySpanKind.EfCoreSql,
                "SELECT * FROM OrderItems",
                12.5,
                JsonSerializer.Serialize(
                    new { command = $"SELECT Id, Name FROM OrderItems WHERE OrderId = {i}" }
                )
            ))
            .Concat([
                new SqlNPlusOneDetector.SqlSpanInput(
                    "span-distinct",
                    DependencySpanKind.EfCoreSql,
                    "SELECT * FROM Users",
                    5.0,
                    JsonSerializer.Serialize(
                        new { command = "SELECT * FROM Users WHERE Email = 'a@b.com'" }
                    )
                ),
            ]);

        var suspects = SqlNPlusOneDetector.Detect(spans);
        Assert.HasCount(1, suspects);
        Assert.AreEqual(4, suspects[0].ExecutionCount);
        Assert.AreEqual(50.0, suspects[0].TotalDurationMs);
        StringAssert.Contains(suspects[0].NormalizedSql, "OrderId = ?");
    }

    [TestMethod]
    public void LenserMiddleware_ShouldExclude_CapturesExploitProbesOutsideIncludedPaths()
    {
        var opts = new LenserOptions();

        Assert.IsTrue(
            LenserMiddleware.ShouldExclude("/health", null, "Mozilla/5.0", opts),
            "Non-API benign route should remain excluded."
        );
        Assert.IsFalse(
            LenserMiddleware.ShouldExclude("/api/orders", null, "Mozilla/5.0", opts),
            "Included /api/ route must be captured."
        );
        Assert.IsFalse(
            LenserMiddleware.ShouldExclude("/.env", null, "Mozilla/5.0", opts),
            "Exploit probe outside /api/ must be captured passively."
        );
        Assert.IsTrue(
            LenserMiddleware.ShouldExclude("/assets/app.js", null, "sqlmap/1.7", opts),
            "Static asset extensions must still be excluded."
        );
    }

    [TestMethod]
    public async Task LenserMiddleware_ErrorTeeStream_OnlyCapturesErrorBodiesAndTruncatesSafely()
    {
        var opts = new LenserOptions { Endpoint = "https://lenser.local", MaxBodyChars = 120 };
        var queue = new LenserTelemetryQueue(Options.Create(opts));
        var middleware = new LenserMiddleware(
            async ctx =>
            {
                if (ctx.Request.Path == "/api/ok")
                {
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.WriteAsync(new string('A', 200));
                }
                else
                {
                    ctx.Response.StatusCode = 500;
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.WriteAsync("{\"error\":\"" + new string('E', 300) + "\"}");
                }
            },
            queue,
            Options.Create(opts)
        );

        var okCtx = new DefaultHttpContext();
        okCtx.Request.Method = HttpMethods.Get;
        okCtx.Request.Path = "/api/ok";
        okCtx.Response.Body = new MemoryStream();
        await middleware.InvokeAsync(okCtx);

        var errCtx = new DefaultHttpContext();
        errCtx.Request.Method = HttpMethods.Get;
        errCtx.Request.Path = "/api/fail";
        errCtx.Response.Body = new MemoryStream();
        await middleware.InvokeAsync(errCtx);

        var batch = queue.DrainBatch(50, "1.0.0", new LenserHostPayload("host", "inst"));
        Assert.IsNotNull(batch?.Requests);
        Assert.HasCount(2, batch.Requests);

        var okReq = batch.Requests.Single(r => r.Path == "/api/ok");
        Assert.IsNull(okReq.ResponseBody);

        var failReq = batch.Requests.Single(r => r.Path == "/api/fail");
        Assert.IsNotNull(failReq.ResponseBody);
        Assert.IsTrue(failReq.IsBodyTruncated);
        Assert.IsLessThanOrEqualTo(120, failReq.ResponseBody.Length);
    }

    [TestMethod]
    public async Task SyntheticMonitorService_ExecutesMockChecksAndCalculatesUptime()
    {
        var svc = new SyntheticMonitorService(_db);
        var up = await svc.CreateMonitorAsync(
            new CreateSyntheticMonitorRequest("Up Probe", TargetUrlOrHost: "mock://up")
        );
        var down = await svc.CreateMonitorAsync(
            new CreateSyntheticMonitorRequest("Down Probe", TargetUrlOrHost: "mock://down")
        );
        var ssl = await svc.CreateMonitorAsync(
            new CreateSyntheticMonitorRequest(
                "SSL Probe",
                TargetUrlOrHost: "mock://ssl-expiring",
                SslWarningDays: 14
            )
        );
        var slow = await svc.CreateMonitorAsync(
            new CreateSyntheticMonitorRequest("Slow Probe", TargetUrlOrHost: "mock://slow")
        );

        var upRes = await svc.RunCheckAsync(up.Id);
        var downRes = await svc.RunCheckAsync(down.Id);
        var sslRes = await svc.RunCheckAsync(ssl.Id);
        var slowRes = await svc.RunCheckAsync(slow.Id);

        Assert.AreEqual(SyntheticCheckStatus.Up, upRes.Status);
        Assert.AreEqual(SyntheticCheckStatus.Down, downRes.Status);
        Assert.AreEqual(SyntheticCheckStatus.Degraded, sslRes.Status);
        Assert.IsNotNull(sslRes.SslDaysRemaining);
        Assert.AreEqual(5, sslRes.SslDaysRemaining.Value);
        Assert.AreEqual(SyntheticCheckStatus.Degraded, slowRes.Status);

        var monitors = await svc.GetMonitorsAsync();
        Assert.HasCount(4, monitors);
        var upSummary = monitors.Single(m => m.Id == up.Id);
        Assert.AreEqual(100.0, upSummary.UptimePercent24h);
    }

    [TestMethod]
    public async Task AlarmService_SupportsGpuThermalSustainedSaturationSilencesAndAutoResolve()
    {
        var dispatcher = new RecordingDispatcher();
        var channelSvc = new NotificationChannelService(_db, dispatcher);
        var alarmSvc = new AlarmService(_db, channelSvc);
        var appSvc = new ApplicationService(_db);

        await alarmSvc.EnsureDefaultAlarmPackSeededAsync();
        await channelSvc.CreateChannelAsync(
            new CreateNotificationChannelRequest(
                "Ops Mock",
                ChannelType: NotificationChannelType.Ntfy,
                EndpointUrl: "mock://ntfy.local/ops",
                MinSeverity: AlarmSeverity.Info
            )
        );

        var app = await appSvc.CreateApplicationAsync(
            new CreateApplicationRequest("Inference API", ApplicationEnvironment.Production)
        );

        // Single CPU spike (98%) diluted by 3 low samples (15%) -> average 35.75% must NOT trigger ResourceSaturation
        var host = new HostNode
        {
            Id = Guid.NewGuid(),
            ApplicationId = app.Id,
            HostName = "gpu-host-01",
            InstanceId = "gpu-inst-1",
            Role = HostRole.HostAgent,
            LastHeartbeatAt = DateTimeOffset.UtcNow,
        };
        _db.HostNodes.Add(host);
        _db.MetricSamples.AddRange(
            new MetricSample
            {
                ApplicationId = app.Id,
                HostNodeId = host.Id,
                Timestamp = DateTimeOffset.UtcNow.AddSeconds(-40),
                CpuPercent = 98,
                RamPercent = 20,
                GpuMetricsJson =
                    """[{"index":0,"name":"RTX 4090","vendor":"NVIDIA","utilizationPercent":50,"vramUsedMb":8000,"vramTotalMb":24000,"vramPercent":33,"temperatureC":92,"powerDrawWatts":400}]""",
            },
            new MetricSample
            {
                ApplicationId = app.Id,
                HostNodeId = host.Id,
                Timestamp = DateTimeOffset.UtcNow.AddSeconds(-30),
                CpuPercent = 15,
                RamPercent = 20,
                GpuMetricsJson =
                    """[{"index":0,"name":"RTX 4090","vendor":"NVIDIA","utilizationPercent":50,"vramUsedMb":8000,"vramTotalMb":24000,"vramPercent":33,"temperatureC":92,"powerDrawWatts":400}]""",
            },
            new MetricSample
            {
                ApplicationId = app.Id,
                HostNodeId = host.Id,
                Timestamp = DateTimeOffset.UtcNow.AddSeconds(-20),
                CpuPercent = 15,
                RamPercent = 20,
                GpuMetricsJson =
                    """[{"index":0,"name":"RTX 4090","vendor":"NVIDIA","utilizationPercent":50,"vramUsedMb":8000,"vramTotalMb":24000,"vramPercent":33,"temperatureC":92,"powerDrawWatts":400}]""",
            },
            new MetricSample
            {
                ApplicationId = app.Id,
                HostNodeId = host.Id,
                Timestamp = DateTimeOffset.UtcNow.AddSeconds(-10),
                CpuPercent = 15,
                RamPercent = 20,
                GpuMetricsJson =
                    """[{"index":0,"name":"RTX 4090","vendor":"NVIDIA","utilizationPercent":50,"vramUsedMb":8000,"vramTotalMb":24000,"vramPercent":33,"temperatureC":92,"powerDrawWatts":400}]""",
            }
        );
        await _db.SaveChangesAsync();

        var evalHot = await alarmSvc.EvaluateRulesAsync();
        Assert.IsGreaterThanOrEqualTo(1, evalHot.IncidentsTriggered);

        var incidents = await alarmSvc.SearchIncidentsAsync(new AlarmIncidentQuery());
        Assert.IsTrue(
            incidents.Items.Any(i => i.RuleType == AlarmRuleType.GpuThermalThreshold),
            "GPU thermal threshold incident should trigger at 92°C."
        );
        Assert.IsFalse(
            incidents.Items.Any(i => i.RuleType == AlarmRuleType.ResourceSaturation),
            "Single transient CPU spike must not trigger sustained ResourceSaturation."
        );

        // Cool GPU down into healthy range for 2 consecutive evaluations -> Auto-resolves + sends recovery notification
        _db.MetricSamples.RemoveRange(_db.MetricSamples);
        await _db.SaveChangesAsync();
        _db.MetricSamples.Add(
            new MetricSample
            {
                ApplicationId = app.Id,
                HostNodeId = host.Id,
                Timestamp = DateTimeOffset.UtcNow,
                CpuPercent = 15,
                RamPercent = 20,
                GpuMetricsJson =
                    """[{"index":0,"name":"RTX 4090","vendor":"NVIDIA","utilizationPercent":20,"vramUsedMb":4000,"vramTotalMb":24000,"vramPercent":16,"temperatureC":55,"powerDrawWatts":120}]""",
            }
        );
        await _db.SaveChangesAsync();

        await alarmSvc.EvaluateRulesAsync();
        var evalResolved = await alarmSvc.EvaluateRulesAsync();
        Assert.IsGreaterThanOrEqualTo(1, evalResolved.IncidentsAutoResolved);

        var afterRecover = await alarmSvc.SearchIncidentsAsync(new AlarmIncidentQuery());
        var gpuInc = afterRecover.Items.First(i => i.RuleType == AlarmRuleType.GpuThermalThreshold);
        Assert.AreEqual(AlarmIncidentStatus.Resolved, gpuInc.Status);
        Assert.IsTrue(gpuInc.IsAutoResolved);
        Assert.IsTrue(
            dispatcher.Commands.Any(c =>
                c.Subject.Contains("Resolved", StringComparison.OrdinalIgnoreCase)
            )
        );

        // Silence window suppresses new 5xx spike alerts for this app
        var silence = await alarmSvc.CreateSilenceWindowAsync(
            new CreateAlarmSilenceWindowRequest("Deploy Mute", 60, ApplicationId: app.Id)
        );
        Assert.IsTrue(silence.IsActive);

        for (var i = 0; i < 6; i++)
        {
            _db.InboundRequestEvents.Add(
                new InboundRequestEvent
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = app.Id,
                    TraceId = W3cTraceHelper.NewTraceId(),
                    SpanId = W3cTraceHelper.NewSpanId(),
                    Timestamp = DateTimeOffset.UtcNow,
                    Method = "GET",
                    Path = "/api/fail",
                    StatusCode = 500,
                    DurationMs = 15,
                }
            );
        }
        await _db.SaveChangesAsync();

        var silencedEval = await alarmSvc.EvaluateRulesAsync();
        Assert.AreEqual(0, silencedEval.IncidentsTriggered);
    }

    [TestMethod]
    public async Task QueryWaterfallClockSkewEndpointsReleasesGlobalSearchAndIssuesV2_WorkCleanly()
    {
        var appSvc = new ApplicationService(_db);
        var sourceMapSvc = new SourceMapService(_db, new ConfigurationBuilder().Build(), _cache);
        var ingestSvc = new IngestionService(_db, _cache, sourceMapSvc);
        var querySvc = new TelemetryQueryService(_db, appSvc, new MetricRollupService(_db), _cache);
        var issueSvc = new IssueService(_db);
        var synSvc = new SyntheticMonitorService(_db);

        var app = await appSvc.CreateApplicationAsync(
            new CreateApplicationRequest("Checkout API", ApplicationEnvironment.Production)
        );
        await synSvc.CreateMonitorAsync(
            new CreateSyntheticMonitorRequest("Checkout Health", TargetUrlOrHost: "mock://up")
        );

        var traceId = W3cTraceHelper.NewTraceId();
        var parentSpanId = W3cTraceHelper.NewSpanId();
        var childSpanId = W3cTraceHelper.NewSpanId();
        var t0 = DateTimeOffset.UtcNow;

        // Child span timestamp intentionally 25ms earlier than parent (simulating cross-machine clock skew)
        await ingestSvc.IngestForApplicationAsync(
            app.Id,
            new IngestBatchRequest(
                AppVersion: "2.4.0",
                Requests:
                [
                    new IngestInboundRequestItem(
                        traceId,
                        parentSpanId,
                        null,
                        t0,
                        "POST",
                        "/api/checkout",
                        "/api/checkout",
                        null,
                        500,
                        180.0
                    ),
                ],
                Spans:
                [
                    new IngestDependencySpanItem(
                        traceId,
                        childSpanId,
                        parentSpanId,
                        DependencySpanKind.EfCoreSql,
                        "OrdersDb",
                        "SELECT * FROM Orders",
                        20.0,
                        Timestamp: t0.AddMilliseconds(-25)
                    ),
                ],
                Logs:
                [
                    new IngestLogEntryItem(
                        TelemetrySourceRole.DotNetApi,
                        TelemetryLogLevel.Error,
                        "CheckoutController",
                        "Card gateway failed for checkout",
                        TraceId: traceId,
                        SpanId: parentSpanId,
                        Timestamp: t0.AddMilliseconds(10)
                    ),
                ],
                Exceptions:
                [
                    new IngestExceptionItem(
                        "InvalidOperationException",
                        "Gateway timeout",
                        "at CheckoutController.Post() in Checkout.cs:line 10",
                        TraceId: traceId,
                        SpanId: parentSpanId,
                        Timestamp: t0.AddMilliseconds(12)
                    ),
                ]
            )
        );

        var wf = await querySvc.GetTraceWaterfallAsync(traceId);
        Assert.IsNotNull(wf);
        Assert.HasCount(2, wf.Nodes);
        Assert.IsGreaterThanOrEqualTo(wf.Nodes[0].StartOffsetMs, wf.Nodes[1].StartOffsetMs);
        Assert.IsNotNull(wf.Exceptions);
        Assert.HasCount(1, wf.Exceptions);

        var endpoints = await querySvc.GetEndpointLeaderboardAsync(
            new EndpointPerformanceQuery(ApplicationId: app.Id, SortBy: "errors")
        );
        Assert.AreEqual(1, endpoints.TotalCount);
        Assert.AreEqual("/api/checkout", endpoints.Items[0].Endpoint);

        var releases = await querySvc.GetReleasesAsync(app.Id);
        Assert.HasCount(1, releases);
        Assert.AreEqual("2.4.0", releases[0].AppVersion);

        var searchHits = await querySvc.GlobalSearchAsync("Checkout");
        Assert.IsTrue(searchHits.Hits.Any(h => h.Kind == "Application"));
        Assert.IsTrue(searchHits.Hits.Any(h => h.Kind == "Monitor"));
        Assert.IsTrue(searchHits.Hits.Any(h => h.Kind == "Log"));

        var issues = await issueSvc.SearchIssuesAsync(
            new IssueSearchQuery(
                ApplicationId: app.Id,
                SourceRole: TelemetrySourceRole.DotNetApi,
                SortBy: "occurrences"
            )
        );
        Assert.AreEqual(1, issues.TotalCount);
        var issueDetail = await issueSvc.GetIssueDetailAsync(issues.Items[0].Id);
        Assert.IsNotNull(issueDetail?.OccurrenceHistory);

        var bulkRes = await issueSvc.BulkUpdateStatusAsync(
            new BulkUpdateIssueStatusRequest(
                [issues.Items[0].Id],
                ExceptionIssueStatus.Resolved,
                "2.4.1"
            )
        );
        Assert.AreEqual(1, bulkRes.UpdatedCount);
    }

    [TestMethod]
    public async Task SourceMapService_CachesParsedMapAndInvalidatesOnDelete()
    {
        var appSvc = new ApplicationService(_db);
        var app = await appSvc.CreateApplicationAsync(
            new CreateApplicationRequest("SPA Cache App", ApplicationEnvironment.Production)
        );
        var smSvc = new SourceMapService(_db, new ConfigurationBuilder().Build(), _cache);

        const string mapJson = """
            {
              "version": 3,
              "file": "main.js",
              "sources": ["src/app/home.ts"],
              "sourcesContent": ["export function init() {\n  throw new Error('err');\n}"],
              "names": ["init"],
              "mappings": "AAEA"
            }
            """;

        var uploaded = await smSvc.UploadSourceMapAsync(
            new UploadSourceMapRequest(app.Id, "1.0.0", "main.js", mapJson)
        );

        var (firstResolve, _) = await smSvc.ResolveStackTraceAsync(
            app.Id,
            "1.0.0",
            "Error: err\n    at r (https://host/main.js:1:1)"
        );
        Assert.IsTrue(firstResolve.Any(f => f.IsResolved));

        var (secondResolve, _) = await smSvc.ResolveStackTraceAsync(
            app.Id,
            "1.0.0",
            "Error: err\n    at r (https://host/main.js:1:1)"
        );
        Assert.IsTrue(secondResolve.Any(f => f.IsResolved));

        var deleted = await smSvc.DeleteSourceMapAsync(uploaded.Id);
        Assert.IsTrue(deleted);

        var (afterDelete, _) = await smSvc.ResolveStackTraceAsync(
            app.Id,
            "1.0.0",
            "Error: err\n    at r (https://host/main.js:1:1)"
        );
        Assert.IsFalse(afterDelete.Any(f => f.IsResolved));
    }

    [TestMethod]
    public async Task AlarmLatencyFilters_MinSamplesMedianPathMatchingAndExcludeEndpoint_WorkCleanly()
    {
        // 1. AlarmPathMatcher glob, prefix, exact, and exclusion semantics
        Assert.IsTrue(
            AlarmPathMatcher.MatchesRuleFilters(
                "/api/chat*, /v1/completions*",
                "/api/chat/health",
                null,
                "/api/chat/stream"
            )
        );
        Assert.IsFalse(
            AlarmPathMatcher.MatchesRuleFilters(
                "/api/chat*",
                "/api/chat/health",
                null,
                "/api/chat/health"
            )
        );
        Assert.IsTrue(
            AlarmPathMatcher.MatchesRuleFilters(
                null,
                "/v1/llm/*",
                "/api/orders/{id}",
                "/api/orders/42"
            )
        );
        Assert.IsFalse(
            AlarmPathMatcher.MatchesRuleFilters(null, "/v1/llm/", null, "/v1/llm/generate")
        );

        // 2. MinSampleCount = 5 suppresses isolated cold-load spike
        var alarmSvc = new AlarmService(_db);
        var appSvc = new ApplicationService(_db);
        await alarmSvc.EnsureDefaultAlarmPackSeededAsync();

        var rules = await alarmSvc.GetRulesAsync();
        var latencyRule = rules.Single(r => r.RuleType == AlarmRuleType.HighP95Latency);
        Assert.AreEqual(5, latencyRule.MinSampleCount);

        var app = await appSvc.CreateApplicationAsync(
            new CreateApplicationRequest("Local LLM API", ApplicationEnvironment.Production)
        );

        void AddRequest(string path, double durationMs) =>
            _db.InboundRequestEvents.Add(
                new InboundRequestEvent
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = app.Id,
                    TraceId = W3cTraceHelper.NewTraceId(),
                    SpanId = W3cTraceHelper.NewSpanId(),
                    Timestamp = DateTimeOffset.UtcNow,
                    Method = "POST",
                    RouteTemplate = path,
                    Path = path,
                    StatusCode = 200,
                    DurationMs = durationMs,
                }
            );

        // 1 cold-start request (18,000 ms) + 3 fast warmed calls (120 ms) = 4 samples (< MinSampleCount 5)
        AddRequest("/v1/chat/completions", 18000);
        AddRequest("/v1/chat/completions", 120);
        AddRequest("/v1/chat/completions", 110);
        AddRequest("/v1/chat/completions", 105);
        await _db.SaveChangesAsync();

        var suppressedEval = await alarmSvc.EvaluateRulesAsync();
        Assert.AreEqual(0, suppressedEval.IncidentsTriggered);

        // 3. Switch to Median (P50) -> 5th fast call keeps P50 = 120ms (< 2000ms), no alert!
        AddRequest("/v1/chat/completions", 125);
        await _db.SaveChangesAsync();

        await alarmSvc.UpdateRuleAsync(
            latencyRule.Id,
            new UpdateAlarmRuleRequest(
                latencyRule.Name,
                latencyRule.RuleType,
                latencyRule.Severity,
                latencyRule.ThresholdValue,
                latencyRule.WindowMinutes,
                latencyRule.CooldownMinutes,
                MinSampleCount: 5,
                UseMedianLatency: true
            )
        );

        var medianEval = await alarmSvc.EvaluateRulesAsync();
        Assert.AreEqual(0, medianEval.IncidentsTriggered);

        // 4. Switch back to P95 -> 5 samples with 18,000ms spike triggers incident
        await alarmSvc.UpdateRuleAsync(
            latencyRule.Id,
            new UpdateAlarmRuleRequest(
                latencyRule.Name,
                latencyRule.RuleType,
                latencyRule.Severity,
                latencyRule.ThresholdValue,
                latencyRule.WindowMinutes,
                latencyRule.CooldownMinutes,
                MinSampleCount: 5,
                UseMedianLatency: false
            )
        );

        var p95Eval = await alarmSvc.EvaluateRulesAsync();
        Assert.IsGreaterThanOrEqualTo(1, p95Eval.IncidentsTriggered);

        var incidents = await alarmSvc.SearchIncidentsAsync(new AlarmIncidentQuery());
        var p95Incident = incidents.Items.First(i => i.RuleType == AlarmRuleType.HighP95Latency);

        // 5. Exclude endpoint resolves incident and prevents future alerts on that route
        var excluded = await alarmSvc.ExcludeIncidentEndpointAsync(p95Incident.Id);
        Assert.AreEqual("/v1/chat/completions", excluded.ExcludedEndpoint);
        Assert.AreEqual(AlarmIncidentStatus.Resolved, excluded.Incident.Status);
        StringAssert.Contains(excluded.Rule.ExcludedPathPatterns, "/v1/chat/completions");

        var afterExcludeEval = await alarmSvc.EvaluateRulesAsync();
        Assert.AreEqual(0, afterExcludeEval.IncidentsTriggered);
    }
}
