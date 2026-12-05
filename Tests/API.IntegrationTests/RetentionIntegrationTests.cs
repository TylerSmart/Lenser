using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Ingestion;
using App.Core.Observability;
using App.Core.Retention;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class RetentionIntegrationTests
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
    public async Task RetentionStorageInspectionAndPurge_DeletesOnlyExpiredRows()
    {
        await RegisterAndAuthorizeAsync();

        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Retention App", ApplicationEnvironment.Production)
        );
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Retention Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var oldTs = DateTimeOffset.UtcNow.AddDays(-45);
        var freshTs = DateTimeOffset.UtcNow;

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
                            oldTs,
                            "GET",
                            "/old",
                            "/old",
                            null,
                            200,
                            5
                        ),
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            freshTs,
                            "GET",
                            "/fresh",
                            "/fresh",
                            null,
                            200,
                            5
                        ),
                    ],
                    Logs:
                    [
                        new IngestLogEntryItem(
                            TelemetrySourceRole.DotNetApi,
                            TelemetryLogLevel.Information,
                            "Test",
                            "expired-log",
                            Timestamp: oldTs
                        ),
                        new IngestLogEntryItem(
                            TelemetrySourceRole.DotNetApi,
                            TelemetryLogLevel.Information,
                            "Test",
                            "fresh-log",
                            Timestamp: freshTs
                        ),
                    ]
                )
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await _client.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        var before = await _client.GetFromJsonAsync<StorageInspectionDto>("/api/retention");
        Assert.IsNotNull(before);
        Assert.AreEqual(2, before.TotalExpiredRows);

        var purgeResp = await _client.PostAsync("/api/retention/purge", null);
        Assert.AreEqual(HttpStatusCode.OK, purgeResp.StatusCode);
        var purgeResult = await purgeResp.Content.ReadFromJsonAsync<RetentionPurgeResultDto>();
        Assert.IsNotNull(purgeResult);
        Assert.AreEqual(1, purgeResult.DeletedLogs);
        Assert.AreEqual(1, purgeResult.DeletedRequests);
        Assert.AreEqual(2, purgeResult.TotalDeleted);

        var after = await _client.GetFromJsonAsync<StorageInspectionDto>("/api/retention");
        Assert.IsNotNull(after);
        Assert.AreEqual(0, after.TotalExpiredRows);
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
