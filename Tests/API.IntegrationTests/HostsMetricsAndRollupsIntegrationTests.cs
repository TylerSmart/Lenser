using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Common;
using App.Core.Hosts;
using App.Core.Ingestion;
using App.Core.Issues;
using App.Core.Observability;
using App.Core.Retention;
using App.Core.Security;
using App.Core.Telemetry;
using App.Data;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TylerSmart.Lenser.Agent;
using TylerSmart.Lenser.AspNetCore;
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

        using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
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

    [TestMethod]
    public async Task TelemetryHub_EmitsDashboardRefreshSignalAndReturnsLiveSnapshot()
    {
        var auth = await RegisterAndAuthorizeAsync(
            "dashsignalr@example.com",
            "dashsignalr",
            "Password123!"
        );
        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Live Dash App", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Live Dash Key")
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

        var handshakeBytes = Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e");
        await ws.SendAsync(handshakeBytes, WebSocketMessageType.Text, true, CancellationToken.None);
        var ackBuf = new byte[1024];
        var ackRecv = await ws.ReceiveAsync(ackBuf, CancellationToken.None);
        StringAssert.Contains(Encoding.UTF8.GetString(ackBuf, 0, ackRecv.Count), "{}");

        // Ingest request, metric sample, and Web Vitals -> must emit ReceiveDashboardRefreshSignal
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
                            "/api/orders",
                            "/api/orders",
                            null,
                            200,
                            35.5
                        ),
                    ],
                    WebVitals: [new IngestWebVitalsItem(910, 28, 0.01, "/dashboard")],
                    Metrics:
                    [
                        new IngestMetricSampleItem(
                            DateTimeOffset.UtcNow,
                            44.0,
                            12.0,
                            2048,
                            8192,
                            25.0
                        ),
                    ]
                )
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await _client.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var msgBuf = new byte[16384];
        var sb = new StringBuilder();
        while (!readCts.IsCancellationRequested)
        {
            var r = await ws.ReceiveAsync(msgBuf, readCts.Token);
            sb.Append(Encoding.UTF8.GetString(msgBuf, 0, r.Count));
            if (
                sb.ToString().Contains("ReceiveDashboardRefreshSignal", StringComparison.Ordinal)
                && sb.ToString().Contains(app.Id.ToString(), StringComparison.OrdinalIgnoreCase)
            )
            {
                break;
            }
        }

        StringAssert.Contains(sb.ToString(), "ReceiveDashboardRefreshSignal");

        // Invoke GetDashboardSnapshot over SignalR WebSocket
        var invokeJson = JsonSerializer.Serialize(
            new
            {
                type = 1,
                invocationId = "snap-1",
                target = "GetDashboardSnapshot",
                arguments = new object?[] { new[] { app.Id }, null, 60, null },
            }
        );
        var invokeBytes = Encoding.UTF8.GetBytes(invokeJson + "\u001e");
        await ws.SendAsync(invokeBytes, WebSocketMessageType.Text, true, CancellationToken.None);

        string? completionFrame = null;
        var snapSb = new StringBuilder();
        while (!readCts.IsCancellationRequested)
        {
            var r = await ws.ReceiveAsync(msgBuf, readCts.Token);
            snapSb.Append(Encoding.UTF8.GetString(msgBuf, 0, r.Count));
            var parts = snapSb.ToString().Split('\u001e');
            completionFrame = parts
                .Take(parts.Length - 1)
                .FirstOrDefault(f =>
                    f.Contains("\"invocationId\":\"snap-1\"", StringComparison.Ordinal)
                );
            if (completionFrame is not null)
            {
                break;
            }
        }

        Assert.IsNotNull(completionFrame);
        using var completionDoc = JsonDocument.Parse(completionFrame);
        var result = completionDoc.RootElement.GetProperty("result");
        Assert.AreEqual(1, result.GetProperty("overview").GetProperty("totalRequests").GetInt64());
        Assert.IsGreaterThanOrEqualTo(
            1,
            result.GetProperty("timeSeries").GetProperty("points").GetArrayLength()
        );

        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", CancellationToken.None);
    }

    [TestMethod]
    public async Task HostIdentity_RestartsReuseSingleNode_MultiAppSameHostIsolated_DockerHexNormalized_AndPruneOfflineWorks()
    {
        // 1. SDK host identity resolution is deterministic across restarts & normalizes 12-hex Docker IDs
        var (host1, inst1) = LenserBatchShipperService.ResolveHostIdentity(
            new LenserOptions(),
            _ => null,
            machineName: "DEV-WORKSTATION",
            isContainer: false
        );
        var (host2, inst2) = LenserBatchShipperService.ResolveHostIdentity(
            new LenserOptions(),
            _ => null,
            machineName: "DEV-WORKSTATION",
            isContainer: false
        );
        Assert.AreEqual("DEV-WORKSTATION", host1);
        Assert.AreEqual("dotnet-api", inst1);
        Assert.AreEqual(host1, host2);
        Assert.AreEqual(inst1, inst2);

        var (dockerHostA, dockerInstA) = LenserBatchShipperService.ResolveHostIdentity(
            new LenserOptions(),
            _ => null,
            machineName: "3f8a91c2b4e0",
            isContainer: true
        );
        var (dockerHostB, _) = LenserBatchShipperService.ResolveHostIdentity(
            new LenserOptions(),
            _ => null,
            machineName: "9c02d71a88bb",
            isContainer: true
        );
        Assert.AreEqual("docker-container", dockerHostA);
        Assert.AreEqual(dockerHostA, dockerHostB);
        Assert.AreEqual("dotnet-api", dockerInstA);

        await RegisterAndAuthorizeAsync("hostid@example.com", "hostid", "Password123!");

        // 2. Two apps on the SAME TrueNAS host stay isolated as separate DotNetApi nodes and reuse across restarts
        var app1Resp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("WhereHouse", ApplicationEnvironment.Production)
        );
        var app1 = await app1Resp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app1);
        var key1Resp = await _client.PostAsJsonAsync(
            $"/api/applications/{app1.Id}/keys",
            new CreateIngestionKeyRequest("WhereHouse Key")
        );
        var key1 = await key1Resp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key1);

        var app2Resp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("LocalRoast", ApplicationEnvironment.Production)
        );
        var app2 = await app2Resp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app2);
        var key2Resp = await _client.PostAsJsonAsync(
            $"/api/applications/{app2.Id}/keys",
            new CreateIngestionKeyRequest("LocalRoast Key")
        );
        var key2 = await key2Resp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key2);

        await SendHostHeartbeatAsync(key1.PlaintextKey, "truenas-scale", "dotnet-api");
        await SendHostHeartbeatAsync(key2.PlaintextKey, "truenas-scale", "dotnet-api");
        await SendHostHeartbeatAsync(key1.PlaintextKey, "truenas-scale", "dotnet-api");
        await SendHostHeartbeatAsync(key2.PlaintextKey, "truenas-scale", "dotnet-api");

        var app1Hosts = await _client.GetFromJsonAsync<List<HostNodeSummaryDto>>(
            $"/api/hosts?applicationId={app1.Id}"
        );
        var app2Hosts = await _client.GetFromJsonAsync<List<HostNodeSummaryDto>>(
            $"/api/hosts?applicationId={app2.Id}"
        );
        Assert.IsNotNull(app1Hosts);
        Assert.IsNotNull(app2Hosts);
        Assert.HasCount(1, app1Hosts);
        Assert.HasCount(1, app2Hosts);
        Assert.AreEqual("wherehouse:dotnet-api", app1Hosts[0].InstanceId);
        Assert.AreEqual("localroast:dotnet-api", app2Hosts[0].InstanceId);

        // 3. Container recreate with ephemeral hex container hostnames reuses a single node
        await SendHostHeartbeatAsync(key1.PlaintextKey, "3f8a91c2b4e0", "dotnet-api");
        await SendHostHeartbeatAsync(key1.PlaintextKey, "9c02d71a88bb", "dotnet-api");

        app1Hosts = await _client.GetFromJsonAsync<List<HostNodeSummaryDto>>(
            $"/api/hosts?applicationId={app1.Id}"
        );
        Assert.IsNotNull(app1Hosts);
        Assert.HasCount(2, app1Hosts); // truenas-scale + single wherehouse-container
        Assert.IsTrue(app1Hosts.Any(h => h.HostName == "wherehouse-container"));

        // 4. Prune offline hosts removes stale offline hosts while preserving online hosts
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.HostNodes.Add(
                new HostNode
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = app1.Id,
                    HostName = "stale-dev-laptop",
                    InstanceId = "stale-random-1",
                    Role = HostRole.DotNetApi,
                    LastHeartbeatAt = DateTimeOffset.UtcNow.AddHours(-3),
                    IsOnline = false,
                }
            );
            await db.SaveChangesAsync();
        }

        var pruneResp = await _client.PostAsync(
            $"/api/hosts/prune-offline?applicationId={app1.Id}",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, pruneResp.StatusCode);
        var pruneResult = await pruneResp.Content.ReadFromJsonAsync<HostPruneResultDto>();
        Assert.IsNotNull(pruneResult);
        Assert.AreEqual(1, pruneResult.DeletedCount);

        app1Hosts = await _client.GetFromJsonAsync<List<HostNodeSummaryDto>>(
            $"/api/hosts?applicationId={app1.Id}"
        );
        Assert.IsNotNull(app1Hosts);
        Assert.HasCount(2, app1Hosts);
        Assert.IsFalse(app1Hosts.Any(h => h.HostName == "stale-dev-laptop"));
    }

    private async Task SendHostHeartbeatAsync(
        string ingestionKey,
        string hostName,
        string instanceId
    )
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    Host: new IngestHostDescriptor(
                        HostName: hostName,
                        InstanceId: instanceId,
                        Role: HostRole.DotNetApi,
                        OsDescription: "Linux",
                        Architecture: "X64"
                    ),
                    Metrics:
                    [
                        new IngestMetricSampleItem(
                            Timestamp: DateTimeOffset.UtcNow,
                            CpuPercent: 22.5,
                            RamUsedMb: 512,
                            RamTotalMb: 4096,
                            RamPercent: 12.5
                        ),
                    ]
                )
            ),
        };
        req.Headers.Add("X-Lenser-Key", ingestionKey);
        var resp = await _client.SendAsync(req);
        Assert.AreEqual(HttpStatusCode.Accepted, resp.StatusCode);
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

    [TestMethod]
    public async Task MultiApplicationFilter_ScopesTelemetryIssuesHostsSecurityAndAlarms()
    {
        await RegisterAndAuthorizeAsync("multiapp@lenser.local", "multiapp", "LenserTest123!");

        var apps = new List<(ApplicationDto App, string Key)>();
        for (var i = 1; i <= 3; i++)
        {
            var createAppResp = await _client.PostAsJsonAsync(
                "/api/applications",
                new CreateApplicationRequest($"MultiApp {i}", ApplicationEnvironment.Production)
            );
            Assert.AreEqual(HttpStatusCode.Created, createAppResp.StatusCode);
            var createdApp = await createAppResp.Content.ReadFromJsonAsync<ApplicationDto>();
            Assert.IsNotNull(createdApp);

            var createKeyResp = await _client.PostAsJsonAsync(
                $"/api/applications/{createdApp.Id}/keys",
                new CreateIngestionKeyRequest($"Key {i}")
            );
            Assert.AreEqual(HttpStatusCode.Created, createKeyResp.StatusCode);
            var createdKey =
                await createKeyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
            Assert.IsNotNull(createdKey);

            apps.Add((createdApp, createdKey.PlaintextKey));

            var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
            {
                Content = JsonContent.Create(
                    new IngestBatchRequest(
                        Host: new IngestHostDescriptor(
                            HostName: $"multi-host-{i}",
                            InstanceId: $"multi-inst-{i}",
                            Role: HostRole.DotNetApi,
                            OsDescription: "Linux",
                            Architecture: "X64"
                        ),
                        Requests:
                        [
                            new IngestInboundRequestItem(
                                TraceId: $"trace-multi-{i}-0001",
                                SpanId: $"span-multi-{i}-0001",
                                ParentSpanId: null,
                                Timestamp: DateTimeOffset.UtcNow,
                                Method: "GET",
                                RouteTemplate: $"/api/multi/{i}",
                                Path: $"/api/multi/{i}/boom",
                                QueryString: null,
                                StatusCode: 500,
                                DurationMs: 42.0,
                                ClientIp: $"198.51.100.{10 + i}",
                                ThreatTags: ThreatTagFlags.DotEnvProbe
                            ),
                        ],
                        Exceptions:
                        [
                            new IngestExceptionItem(
                                ExceptionType: "System.InvalidOperationException",
                                Message: $"Boom App {i}",
                                TraceId: $"trace-multi-{i}-0001",
                                RequestPath: $"/api/multi/{i}/boom",
                                Timestamp: DateTimeOffset.UtcNow
                            ),
                        ],
                        Metrics:
                        [
                            new IngestMetricSampleItem(
                                Timestamp: DateTimeOffset.UtcNow,
                                CpuPercent: 30.0 + i,
                                RamUsedMb: 512,
                                RamTotalMb: 4096,
                                RamPercent: 12.5
                            ),
                        ]
                    )
                ),
            };
            ingestReq.Headers.Add("X-Lenser-Key", createdKey.PlaintextKey);
            var ingestResp = await _client.SendAsync(ingestReq);
            Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

            var ruleResp = await _client.PostAsJsonAsync(
                "/api/alarms/rules",
                new CreateAlarmRuleRequest(
                    Name: $"Error Spike App {i}",
                    RuleType: AlarmRuleType.Http5xxSpike,
                    Severity: AlarmSeverity.Critical,
                    ThresholdValue: 0.5,
                    WindowMinutes: 60,
                    CooldownMinutes: 5,
                    ApplicationId: createdApp.Id
                )
            );
            Assert.AreEqual(HttpStatusCode.Created, ruleResp.StatusCode);
        }

        var evalResp = await _client.PostAsync("/api/alarms/evaluate", null);
        Assert.AreEqual(HttpStatusCode.OK, evalResp.StatusCode);

        var app1 = apps[0].App;
        var app2 = apps[1].App;
        var app3 = apps[2].App;
        var query = $"applicationIds={app1.Id}&applicationIds={app2.Id}";

        var overview = await _client.GetFromJsonAsync<ObservabilityOverviewDto>(
            $"/api/telemetry/overview?{query}&windowMinutes=60"
        );
        Assert.IsNotNull(overview);
        Assert.AreEqual(2, overview.TotalApplications);
        Assert.AreEqual(2, overview.TotalRequests);
        CollectionAssert.AreEquivalent(
            new[] { app1.Id, app2.Id },
            overview.Applications.Select(a => a.Id).ToArray()
        );

        var timeSeries = await _client.GetFromJsonAsync<TelemetryTimeSeriesDto>(
            $"/api/telemetry/timeseries?{query}&windowMinutes=60"
        );
        Assert.IsNotNull(timeSeries);
        Assert.AreEqual(2, timeSeries.Points.Sum(p => p.RequestCount));

        var requests = await _client.GetFromJsonAsync<PagedResultDto<InboundRequestSummaryDto>>(
            $"/api/telemetry/requests?{query}"
        );
        Assert.IsNotNull(requests);
        Assert.AreEqual(2, requests.TotalCount);
        Assert.IsTrue(
            requests.Items.All(r => r.ApplicationId == app1.Id || r.ApplicationId == app2.Id)
        );
        Assert.IsFalse(requests.Items.Any(r => r.ApplicationId == app3.Id));

        var issues = await _client.GetFromJsonAsync<PagedResultDto<ExceptionIssueSummaryDto>>(
            $"/api/issues?{query}"
        );
        Assert.IsNotNull(issues);
        Assert.AreEqual(2, issues.TotalCount);
        Assert.IsTrue(
            issues.Items.All(i => i.ApplicationId == app1.Id || i.ApplicationId == app2.Id)
        );
        Assert.IsFalse(issues.Items.Any(i => i.ApplicationId == app3.Id));

        var hosts = await _client.GetFromJsonAsync<List<HostNodeSummaryDto>>($"/api/hosts?{query}");
        Assert.IsNotNull(hosts);
        Assert.HasCount(2, hosts);
        CollectionAssert.AreEquivalent(
            new[] { "multi-host-1", "multi-host-2" },
            hosts.Select(h => h.HostName).ToArray()
        );

        var radar = await _client.GetFromJsonAsync<SecurityRadarOverviewDto>(
            $"/api/security/radar?{query}&windowMinutes=60"
        );
        Assert.IsNotNull(radar);
        Assert.AreEqual(2, radar.TotalThreatEvents);
        Assert.IsFalse(radar.RecentThreatRequests.Any(r => r.ApplicationId == app3.Id));

        var incidents = await _client.GetFromJsonAsync<PagedResultDto<AlarmIncidentDto>>(
            $"/api/alarms/incidents?{query}"
        );
        Assert.IsNotNull(incidents);
        Assert.IsTrue(
            incidents.Items.Any(i => i.ApplicationId == app1.Id)
                && incidents.Items.Any(i => i.ApplicationId == app2.Id)
        );
        Assert.IsFalse(incidents.Items.Any(i => i.ApplicationId == app3.Id));
    }

    [TestMethod]
    public async Task TimeSeriesGranularity_Supports24HourWindowAt5MinuteIncrements()
    {
        await RegisterAndAuthorizeAsync("granularity@lenser.local", "granuser", "LenserTest123!");

        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("GranularitySvc", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Granularity Key")
        );
        Assert.AreEqual(HttpStatusCode.Created, keyResp.StatusCode);
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var now = DateTimeOffset.UtcNow;
        var offsetsMinutes = new[] { -18 * 60, -6 * 60, -25, -5 };
        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    Host: new IngestHostDescriptor(
                        HostName: "granularity-host",
                        InstanceId: "gran-inst-1",
                        Role: HostRole.DotNetApi
                    ),
                    Requests: offsetsMinutes
                        .Select(
                            (offset, idx) =>
                                new IngestInboundRequestItem(
                                    TraceId: $"trace-gran-{idx:0000}",
                                    SpanId: $"span-gran-{idx:0000}",
                                    ParentSpanId: null,
                                    Timestamp: now.AddMinutes(offset),
                                    Method: "GET",
                                    RouteTemplate: "/api/granularity",
                                    Path: "/api/granularity",
                                    QueryString: null,
                                    StatusCode: 200,
                                    DurationMs: 15.0 + idx
                                )
                        )
                        .ToList(),
                    Metrics: offsetsMinutes
                        .Select(
                            (offset, idx) =>
                                new IngestMetricSampleItem(
                                    Timestamp: now.AddMinutes(offset),
                                    CpuPercent: 20.0 + idx * 5,
                                    RamUsedMb: 1024,
                                    RamTotalMb: 4096,
                                    RamPercent: 25.0 + idx * 2
                                )
                        )
                        .ToList()
                )
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await _client.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        var series = await _client.GetFromJsonAsync<TelemetryTimeSeriesDto>(
            $"/api/telemetry/timeseries?applicationId={app.Id}&windowMinutes=1440&bucketMinutes=5"
        );
        Assert.IsNotNull(series);
        Assert.AreEqual(5, series.BucketMinutes);
        Assert.AreEqual(MetricRollupGranularity.OneMinute, series.Granularity);
        Assert.HasCount(288, series.Points);
        Assert.AreEqual(4, series.Points.Sum(p => p.RequestCount));
        for (var i = 1; i < series.Points.Count; i++)
        {
            Assert.AreEqual(
                TimeSpan.FromMinutes(5),
                series.Points[i].BucketStart - series.Points[i - 1].BucketStart
            );
        }

        var hosts = await _client.GetFromJsonAsync<List<HostNodeSummaryDto>>(
            $"/api/hosts?applicationId={app.Id}"
        );
        Assert.IsNotNull(hosts);
        Assert.HasCount(1, hosts);

        var hostDetail = await _client.GetFromJsonAsync<HostNodeDetailDto>(
            $"/api/hosts/{hosts[0].Id}?windowMinutes=1440&bucketMinutes=5"
        );
        Assert.IsNotNull(hostDetail);
        Assert.IsGreaterThanOrEqualTo(4, hostDetail.RecentMetrics.Count);
    }

    [TestMethod]
    public async Task TimeSeriesEndpoint_SelfHealsDuplicateRollups_AndFiltersByEnvironmentAndCustomRange()
    {
        await RegisterAndAuthorizeAsync("rollupheal@lenser.local", "healuser", "LenserTest123!");

        var prodResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("ProdRollupApp", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, prodResp.StatusCode);
        var prodApp = await prodResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(prodApp);

        var stagingResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("StagingRollupApp", ApplicationEnvironment.Staging)
        );
        Assert.AreEqual(HttpStatusCode.Created, stagingResp.StatusCode);
        var stagingApp = await stagingResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(stagingApp);

        var prodKeyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{prodApp.Id}/keys",
            new CreateIngestionKeyRequest("Prod Key")
        );
        var prodKey = await prodKeyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(prodKey);

        var stagingKeyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{stagingApp.Id}/keys",
            new CreateIngestionKeyRequest("Staging Key")
        );
        var stagingKey = await stagingKeyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(stagingKey);

        var now = DateTimeOffset.UtcNow;
        var historicalTs = now.AddHours(-4);
        var recentTs = now.AddMinutes(-2);

        // Ingest historical + recent requests for Prod, and 1 recent request for Staging
        var prodIngest = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            historicalTs,
                            "GET",
                            "/api/historical",
                            "/api/historical",
                            null,
                            200,
                            18.0
                        ),
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            recentTs,
                            "GET",
                            "/api/recent",
                            "/api/recent",
                            null,
                            200,
                            22.0
                        ),
                    ]
                )
            ),
        };
        prodIngest.Headers.Add("X-Lenser-Key", prodKey.PlaintextKey);
        Assert.AreEqual(HttpStatusCode.Accepted, (await _client.SendAsync(prodIngest)).StatusCode);

        var stagingIngest = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            recentTs,
                            "GET",
                            "/api/staging",
                            "/api/staging",
                            null,
                            200,
                            12.0
                        ),
                    ]
                )
            ),
        };
        stagingIngest.Headers.Add("X-Lenser-Key", stagingKey.PlaintextKey);
        Assert.AreEqual(
            HttpStatusCode.Accepted,
            (await _client.SendAsync(stagingIngest)).StatusCode
        );

        // Inject duplicate OneMinute rollup rows into the recent bucket to simulate legacy race condition
        var recentMinuteBucket = new DateTimeOffset(
            recentTs.UtcDateTime.Year,
            recentTs.UtcDateTime.Month,
            recentTs.UtcDateTime.Day,
            recentTs.UtcDateTime.Hour,
            recentTs.UtcDateTime.Minute,
            0,
            TimeSpan.Zero
        );

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.MetricRollups.AddRange(
                new MetricRollup
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = prodApp.Id,
                    HostNodeId = null,
                    Granularity = MetricRollupGranularity.OneMinute,
                    BucketStart = recentMinuteBucket,
                    RequestCount = 1,
                    UpdatedAt = now.AddSeconds(-10),
                },
                new MetricRollup
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = prodApp.Id,
                    HostNodeId = null,
                    Granularity = MetricRollupGranularity.OneMinute,
                    BucketStart = recentMinuteBucket,
                    RequestCount = 1,
                    UpdatedAt = now.AddSeconds(-5),
                }
            );
            await db.SaveChangesAsync();
        }

        // 1. Trigger 15m/1m query (forces RefreshRollupsAsync on the bucket with injected duplicates) -> must return 200 OK & deduplicate
        var recentResp = await _client.GetAsync(
            $"/api/telemetry/timeseries?applicationId={prodApp.Id}&windowMinutes=15&bucketMinutes=1"
        );
        Assert.AreEqual(HttpStatusCode.OK, recentResp.StatusCode);
        var recentSeries = await recentResp.Content.ReadFromJsonAsync<TelemetryTimeSeriesDto>();
        Assert.IsNotNull(recentSeries);
        Assert.AreEqual(1, recentSeries.Points.Sum(p => p.RequestCount));

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var remaining = db.MetricRollups.Count(r =>
                r.ApplicationId == prodApp.Id
                && r.HostNodeId == null
                && r.Granularity == MetricRollupGranularity.OneMinute
                && r.BucketStart == recentMinuteBucket
            );
            Assert.AreEqual(1, remaining);
        }

        // 2. Environment filter: Staging should only include Staging requests
        var stagingSeries = await _client.GetFromJsonAsync<TelemetryTimeSeriesDto>(
            "/api/telemetry/timeseries?environment=Staging&windowMinutes=1440"
        );
        Assert.IsNotNull(stagingSeries);
        Assert.AreEqual(1, stagingSeries.Points.Sum(p => p.RequestCount));

        // 3. Custom from/to filter: isolate historical Prod request 4h ago (exclude recent 2m request)
        var customFrom = Uri.EscapeDataString(historicalTs.AddMinutes(-30).ToString("O"));
        var customTo = Uri.EscapeDataString(historicalTs.AddMinutes(30).ToString("O"));
        var customSeries = await _client.GetFromJsonAsync<TelemetryTimeSeriesDto>(
            $"/api/telemetry/timeseries?applicationId={prodApp.Id}&bucketMinutes=60&from={customFrom}&to={customTo}"
        );
        Assert.IsNotNull(customSeries);
        Assert.AreEqual(1, customSeries.Points.Sum(p => p.RequestCount));
    }

    [TestMethod]
    public async Task PhysicalHostGrouping_EnforcesAdminAuth_ConsolidatesHostsAndDeduplicatesMachineAlarms()
    {
        var adminAuth = await RegisterAndAuthorizeAsync(
            "groupadmin@lenser.local",
            "groupadmin",
            "LenserTest123!"
        );

        using var memberClient = _factory.CreateClient();
        var memberReg = await memberClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("groupmember@lenser.local", "groupmember", "LenserTest123!")
        );
        Assert.AreEqual(HttpStatusCode.OK, memberReg.StatusCode);
        var memberAuth = await memberReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(memberAuth);
        memberClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            memberAuth.Token
        );

        var appNames = new[] { "CoachNas", "SlideNas", "WhereHouseNas" };
        var createdAppIds = new List<Guid>();
        foreach (var appName in appNames)
        {
            var appResp = await _client.PostAsJsonAsync(
                "/api/applications",
                new CreateApplicationRequest(appName, ApplicationEnvironment.Production)
            );
            Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
            var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
            Assert.IsNotNull(app);
            createdAppIds.Add(app.Id);

            var keyResp = await _client.PostAsJsonAsync(
                $"/api/applications/{app.Id}/keys",
                new CreateIngestionKeyRequest($"{appName} Key")
            );
            var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
            Assert.IsNotNull(key);

            var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
            {
                Content = JsonContent.Create(
                    new IngestBatchRequest(
                        Host: new IngestHostDescriptor(
                            HostName: "docker-container",
                            InstanceId: "dotnet-api",
                            Role: HostRole.DotNetApi,
                            OsDescription: "Ubuntu 24.04.5 LTS",
                            Architecture: "X64",
                            CpuModel: "AMD Ryzen 7 5700G with Radeon Graphics",
                            LogicalCores: 16,
                            TotalMemoryMb: 64174
                        ),
                        Metrics:
                        [
                            new IngestMetricSampleItem(
                                Timestamp: DateTimeOffset.UtcNow,
                                CpuPercent: 3.1,
                                ProcessCpuPercent: 0.8,
                                RamUsedMb: 59000,
                                RamTotalMb: 64174,
                                RamPercent: 92.4,
                                GcHeapMb: 48.5
                            ),
                        ]
                    )
                ),
            };
            ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
            var ingestResp = await _client.SendAsync(ingestReq);
            Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);
        }

        var appQuery = string.Join("&", createdAppIds.Select(id => $"applicationIds={id}"));
        var hosts = await _client.GetFromJsonAsync<List<HostNodeSummaryDto>>(
            $"/api/hosts?{appQuery}"
        );
        Assert.IsNotNull(hosts);
        Assert.HasCount(3, hosts);
        var hostIds = hosts.Select(h => h.Id).ToList();

        // Non-admin user cannot assign physical host groups
        var forbiddenResp = await memberClient.PutAsJsonAsync(
            "/api/hosts/physical-host",
            new AssignPhysicalHostRequest(hostIds, "truenas-scale")
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);

        // Empty selection returns 400
        var badReqResp = await _client.PutAsJsonAsync(
            "/api/hosts/physical-host",
            new AssignPhysicalHostRequest([], "truenas-scale")
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, badReqResp.StatusCode);

        // Admin groups all 3 containers onto "truenas-scale"
        var assignResp = await _client.PutAsJsonAsync(
            "/api/hosts/physical-host",
            new AssignPhysicalHostRequest(hostIds, "truenas-scale")
        );
        Assert.AreEqual(HttpStatusCode.OK, assignResp.StatusCode);
        var assignResult =
            await assignResp.Content.ReadFromJsonAsync<AssignPhysicalHostResultDto>();
        Assert.IsNotNull(assignResult);
        Assert.AreEqual(3, assignResult.UpdatedCount);
        Assert.AreEqual("truenas-scale", assignResult.PhysicalHostName);

        var detail = await _client.GetFromJsonAsync<HostNodeDetailDto>($"/api/hosts/{hostIds[0]}");
        Assert.IsNotNull(detail);
        Assert.AreEqual("truenas-scale", detail.Summary.PhysicalHostName);
        Assert.IsNotNull(detail.SiblingInstances);
        Assert.HasCount(3, detail.SiblingInstances);

        var overview = await _client.GetFromJsonAsync<ObservabilityOverviewDto>(
            $"/api/telemetry/overview?{appQuery}&windowMinutes=60"
        );
        Assert.IsNotNull(overview);
        Assert.AreEqual(1, overview.OnlineHostNodes);

        var evalResp = await _client.PostAsync("/api/alarms/evaluate", null);
        Assert.AreEqual(HttpStatusCode.OK, evalResp.StatusCode);

        var incidents = await _client.GetFromJsonAsync<PagedResultDto<AlarmIncidentDto>>(
            "/api/alarms/incidents"
        );
        Assert.IsNotNull(incidents);
        var satIncidents = incidents
            .Items.Where(i =>
                i.RuleType == AlarmRuleType.ResourceSaturation
                && i.Title.Contains("truenas-scale", StringComparison.OrdinalIgnoreCase)
            )
            .ToList();
        Assert.HasCount(1, satIncidents);
        StringAssert.Contains(satIncidents[0].Title, "truenas-scale");
        StringAssert.Contains(satIncidents[0].Summary, "across 3 containers");

        // Ungroup cleanly
        var ungroupResp = await _client.PutAsJsonAsync(
            "/api/hosts/physical-host",
            new AssignPhysicalHostRequest(hostIds, null)
        );
        Assert.AreEqual(HttpStatusCode.OK, ungroupResp.StatusCode);

        var overviewAfterUngroup = await _client.GetFromJsonAsync<ObservabilityOverviewDto>(
            $"/api/telemetry/overview?{appQuery}&windowMinutes=60"
        );
        Assert.IsNotNull(overviewAfterUngroup);
        Assert.AreEqual(3, overviewAfterUngroup.OnlineHostNodes);
        _ = adminAuth;
    }

    [TestMethod]
    public async Task GetHostsAsync_TranslatesOrderedProjectionOnSqlServerAndSelectsLatestSamplePerHost()
    {
        // Verify the exact ordered projection query translates cleanly on the SQL Server EF Core provider
        var sqlOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=localhost;Database=LenserQueryCheck;Trusted_Connection=True;")
            .Options;
        await using (var sqlDb = new AppDbContext(sqlOptions))
        {
            var sql = sqlDb
                .HostNodes.AsNoTracking()
                .OrderByDescending(h => h.LastHeartbeatAt)
                .ThenBy(h => h.HostName)
                .Select(h => new
                {
                    h.Id,
                    h.ApplicationId,
                    ApplicationName = h.Application != null ? h.Application.Name : null,
                    h.HostName,
                    h.PhysicalHostName,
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
                .ToQueryString();
            StringAssert.Contains(sql, "ORDER BY [h].[LastHeartbeatAt] DESC, [h].[HostName]");
        }

        await RegisterAndAuthorizeAsync("hostquery@lenser.local", "hostquery", "Password123!");

        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("HostsOrderApp", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("HostsOrder Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var t0 = DateTimeOffset.UtcNow;
        foreach (
            var (hostName, ts, cpu) in new[]
            {
                ("host-older", t0.AddMinutes(-1), 11.0),
                ("host-newer", t0, 77.5),
            }
        )
        {
            if (hostName == "host-newer")
            {
                await Task.Delay(25);
            }

            var req = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
            {
                Content = JsonContent.Create(
                    new IngestBatchRequest(
                        Host: new IngestHostDescriptor(
                            hostName,
                            "dotnet-api",
                            HostRole.DotNetApi,
                            "Linux",
                            "X64"
                        ),
                        Metrics:
                        [
                            new IngestMetricSampleItem(
                                Timestamp: ts.AddSeconds(-30),
                                CpuPercent: 5.0,
                                RamUsedMb: 1024,
                                RamTotalMb: 4096,
                                RamPercent: 25.0
                            ),
                            new IngestMetricSampleItem(
                                Timestamp: ts,
                                CpuPercent: cpu,
                                RamUsedMb: 2048,
                                RamTotalMb: 4096,
                                RamPercent: 50.0
                            ),
                        ]
                    )
                ),
            };
            req.Headers.Add("X-Lenser-Key", key.PlaintextKey);
            var resp = await _client.SendAsync(req);
            Assert.AreEqual(HttpStatusCode.Accepted, resp.StatusCode);
        }

        var hosts = await _client.GetFromJsonAsync<List<HostNodeSummaryDto>>(
            $"/api/hosts?applicationId={app.Id}"
        );
        Assert.IsNotNull(hosts);
        Assert.HasCount(2, hosts);
        Assert.AreEqual("host-newer", hosts[0].HostName);
        Assert.AreEqual(77.5, hosts[0].CpuPercent);
        Assert.AreEqual("host-older", hosts[1].HostName);
        Assert.AreEqual(11.0, hosts[1].CpuPercent);
    }
}
