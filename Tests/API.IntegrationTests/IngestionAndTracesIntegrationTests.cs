using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Common;
using App.Core.Ingestion;
using App.Core.Issues;
using App.Core.Observability;
using App.Core.Telemetry;
using App.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TylerSmart.Lenser.AspNetCore;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class IngestionAndTracesIntegrationTests
{
    private AppWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new AppWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [TestMethod]
    public async Task IngestBatch_ValidatesKeyOriginRateLimit_RedactsAndBuildsTraceWaterfall()
    {
        await RegisterAndAuthorizeAsync();

        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("WhereHouse", ApplicationEnvironment.Production)
        );
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        // 1. Missing key -> 401
        var unauthResp = await _client.PostAsJsonAsync("/api/ingest", new IngestBatchRequest());
        Assert.AreEqual(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

        // 2. PublicBrowser origin enforcement -> 403 on wrong origin
        var browserKeyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest(
                "Browser Key",
                IngestionKeyType.PublicBrowser,
                "https://wherehouse.local",
                RateLimitRps: 2
            )
        );
        var browserKey = await browserKeyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(browserKey);

        var badOriginReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(new IngestBatchRequest()),
        };
        badOriginReq.Headers.Add("X-Lenser-Key", browserKey.PlaintextKey);
        badOriginReq.Headers.Add("Origin", "https://attacker.example");
        var badOriginResp = await _client.SendAsync(badOriginReq);
        Assert.AreEqual(HttpStatusCode.Forbidden, badOriginResp.StatusCode);

        // 3. Rate limit check (RateLimitRps = 2 -> 3rd call in same second returns 429)
        for (var i = 0; i < 2; i++)
        {
            var okReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
            {
                Content = JsonContent.Create(new IngestBatchRequest()),
            };
            okReq.Headers.Add("X-Lenser-Key", browserKey.PlaintextKey);
            okReq.Headers.Add("Origin", "https://wherehouse.local");
            var okResp = await _client.SendAsync(okReq);
            Assert.AreEqual(HttpStatusCode.Accepted, okResp.StatusCode);
        }

        var rateLimitedReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(new IngestBatchRequest()),
        };
        rateLimitedReq.Headers.Add("X-Lenser-Key", browserKey.PlaintextKey);
        rateLimitedReq.Headers.Add("Origin", "https://wherehouse.local");
        var rateLimitedResp = await _client.SendAsync(rateLimitedReq);
        Assert.AreEqual(HttpStatusCode.TooManyRequests, rateLimitedResp.StatusCode);

        // 4. Full W3C Trace + Redaction + ThreatTags batch
        var backendKeyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Backend Key", IngestionKeyType.BackendOrRelay)
        );
        var backendKey = await backendKeyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(backendKey);

        var traceId = W3cTraceHelper.NewTraceId();
        var browserSpanId = W3cTraceHelper.NewSpanId();
        var apiSpanId = W3cTraceHelper.NewSpanId();
        var sqlSpanId = W3cTraceHelper.NewSpanId();
        var httpSpanId = W3cTraceHelper.NewSpanId();
        var t0 = DateTimeOffset.UtcNow.AddSeconds(-1);

        var batch = new IngestBatchRequest(
            AppVersion: "2.0.0",
            Host: new IngestHostDescriptor("nas-01", "inst-1", HostRole.DotNetApi, "Linux", "X64"),
            Requests:
            [
                new IngestInboundRequestItem(
                    TraceId: traceId,
                    SpanId: apiSpanId,
                    ParentSpanId: browserSpanId,
                    Timestamp: t0.AddMilliseconds(25),
                    Method: "POST",
                    RouteTemplate: "/api/auth/.env",
                    Path: "/api/auth/.env",
                    QueryString: "?token=raw-secret-token",
                    StatusCode: 401,
                    DurationMs: 120.5,
                    ClientIp: "198.51.100.77",
                    UserAgent: "sqlmap/1.7",
                    RequestHeadersJson: """{"Authorization":"Bearer secret-jwt","X-Custom":"ok"}""",
                    RequestContentType: "application/json",
                    RequestBody: """{"username":"alice","password":"my-secret-password"}""",
                    ResponseContentType: "application/json",
                    ResponseBody: """{"detail":"Invalid","clientSecret":"top-secret"}"""
                ),
            ],
            Spans:
            [
                new IngestDependencySpanItem(
                    TraceId: traceId,
                    SpanId: browserSpanId,
                    ParentSpanId: null,
                    SpanKind: DependencySpanKind.BrowserHttp,
                    Target: "api.wherehouse",
                    OperationName: "POST /api/auth/.env",
                    DurationMs: 165,
                    StatusCode: 401,
                    Success: false,
                    Timestamp: t0
                ),
                new IngestDependencySpanItem(
                    TraceId: traceId,
                    SpanId: sqlSpanId,
                    ParentSpanId: apiSpanId,
                    SpanKind: DependencySpanKind.EfCoreSql,
                    Target: "WhereHouseDb",
                    OperationName: "SELECT * FROM Users WHERE Email = @p0",
                    DurationMs: 14.2,
                    Success: true,
                    MetadataJson: """{"command":"SELECT * FROM Users"}""",
                    Timestamp: t0.AddMilliseconds(40)
                ),
                new IngestDependencySpanItem(
                    TraceId: traceId,
                    SpanId: httpSpanId,
                    ParentSpanId: apiSpanId,
                    SpanKind: DependencySpanKind.HttpClient,
                    Target: "oidc.example",
                    OperationName: "GET /userinfo",
                    DurationMs: 32.0,
                    StatusCode: 200,
                    Success: true,
                    Timestamp: t0.AddMilliseconds(60)
                ),
            ],
            Logs:
            [
                new IngestLogEntryItem(
                    TelemetrySourceRole.DotNetApi,
                    TelemetryLogLevel.Warning,
                    "AuthController",
                    "Authentication probe detected",
                    TraceId: traceId,
                    SpanId: apiSpanId,
                    Timestamp: t0.AddMilliseconds(50)
                ),
            ]
        );

        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(batch),
        };
        ingestReq.Headers.Add("X-Lenser-Key", backendKey.PlaintextKey);
        var ingestResp = await _client.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        var requestsPage = await _client.GetFromJsonAsync<PagedResultDto<InboundRequestSummaryDto>>(
            $"/api/telemetry/requests?applicationId={app.Id}&threatOnly=true"
        );
        Assert.IsNotNull(requestsPage);
        Assert.AreEqual(1, requestsPage.TotalCount);
        var reqSummary = requestsPage.Items[0];
        Assert.IsTrue(reqSummary.ThreatTags.HasFlag(ThreatTagFlags.DotEnvProbe));
        Assert.IsTrue(reqSummary.ThreatTags.HasFlag(ThreatTagFlags.ScannerUserAgent));
        Assert.IsTrue(reqSummary.ThreatTags.HasFlag(ThreatTagFlags.AuthFailure));

        var reqDetail = await _client.GetFromJsonAsync<InboundRequestDetailDto>(
            $"/api/telemetry/requests/{reqSummary.Id}"
        );
        Assert.IsNotNull(reqDetail);
        Assert.IsFalse(
            reqDetail.RequestHeadersJson!.Contains("secret-jwt", StringComparison.Ordinal)
        );
        Assert.IsFalse(
            reqDetail.RequestBody!.Contains("my-secret-password", StringComparison.Ordinal)
        );
        Assert.IsFalse(reqDetail.ResponseBody!.Contains("top-secret", StringComparison.Ordinal));
        Assert.IsFalse(
            reqDetail.QueryString!.Contains("raw-secret-token", StringComparison.Ordinal)
        );
        StringAssert.Contains(reqDetail.RequestBody, "[REDACTED]");

        var waterfall = await _client.GetFromJsonAsync<TraceWaterfallDto>(
            $"/api/telemetry/traces/{traceId}"
        );
        Assert.IsNotNull(waterfall);
        Assert.AreEqual(4, waterfall.SpanCount);
        Assert.HasCount(1, waterfall.Logs);
        Assert.AreEqual(0, waterfall.Nodes[0].Depth); // BrowserHttp root
        Assert.AreEqual(1, waterfall.Nodes[1].Depth); // InboundRequest child
        Assert.AreEqual(2, waterfall.Nodes[2].Depth); // SQL child
        Assert.AreEqual(2, waterfall.Nodes[3].Depth); // HttpClient child
    }

    [TestMethod]
    public async Task SelfMonitoring_CapturesApiTrafficWithoutIngestRecursion()
    {
        await RegisterAndAuthorizeAsync();

        var apps = await _client.GetFromJsonAsync<List<ApplicationDto>>("/api/applications");
        var selfApp = apps!.Single(a => a.IsSystemSelfMonitor);

        // Flush self-monitor buffer deterministically
        var shipper = _factory.Services.GetRequiredService<LenserBatchShipperService>();
        await shipper.FlushNowAsync();

        var selfReqsBeforeIngest = await _client.GetFromJsonAsync<
            PagedResultDto<InboundRequestSummaryDto>
        >($"/api/telemetry/requests?applicationId={selfApp.Id}");
        Assert.IsNotNull(selfReqsBeforeIngest);
        Assert.IsGreaterThan(0, selfReqsBeforeIngest.TotalCount);
        Assert.IsTrue(
            selfReqsBeforeIngest.Items.Any(r => r.Path == "/api/applications"),
            "Self-monitoring should capture /api/applications traffic."
        );
        Assert.IsFalse(
            selfReqsBeforeIngest.Items.Any(r =>
                r.Path.StartsWith("/api/ingest", StringComparison.OrdinalIgnoreCase)
            ),
            "Anti-recursion must exclude /api/ingest."
        );

        // Create an app/key and post an ingestion batch; /api/ingest must not leak orphan DependencySpans under self-monitor
        var otherAppResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Other App", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, otherAppResp.StatusCode);
        var otherApp = await otherAppResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(otherApp);

        var otherKeyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{otherApp.Id}/keys",
            new CreateIngestionKeyRequest("Other Key")
        );
        Assert.AreEqual(HttpStatusCode.Created, otherKeyResp.StatusCode);
        var otherKey = await otherKeyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(otherKey);

        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            DateTimeOffset.UtcNow,
                            "GET",
                            "/api/ping",
                            "/api/ping",
                            null,
                            200,
                            3.2
                        ),
                    ]
                )
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", otherKey.PlaintextKey);
        var ingestResp = await _client.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        await shipper.FlushNowAsync();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var orphanSelfSpans = await db
            .DependencySpans.AsNoTracking()
            .Where(s =>
                s.ApplicationId == selfApp.Id
                && !db.InboundRequestEvents.Any(r => r.TraceId == s.TraceId)
            )
            .ToListAsync();
        Assert.HasCount(
            0,
            orphanSelfSpans,
            "Self-monitoring must not leak orphan DependencySpans for excluded routes like /api/ingest."
        );
    }

    [TestMethod]
    public async Task SearchTraces_ReturnsInboundAndSpanOnlyTraces_ComputesSpanOnlyDuration_AndAppliesCandidateFloor()
    {
        await RegisterAndAuthorizeAsync();

        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Trace Search App", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Trace Search Key")
        );
        Assert.AreEqual(HttpStatusCode.Created, keyResp.StatusCode);
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var now = DateTimeOffset.UtcNow;
        var requests = Enumerable
            .Range(0, 26)
            .Select(i => new IngestInboundRequestItem(
                TraceId: W3cTraceHelper.NewTraceId(),
                SpanId: W3cTraceHelper.NewSpanId(),
                ParentSpanId: null,
                Timestamp: now.AddSeconds(-10 - (i * 30)),
                Method: "GET",
                RouteTemplate: $"/api/work/{i}",
                Path: $"/api/work/{i}",
                QueryString: null,
                StatusCode: 200,
                DurationMs: 10.0 + i
            ))
            .ToList();

        var inboundWithSpansTraceId = requests[0].TraceId!;
        var inboundRootSpanId = requests[0].SpanId!;
        var recentOrphanTraceId = W3cTraceHelper.NewTraceId();
        var oldOrphanTraceId = W3cTraceHelper.NewTraceId();

        var batch = new IngestBatchRequest(
            Requests: requests,
            Spans:
            [
                // Attached to an inbound request -> must NOT duplicate as a span-only trace
                new IngestDependencySpanItem(
                    inboundWithSpansTraceId,
                    W3cTraceHelper.NewSpanId(),
                    inboundRootSpanId,
                    DependencySpanKind.EfCoreSql,
                    "LenserDb",
                    "SELECT 1",
                    4.5,
                    Success: true,
                    Timestamp: now.AddSeconds(-9)
                ),
                // Recent span-only trace (newer than the 25th inbound trace -> returned on page 1)
                new IngestDependencySpanItem(
                    recentOrphanTraceId,
                    W3cTraceHelper.NewSpanId(),
                    null,
                    DependencySpanKind.HttpClient,
                    "jobs.internal",
                    "POST /run-recent",
                    15.5,
                    200,
                    true,
                    Timestamp: now.AddSeconds(-5)
                ),
                new IngestDependencySpanItem(
                    recentOrphanTraceId,
                    W3cTraceHelper.NewSpanId(),
                    null,
                    DependencySpanKind.EfCoreSql,
                    "LenserDb",
                    "UPDATE Jobs SET State = 1",
                    42.75,
                    null,
                    true,
                    Timestamp: now.AddSeconds(-4)
                ),
                // Older span-only trace within window -> counted in TotalCount and returned on page 2
                new IngestDependencySpanItem(
                    oldOrphanTraceId,
                    W3cTraceHelper.NewSpanId(),
                    null,
                    DependencySpanKind.EfCoreSql,
                    "LenserDb",
                    "DELETE FROM ExpiredTokens",
                    9.25,
                    null,
                    true,
                    Timestamp: now.AddHours(-2)
                ),
            ]
        );

        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(batch),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await _client.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        var from = Uri.EscapeDataString(now.AddHours(-4).ToString("O"));
        var to = Uri.EscapeDataString(now.AddMinutes(1).ToString("O"));

        var page1 = await _client.GetFromJsonAsync<PagedResultDto<TraceSummaryDto>>(
            $"/api/telemetry/traces?applicationId={app.Id}&from={from}&to={to}&page=1&pageSize=25"
        );
        Assert.IsNotNull(page1);
        Assert.AreEqual(28, page1.TotalCount);
        Assert.HasCount(25, page1.Items);

        var recentOrphanSummary = page1.Items.SingleOrDefault(t =>
            t.TraceId == recentOrphanTraceId
        );
        Assert.IsNotNull(recentOrphanSummary);
        Assert.AreEqual(42.75, recentOrphanSummary.TotalDurationMs);
        Assert.AreEqual(2, recentOrphanSummary.SpanCount);
        Assert.IsNull(recentOrphanSummary.Method);
        Assert.AreEqual(1, page1.Items.Count(t => t.TraceId == inboundWithSpansTraceId));

        var page2 = await _client.GetFromJsonAsync<PagedResultDto<TraceSummaryDto>>(
            $"/api/telemetry/traces?applicationId={app.Id}&from={from}&to={to}&page=2&pageSize=25"
        );
        Assert.IsNotNull(page2);
        Assert.HasCount(3, page2.Items);
        var oldOrphanSummary = page2.Items.SingleOrDefault(t => t.TraceId == oldOrphanTraceId);
        Assert.IsNotNull(oldOrphanSummary);
        Assert.AreEqual(9.25, oldOrphanSummary.TotalDurationMs);
    }

    [TestMethod]
    public async Task DashboardRefreshSignal_SetsAffectsBadgeCountsOnlyForExceptionsAndIssueChanges()
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        var regResp = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest($"sig_{id}@example.com", $"sig_{id}", "Password123!")
        );
        Assert.AreEqual(HttpStatusCode.OK, regResp.StatusCode);
        var auth = await regResp.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );

        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Signal Filter App", ApplicationEnvironment.Production)
        );
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Signal Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var negotiateResp = await _client.PostAsync(
            "/api/hubs/telemetry/negotiate?negotiateVersion=1",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, negotiateResp.StatusCode);
        using var negDoc = JsonDocument.Parse(await negotiateResp.Content.ReadAsStringAsync());
        var connectionToken = negDoc.RootElement.GetProperty("connectionToken").GetString()!;

        var wsClient = _factory.Server.CreateWebSocketClient();
        var wsUri = new Uri(
            _factory.Server.BaseAddress,
            $"/api/hubs/telemetry?id={Uri.EscapeDataString(connectionToken)}&access_token={Uri.EscapeDataString(auth.Token)}"
        );
        using var ws = await wsClient.ConnectAsync(wsUri, CancellationToken.None);

        await ws.SendAsync(
            Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e"),
            WebSocketMessageType.Text,
            true,
            CancellationToken.None
        );
        var ackBuf = new byte[1024];
        _ = await ws.ReceiveAsync(ackBuf, CancellationToken.None);

        async Task<bool> ReadNextDashboardSignalAffectsBadgeCountsAsync(CancellationToken ct)
        {
            var buf = new byte[16384];
            var sb = new StringBuilder();
            while (!ct.IsCancellationRequested)
            {
                var r = await ws.ReceiveAsync(buf, ct);
                sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                var frames = sb.ToString().Split('\u001e');
                for (var i = 0; i < frames.Length - 1; i++)
                {
                    if (
                        !frames[i]
                            .Contains("ReceiveDashboardRefreshSignal", StringComparison.Ordinal)
                    )
                    {
                        continue;
                    }

                    using var doc = JsonDocument.Parse(frames[i]);
                    var arg = doc.RootElement.GetProperty("arguments")[0];
                    if (
                        arg.TryGetProperty("applicationId", out var appProp)
                        && appProp.ValueKind == JsonValueKind.String
                        && appProp.GetGuid() == app.Id
                    )
                    {
                        return arg.TryGetProperty("affectsBadgeCounts", out var badgeProp)
                            && badgeProp.GetBoolean();
                    }
                }

                sb.Clear();
                sb.Append(frames[^1]);
            }

            throw new TimeoutException("Did not receive ReceiveDashboardRefreshSignal in time.");
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // 1. Plain inbound request batch -> affectsBadgeCounts must be false
        var reqBatch = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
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
                            2.1
                        ),
                    ]
                )
            ),
        };
        reqBatch.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        Assert.AreEqual(HttpStatusCode.Accepted, (await _client.SendAsync(reqBatch)).StatusCode);
        Assert.IsFalse(await ReadNextDashboardSignalAffectsBadgeCountsAsync(cts.Token));

        // 2. Exception batch -> affectsBadgeCounts must be true
        var exBatch = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    Exceptions:
                    [
                        new IngestExceptionItem(
                            "InvalidOperationException",
                            "Signal badge test failure",
                            "at App.SignalTest.Run() in SignalTest.cs:line 10",
                            Timestamp: DateTimeOffset.UtcNow
                        ),
                    ]
                )
            ),
        };
        exBatch.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        Assert.AreEqual(HttpStatusCode.Accepted, (await _client.SendAsync(exBatch)).StatusCode);
        Assert.IsTrue(await ReadNextDashboardSignalAffectsBadgeCountsAsync(cts.Token));

        // 3. Issue status update -> affectsBadgeCounts must be true
        var issues = await _client.GetFromJsonAsync<PagedResultDto<ExceptionIssueSummaryDto>>(
            $"/api/issues?applicationId={app.Id}"
        );
        Assert.IsNotNull(issues);
        Assert.HasCount(1, issues.Items);
        var updateResp = await _client.PutAsJsonAsync(
            $"/api/issues/{issues.Items[0].Id}/status",
            new UpdateIssueStatusRequest(ExceptionIssueStatus.Resolved, "1.12.1")
        );
        Assert.AreEqual(HttpStatusCode.OK, updateResp.StatusCode);
        Assert.IsTrue(await ReadNextDashboardSignalAffectsBadgeCountsAsync(cts.Token));

        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", CancellationToken.None);
    }

    private async Task RegisterAndAuthorizeAsync()
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        var resp = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest($"u_{id}@example.com", $"user_{id}", "Password123!")
        );
        Assert.AreEqual(HttpStatusCode.OK, resp.StatusCode);
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
    }
}
