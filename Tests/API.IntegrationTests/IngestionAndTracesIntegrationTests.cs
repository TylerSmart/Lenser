using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Common;
using App.Core.Ingestion;
using App.Core.Observability;
using App.Core.Telemetry;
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
