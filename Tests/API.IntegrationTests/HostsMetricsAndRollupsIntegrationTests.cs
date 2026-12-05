using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Hosts;
using App.Core.Ingestion;
using App.Core.Observability;
using App.Core.Retention;
using App.Core.Telemetry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TylerSmart.Lenser.Agent;
using TylerSmart.Lenser.Protocol;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class HostsMetricsAndRollupsIntegrationTests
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
    public async Task AgentRunner_HostsController_TimeSeriesRollups_GlobalSearch_And_Retention_WorkEndToEnd()
    {
        await RegisterAndAuthorizeAsync("hosttester@example.com", "hosttester", "Password123!");

        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Inference Cluster", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Agent Key")
        );
        var createdKey = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(createdKey);

        // 1. Run standalone Lenser.Agent RunOnceAsync with mocked nvidia-smi GPU output
        var agentOptions = AgentOptions.Parse([
            "--endpoint",
            _client.BaseAddress!.ToString().TrimEnd('/'),
            "--key",
            createdKey.PlaintextKey,
            "--host-name",
            "gpu-ollama-box",
            "--instance-id",
            "agent-gpu-01",
            "--once",
        ]);
        var sampler = new LenserHardwareSampler(nvidiaSmiRunner: _ =>
            Task.FromResult<string?>("0, NVIDIA GeForce RTX 4090, 77, 16384, 24564, 65, 310.2")
        );
        var agentOk = await AgentRunner.RunOnceAsync(agentOptions, _client, sampler);
        Assert.IsTrue(agentOk);

        // 2. Verify HostsController list & detail
        var hosts = await _client.GetFromJsonAsync<List<HostNodeSummaryDto>>(
            $"/api/hosts?applicationId={app.Id}&role=1&onlineOnly=true"
        );
        Assert.IsNotNull(hosts);
        Assert.HasCount(1, hosts);
        Assert.AreEqual("gpu-ollama-box", hosts[0].HostName);
        Assert.AreEqual(1, hosts[0].GpuCount);
        Assert.AreEqual(77.0, hosts[0].MaxGpuUtilizationPercent);

        var detail = await _client.GetFromJsonAsync<HostNodeDetailDto>(
            $"/api/hosts/{hosts[0].Id}?windowMinutes=60"
        );
        Assert.IsNotNull(detail);
        Assert.HasCount(1, detail.Gpus);
        Assert.AreEqual("NVIDIA GeForce RTX 4090", detail.Gpus[0].Name);
        Assert.IsGreaterThanOrEqualTo(1, detail.RecentMetrics.Count);

        // 3. Ingest HTTP requests + Web Vitals and expired historical metrics sample (-25d)
        var traceId = W3cTraceHelper.NewTraceId();
        var oldMetricReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            traceId,
                            W3cTraceHelper.NewSpanId(),
                            null,
                            DateTimeOffset.UtcNow,
                            "POST",
                            "/api/infer",
                            "/api/infer",
                            null,
                            200,
                            120.5,
                            ClientIp: "10.1.2.3"
                        ),
                    ],
                    WebVitals: [new IngestWebVitalsItem(1250, 80, 0.02, "/dashboard")],
                    Metrics:
                    [
                        new IngestMetricSampleItem(
                            Timestamp: DateTimeOffset.UtcNow.AddDays(-25),
                            CpuPercent: 55,
                            RamUsedMb: 2048,
                            RamTotalMb: 8192,
                            RamPercent: 25
                        ),
                    ]
                )
            ),
        };
        oldMetricReq.Headers.Add("X-Lenser-Key", createdKey.PlaintextKey);
        var ingestResp = await _client.SendAsync(oldMetricReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        // 4. Query /api/telemetry/timeseries and /api/telemetry/search
        var series = await _client.GetFromJsonAsync<TelemetryTimeSeriesDto>(
            $"/api/telemetry/timeseries?applicationId={app.Id}&windowMinutes=60"
        );
        Assert.IsNotNull(series);
        Assert.IsTrue(series.Points.Any(p => p.RequestCount >= 1));
        Assert.IsTrue(series.Points.Any(p => p.AvgLcpMs is > 1000));

        var searchRes = await _client.GetFromJsonAsync<GlobalSearchResultDto>(
            "/api/telemetry/search?q=gpu-ollama-box"
        );
        Assert.IsNotNull(searchRes);
        Assert.IsTrue(searchRes.Hits.Any(h => h.Kind == "Host" && h.Title == "gpu-ollama-box"));

        // 5. Retention purge removes the 25-day-old MetricSample cleanly
        var purgeResp = await _client.PostAsync("/api/retention/purge", null);
        Assert.AreEqual(HttpStatusCode.OK, purgeResp.StatusCode);
        var purgeResult = await purgeResp.Content.ReadFromJsonAsync<RetentionPurgeResultDto>();
        Assert.IsNotNull(purgeResult);
        Assert.IsGreaterThanOrEqualTo(1L, purgeResult.TotalDeleted);

        // 6. Delete host
        var delResp = await _client.DeleteAsync($"/api/hosts/{hosts[0].Id}");
        Assert.AreEqual(HttpStatusCode.NoContent, delResp.StatusCode);
    }

    [TestMethod]
    public async Task SignalRLiveTailHub_RequiresAuth_AndBroadcastsIngestedBatchesInRealTime()
    {
        // 1. Unauthenticated negotiate returns 401
        var unauthResp = await _client.PostAsync(
            "/api/hubs/telemetry/negotiate?negotiateVersion=1",
            null
        );
        Assert.AreEqual(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

        // 2. Register & authenticate
        var auth = await RegisterAndAuthorizeAsync(
            "signalr@example.com",
            "signalr",
            "Password123!"
        );
        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("SignalR App", ApplicationEnvironment.Development)
        );
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("SignalR Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        // 3. Negotiate SignalR connection & connect over TestServer WebSocket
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

        // Perform SignalR JSON hub handshake
        var handshakeBytes = Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e");
        await ws.SendAsync(handshakeBytes, WebSocketMessageType.Text, true, CancellationToken.None);

        var ackBuf = new byte[1024];
        var ackRecv = await ws.ReceiveAsync(ackBuf, CancellationToken.None);
        var ackStr = Encoding.UTF8.GetString(ackBuf, 0, ackRecv.Count);
        StringAssert.Contains(ackStr, "{}");

        // 4. Ingest a batch and read streamed ReceiveTelemetryBatch message
        var traceId = W3cTraceHelper.NewTraceId();
        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    Logs:
                    [
                        new IngestLogEntryItem(
                            TelemetrySourceRole.DotNetApi,
                            TelemetryLogLevel.Information,
                            "StreamTest",
                            "SignalR live message arrived",
                            TraceId: traceId
                        ),
                    ]
                )
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await _client.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var msgBuf = new byte[16384];
        var sb = new StringBuilder();
        while (!readCts.IsCancellationRequested)
        {
            var r = await ws.ReceiveAsync(msgBuf, readCts.Token);
            sb.Append(Encoding.UTF8.GetString(msgBuf, 0, r.Count));
            if (sb.ToString().Contains("SignalR live message arrived", StringComparison.Ordinal))
            {
                break;
            }
        }

        StringAssert.Contains(sb.ToString(), "ReceiveTelemetryBatch");
        StringAssert.Contains(sb.ToString(), "SignalR live message arrived");
        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", CancellationToken.None);
    }

    private async Task<AuthResponse> RegisterAndAuthorizeAsync(
        string email,
        string username,
        string password
    )
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, password)
        );
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }
}
