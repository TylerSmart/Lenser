using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Common;
using App.Core.Issues;
using App.Core.Observability;
using App.Core.Synthetics;
using App.Core.Telemetry;
using Microsoft.AspNetCore.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class Phase5ObservabilityV2IntegrationTests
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
    public async Task Phase5Endpoints_TestTelemetryEndpointsReleasesSilencesBulkActionsAndSynthetics_WorkEndToEnd()
    {
        var regResp = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("phase5@example.com", "phase5admin", "Password123!")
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
            new CreateApplicationRequest("Phase5 Service", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        // 1. Send Test Telemetry -> check Trace Waterfall, Endpoints & Releases
        var smokeResp = await _client.PostAsync($"/api/applications/{app.Id}/test-telemetry", null);
        Assert.AreEqual(HttpStatusCode.OK, smokeResp.StatusCode);
        var smoke = await smokeResp.Content.ReadFromJsonAsync<TestTelemetryResultDto>();
        Assert.IsNotNull(smoke);
        Assert.AreEqual(1, smoke.AcceptedRequests);
        Assert.AreEqual(2, smoke.AcceptedSpans);
        Assert.AreEqual(1, smoke.AcceptedLogs);

        var endpoints = await _client.GetFromJsonAsync<PagedResultDto<EndpointPerformanceDto>>(
            $"/api/telemetry/endpoints?applicationId={app.Id}&sortBy=impact"
        );
        Assert.IsNotNull(endpoints);
        Assert.IsTrue(endpoints.Items.Any(e => e.Endpoint == "/api/test/lenser-smoke"));

        var releases = await _client.GetFromJsonAsync<List<ApplicationReleaseDto>>(
            $"/api/telemetry/releases?applicationId={app.Id}"
        );
        Assert.IsNotNull(releases);
        Assert.IsTrue(releases.Any(r => r.AppVersion == "1.0.0-smoke"));

        // 2. Silences CRUD & Bulk Incident Acknowledge/Resolve
        var silenceResp = await _client.PostAsJsonAsync(
            "/api/alarms/silences",
            new CreateAlarmSilenceWindowRequest("Maintenance Mute", 30, ApplicationId: app.Id)
        );
        Assert.AreEqual(HttpStatusCode.Created, silenceResp.StatusCode);
        var silence = await silenceResp.Content.ReadFromJsonAsync<AlarmSilenceWindowDto>();
        Assert.IsNotNull(silence);

        var silences = await _client.GetFromJsonAsync<List<AlarmSilenceWindowDto>>(
            "/api/alarms/silences?activeOnly=true"
        );
        Assert.IsNotNull(silences);
        Assert.IsTrue(silences.Any(s => s.Id == silence.Id));

        var delSilenceResp = await _client.DeleteAsync($"/api/alarms/silences/{silence.Id}");
        Assert.AreEqual(HttpStatusCode.NoContent, delSilenceResp.StatusCode);

        var bulkAckResp = await _client.PostAsJsonAsync(
            "/api/alarms/incidents/bulk-acknowledge",
            new BulkIncidentActionRequest(ApplicationIds: [app.Id])
        );
        Assert.AreEqual(HttpStatusCode.OK, bulkAckResp.StatusCode);

        // 3. Synthetic Monitors CRUD + Run Check Now
        var monResp = await _client.PostAsJsonAsync(
            "/api/synthetics",
            new CreateSyntheticMonitorRequest(
                "Mock SSL Probe",
                SyntheticMonitorType.Http,
                "mock://ssl-expiring",
                ApplicationId: app.Id
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, monResp.StatusCode);
        var monitor = await monResp.Content.ReadFromJsonAsync<SyntheticMonitorSummaryDto>();
        Assert.IsNotNull(monitor);

        var checkResp = await _client.PostAsync($"/api/synthetics/{monitor.Id}/check", null);
        Assert.AreEqual(HttpStatusCode.OK, checkResp.StatusCode);
        var point = await checkResp.Content.ReadFromJsonAsync<SyntheticCheckPointDto>();
        Assert.IsNotNull(point);
        Assert.AreEqual(SyntheticCheckStatus.Degraded, point.Status);
        Assert.IsNotNull(point.SslDaysRemaining);

        var detail = await _client.GetFromJsonAsync<SyntheticMonitorDetailDto>(
            $"/api/synthetics/{monitor.Id}"
        );
        Assert.IsNotNull(detail);
        Assert.IsGreaterThanOrEqualTo(1, detail.CheckHistory.Count);

        var bulkIssueResp = await _client.PostAsJsonAsync(
            "/api/issues/bulk-status",
            new BulkUpdateIssueStatusRequest([Guid.NewGuid()], ExceptionIssueStatus.Ignored)
        );
        Assert.AreEqual(HttpStatusCode.OK, bulkIssueResp.StatusCode);
    }

    [TestMethod]
    public async Task McpV2Tools_ExecuteForAdminAndEnforceRoleOnViewerPat()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );
        using var adminClient = factory.CreateClient();
        var adminReg = await adminClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("mcpadmin@example.com", "mcpadmin", "Password123!")
        );
        var adminAuth = await adminReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(adminAuth);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            adminAuth.Token
        );

        var patResp = await adminClient.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest("Admin MCP")
        );
        var adminPat = await patResp.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>();
        Assert.IsNotNull(adminPat);

        var monResp = await adminClient.PostAsJsonAsync(
            "/api/synthetics",
            new CreateSyntheticMonitorRequest("MCP Uptime Check", TargetUrlOrHost: "mock://up")
        );
        Assert.AreEqual(HttpStatusCode.Created, monResp.StatusCode);

        var inviteResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest(
                "Read Only Viewer",
                ExpirationDays: 7,
                Role: LenserRoleCatalog.ViewerRole
            )
        );
        var invite = await inviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(invite);

        using var viewerClient = factory.CreateClient();
        var viewerReg = await viewerClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "viewer@example.com",
                "viewer1",
                "Password123!",
                invite.PlaintextToken
            )
        );
        var viewerAuth = await viewerReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(viewerAuth);
        Assert.AreEqual(LenserRoleCatalog.ViewerRole, viewerAuth.Role);
        viewerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            viewerAuth.Token
        );

        var viewerPatResp = await viewerClient.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest("Viewer MCP")
        );
        var viewerPat =
            await viewerPatResp.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>();
        Assert.IsNotNull(viewerPat);

        using var adminHttp = factory.CreateClient();
        var adminTransport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(adminHttp.BaseAddress!, "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {adminPat.PlaintextToken}",
                },
            },
            httpClient: adminHttp,
            ownsHttpClient: false
        );
        await using var adminMcp = await McpClient.CreateAsync(adminTransport);

        var radarRes = await adminMcp.CallToolAsync("get_security_radar");
        Assert.AreNotEqual(true, radarRes.IsError);
        var monitorsRes = await adminMcp.CallToolAsync("list_synthetic_monitors");
        Assert.AreNotEqual(true, monitorsRes.IsError);
        StringAssert.Contains(((TextContentBlock)monitorsRes.Content[0]).Text, "MCP Uptime Check");
        var endpointsRes = await adminMcp.CallToolAsync("get_endpoint_leaderboard");
        Assert.AreNotEqual(true, endpointsRes.IsError);

        using var viewerHttp = factory.CreateClient();
        var viewerTransport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(viewerHttp.BaseAddress!, "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {viewerPat.PlaintextToken}",
                },
            },
            httpClient: viewerHttp,
            ownsHttpClient: false
        );
        await using var viewerMcp = await McpClient.CreateAsync(viewerTransport);

        var forbiddenRes = await viewerMcp.CallToolAsync(
            "acknowledge_alarm_incident",
            new Dictionary<string, object?> { ["incidentId"] = Guid.NewGuid() }
        );
        Assert.IsTrue(forbiddenRes.IsError);
        StringAssert.Contains(
            ((TextContentBlock)forbiddenRes.Content[0]).Text,
            "Operator or Admin"
        );
    }

    [TestMethod]
    public async Task LatencyAlarmFiltersAndExcludeEndpoint_EnforceRolesAndPersistCleanly()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );
        using var adminClient = factory.CreateClient();
        var adminReg = await adminClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("llmadmin@example.com", "llmadmin", "Password123!")
        );
        var adminAuth = await adminReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(adminAuth);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            adminAuth.Token
        );

        var rules = await adminClient.GetFromJsonAsync<List<AlarmRuleDto>>("/api/alarms/rules");
        Assert.IsNotNull(rules);
        var latencyRule = rules.Single(r => r.RuleType == AlarmRuleType.HighP95Latency);
        Assert.AreEqual(5, latencyRule.MinSampleCount);

        // Update built-in latency rule with MinSampleCount = 2 and Include pattern
        var updateResp = await adminClient.PutAsJsonAsync(
            $"/api/alarms/rules/{latencyRule.Id}",
            new UpdateAlarmRuleRequest(
                latencyRule.Name,
                latencyRule.RuleType,
                latencyRule.Severity,
                ThresholdValue: 1500,
                WindowMinutes: 5,
                CooldownMinutes: 15,
                MinSampleCount: 2,
                UseMedianLatency: true,
                TargetPathPattern: "/v1/*"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, updateResp.StatusCode);
        var updatedRule = await updateResp.Content.ReadFromJsonAsync<AlarmRuleDto>();
        Assert.IsNotNull(updatedRule);
        Assert.AreEqual(2, updatedRule.MinSampleCount);
        Assert.IsTrue(updatedRule.UseMedianLatency);
        Assert.AreEqual("/v1/*", updatedRule.TargetPathPattern);

        // Create app + key + ingest 2 slow requests to /v1/chat/completions
        var appResp = await adminClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Ollama Proxy", ApplicationEnvironment.Production)
        );
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);
        var keyResp = await adminClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Ollama Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        using var ingestClient = factory.CreateClient();
        var batchReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new App.Core.Ingestion.IngestBatchRequest(
                    Requests:
                    [
                        new App.Core.Ingestion.IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            DateTimeOffset.UtcNow,
                            "POST",
                            "/v1/chat/completions",
                            "/v1/chat/completions",
                            null,
                            200,
                            3800
                        ),
                        new App.Core.Ingestion.IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            DateTimeOffset.UtcNow,
                            "POST",
                            "/v1/chat/completions",
                            "/v1/chat/completions",
                            null,
                            200,
                            4100
                        ),
                    ]
                )
            ),
        };
        batchReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await ingestClient.SendAsync(batchReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        var evalResp = await adminClient.PostAsync("/api/alarms/evaluate", null);
        Assert.AreEqual(HttpStatusCode.OK, evalResp.StatusCode);
        var incidents = await adminClient.GetFromJsonAsync<PagedResultDto<AlarmIncidentDto>>(
            "/api/alarms/incidents"
        );
        Assert.IsNotNull(incidents);
        var llmIncident = incidents.Items.First(i => i.RuleType == AlarmRuleType.HighP95Latency);
        StringAssert.Contains(llmIncident.Title, "median (P50)");

        // Viewer cannot call exclude-endpoint
        var inviteResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest(
                "Viewer",
                ExpirationDays: 7,
                Role: LenserRoleCatalog.ViewerRole
            )
        );
        var invite = await inviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(invite);
        using var viewerClient = factory.CreateClient();
        var viewerReg = await viewerClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "llmviewer@example.com",
                "llmviewer",
                "Password123!",
                invite.PlaintextToken
            )
        );
        var viewerAuth = await viewerReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(viewerAuth);
        viewerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            viewerAuth.Token
        );
        var viewerForbidden = await viewerClient.PostAsync(
            $"/api/alarms/incidents/{llmIncident.Id}/exclude-endpoint",
            null
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, viewerForbidden.StatusCode);

        // Admin excludes endpoint -> resolves incident and appends to rule.ExcludedPathPatterns
        var exclResp = await adminClient.PostAsync(
            $"/api/alarms/incidents/{llmIncident.Id}/exclude-endpoint",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, exclResp.StatusCode);
        var excl = await exclResp.Content.ReadFromJsonAsync<ExcludeIncidentEndpointResultDto>();
        Assert.IsNotNull(excl);
        Assert.AreEqual("/v1/chat/completions", excl.ExcludedEndpoint);
        Assert.AreEqual(AlarmIncidentStatus.Resolved, excl.Incident.Status);
        StringAssert.Contains(excl.Rule.ExcludedPathPatterns, "/v1/chat/completions");
    }
}
