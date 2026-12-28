using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Ingestion;
using App.Core.Observability;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class McpServerIntegrationTests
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
    public async Task McpEndpoint_WhenUnauthenticated_ReturnsUnauthorized()
    {
        var response = await _client.PostAsync(
            "/api/mcp",
            new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
        );
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task McpEndpoint_WhenUsingJwtToken_ReturnsUnauthorized()
    {
        var auth = await RegisterAndAuthorizeAsync(
            "jwttest@example.com",
            "jwttest",
            "Password123!"
        );
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);

        var response = await _client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task McpEndpoint_WhenUsingRevokedPat_ReturnsUnauthorized()
    {
        await RegisterAndAuthorizeAsync("revoked@example.com", "revokeduser", "Password123!");
        var pat = await CreatePatAsync("Revokable");

        var revokeResponse = await _client.PostAsync(
            $"/api/account/tokens/{pat.Token.Id}/revoke",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, revokeResponse.StatusCode);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat.PlaintextToken);

        var response = await _client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task McpClient_ListAndQueryObservabilityTools_ReturnsIngestedTelemetry()
    {
        await RegisterAndAuthorizeAsync("tooltester@example.com", "tooltester", "Password123!");
        var pat = await CreatePatAsync("Tool Tester");

        // Create an application + ingestion key and ingest telemetry
        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("MCP Observed App", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("MCP Test Key")
        );
        Assert.AreEqual(HttpStatusCode.Created, keyResp.StatusCode);
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var traceId = W3cTraceHelper.NewTraceId();
        var rootSpanId = W3cTraceHelper.NewSpanId();
        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "1.2.3",
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            traceId,
                            rootSpanId,
                            null,
                            DateTimeOffset.UtcNow,
                            "GET",
                            "/api/orders",
                            "/api/orders",
                            null,
                            200,
                            42.5,
                            ClientIp: "10.0.0.5"
                        ),
                    ],
                    Logs:
                    [
                        new IngestLogEntryItem(
                            TelemetrySourceRole.DotNetApi,
                            TelemetryLogLevel.Error,
                            "OrdersController",
                            "MCP searchable diagnostic log",
                            TraceId: traceId,
                            SpanId: rootSpanId
                        ),
                    ],
                    Exceptions:
                    [
                        new IngestExceptionItem(
                            "InvalidOperationException",
                            "MCP searchable order failure",
                            "at App.OrdersController.Create() in OrdersController.cs:line 42",
                            TraceId: traceId,
                            InboundRequestSpanId: rootSpanId,
                            AppVersion: "1.2.3"
                        ),
                    ]
                )
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await _client.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        var testClient = _factory.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(testClient.BaseAddress!, "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {pat.PlaintextToken}",
                },
            },
            httpClient: testClient,
            ownsHttpClient: false
        );

        await using var mcpClient = await McpClient.CreateAsync(transport);

        var tools = await mcpClient.ListToolsAsync();
        var expectedAnnotations = new Dictionary<
            string,
            (bool ReadOnly, bool Destructive, bool Idempotent, bool OpenWorld)
        >(StringComparer.Ordinal)
        {
            ["list_applications"] = (true, false, true, false),
            ["get_application_health"] = (true, false, true, false),
            ["list_exception_issues"] = (true, false, true, false),
            ["get_exception_issue_detail"] = (true, false, true, false),
            ["update_issue_status"] = (false, false, true, false),
            ["search_logs"] = (true, false, true, false),
            ["search_inbound_requests"] = (true, false, true, false),
            ["get_inbound_request_detail"] = (true, false, true, false),
            ["search_traces"] = (true, false, true, false),
            ["get_trace_waterfall"] = (true, false, true, false),
            ["get_host_metrics"] = (true, false, true, false),
            ["list_alarm_incidents"] = (true, false, true, false),
            ["get_security_radar"] = (true, false, true, false),
            ["get_application_timeseries"] = (true, false, true, false),
            ["get_endpoint_leaderboard"] = (true, false, true, false),
            ["list_synthetic_monitors"] = (true, false, true, false),
            ["acknowledge_alarm_incident"] = (false, false, true, false),
            ["resolve_alarm_incident"] = (false, false, true, false),
        };

        Assert.HasCount(expectedAnnotations.Count, tools);
        foreach (var expected in expectedAnnotations)
        {
            var tool = tools.FirstOrDefault(t => t.Name == expected.Key);
            Assert.IsNotNull(tool, $"Missing tool '{expected.Key}'.");
            var annotations = tool.ProtocolTool.Annotations;
            Assert.IsNotNull(
                annotations,
                $"Expected explicit ToolAnnotations for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.ReadOnly,
                annotations.ReadOnlyHint,
                $"ReadOnlyHint mismatch for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.Destructive,
                annotations.DestructiveHint,
                $"DestructiveHint mismatch for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.Idempotent,
                annotations.IdempotentHint,
                $"IdempotentHint mismatch for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.OpenWorld,
                annotations.OpenWorldHint,
                $"OpenWorldHint mismatch for '{expected.Key}'."
            );
        }

        var appsResult = await mcpClient.CallToolAsync("list_applications");
        Assert.AreNotEqual(true, appsResult.IsError);
        StringAssert.Contains(((TextContentBlock)appsResult.Content[0]).Text, "MCP Observed App");

        var healthResult = await mcpClient.CallToolAsync(
            "get_application_health",
            new Dictionary<string, object?> { ["applicationId"] = app.Id }
        );
        Assert.AreNotEqual(true, healthResult.IsError);
        StringAssert.Contains(((TextContentBlock)healthResult.Content[0]).Text, "MCP Observed App");

        var logsResult = await mcpClient.CallToolAsync(
            "search_logs",
            new Dictionary<string, object?> { ["search"] = "MCP searchable diagnostic log" }
        );
        Assert.AreNotEqual(true, logsResult.IsError);
        StringAssert.Contains(
            ((TextContentBlock)logsResult.Content[0]).Text,
            "MCP searchable diagnostic log"
        );

        var reqResult = await mcpClient.CallToolAsync(
            "search_inbound_requests",
            new Dictionary<string, object?> { ["applicationId"] = app.Id }
        );
        Assert.AreNotEqual(true, reqResult.IsError);
        var reqListJson = ((TextContentBlock)reqResult.Content[0]).Text;
        StringAssert.Contains(reqListJson, "/api/orders");
        using var reqListDoc = JsonDocument.Parse(reqListJson);
        var reqId = reqListDoc.RootElement.GetProperty("items")[0].GetProperty("id").GetGuid();

        var reqDetailResult = await mcpClient.CallToolAsync(
            "get_inbound_request_detail",
            new Dictionary<string, object?> { ["requestId"] = reqId }
        );
        Assert.AreNotEqual(true, reqDetailResult.IsError);
        StringAssert.Contains(((TextContentBlock)reqDetailResult.Content[0]).Text, "/api/orders");

        // Ingest a 200 OK inbound request with a failed 400 HttpClient dependency span
        var pushFailTraceId = W3cTraceHelper.NewTraceId();
        var pushFailReqSpanId = W3cTraceHelper.NewSpanId();
        var pushFailDepSpanId = W3cTraceHelper.NewSpanId();
        var pushFailReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "1.2.3",
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            TraceId: pushFailTraceId,
                            SpanId: pushFailReqSpanId,
                            ParentSpanId: null,
                            Timestamp: DateTimeOffset.UtcNow,
                            Method: "POST",
                            RouteTemplate: "/api/push/test",
                            Path: "/api/push/test",
                            QueryString: null,
                            StatusCode: 200,
                            DurationMs: 125.0
                        ),
                    ],
                    Spans:
                    [
                        new IngestDependencySpanItem(
                            TraceId: pushFailTraceId,
                            SpanId: pushFailDepSpanId,
                            ParentSpanId: pushFailReqSpanId,
                            SpanKind: DependencySpanKind.HttpClient,
                            Target: "web.push.apple.com",
                            OperationName: "POST /[REDACTED]",
                            DurationMs: 95.0,
                            StatusCode: 400,
                            Success: false,
                            Timestamp: DateTimeOffset.UtcNow
                        ),
                    ]
                )
            ),
        };
        pushFailReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var pushFailIngestResp = await _client.SendAsync(pushFailReq);
        Assert.AreEqual(HttpStatusCode.Accepted, pushFailIngestResp.StatusCode);

        var tracesResult = await mcpClient.CallToolAsync(
            "search_traces",
            new Dictionary<string, object?>
            {
                ["applicationId"] = app.Id,
                ["errorsOnly"] = true,
                ["search"] = "/api/push/test",
            }
        );
        Assert.AreNotEqual(true, tracesResult.IsError);
        var tracesJson = ((TextContentBlock)tracesResult.Content[0]).Text;
        StringAssert.Contains(tracesJson, pushFailTraceId);
        StringAssert.Contains(tracesJson, "\"hasErrors\":true");

        var traceResult = await mcpClient.CallToolAsync(
            "get_trace_waterfall",
            new Dictionary<string, object?> { ["traceId"] = traceId }
        );
        Assert.AreNotEqual(true, traceResult.IsError);
        var traceJson = ((TextContentBlock)traceResult.Content[0]).Text;
        StringAssert.Contains(traceJson, traceId);
        StringAssert.Contains(traceJson, "/api/orders");

        var issuesResult = await mcpClient.CallToolAsync(
            "list_exception_issues",
            new Dictionary<string, object?> { ["applicationId"] = app.Id }
        );
        Assert.AreNotEqual(true, issuesResult.IsError);
        var issuesJson = ((TextContentBlock)issuesResult.Content[0]).Text;
        StringAssert.Contains(issuesJson, "MCP searchable order failure");
        using var issuesDoc = JsonDocument.Parse(issuesJson);
        var issueId = issuesDoc.RootElement.GetProperty("items")[0].GetProperty("id").GetGuid();

        var detailResult = await mcpClient.CallToolAsync(
            "get_exception_issue_detail",
            new Dictionary<string, object?> { ["issueId"] = issueId }
        );
        Assert.AreNotEqual(true, detailResult.IsError);
        StringAssert.Contains(
            ((TextContentBlock)detailResult.Content[0]).Text,
            "OrdersController.cs"
        );

        var updateResult = await mcpClient.CallToolAsync(
            "update_issue_status",
            new Dictionary<string, object?>
            {
                ["issueId"] = issueId,
                ["status"] = "Resolved",
                ["resolvedInVersion"] = "1.2.4",
            }
        );
        Assert.AreNotEqual(true, updateResult.IsError);
        StringAssert.Contains(((TextContentBlock)updateResult.Content[0]).Text, "Resolved");

        var hostsResult = await mcpClient.CallToolAsync(
            "get_host_metrics",
            new Dictionary<string, object?> { ["applicationId"] = app.Id }
        );
        Assert.AreNotEqual(true, hostsResult.IsError);

        var alarmsResult = await mcpClient.CallToolAsync(
            "list_alarm_incidents",
            new Dictionary<string, object?> { ["applicationId"] = app.Id }
        );
        Assert.AreNotEqual(true, alarmsResult.IsError);
        StringAssert.Contains(
            ((TextContentBlock)alarmsResult.Content[0]).Text,
            "MCP searchable order failure"
        );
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

    private async Task<CreatedPersonalAccessTokenDto> CreatePatAsync(string name)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest(name)
        );
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>();
        Assert.IsNotNull(created);
        return created;
    }
}
