using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Ingestion;
using App.Core.Observability;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class ApplicationsAndKeysIntegrationTests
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
    public async Task SystemSelfMonitorApp_IsSeededOnStartup_AndCannotBeDeleted()
    {
        await RegisterAndAuthorizeAsync();

        var apps = await _client.GetFromJsonAsync<List<ApplicationDto>>("/api/applications");
        Assert.IsNotNull(apps);
        var lenser = apps.FirstOrDefault(a => a.IsSystemSelfMonitor);
        Assert.IsNotNull(lenser);
        Assert.AreEqual("Lenser", lenser.Name);

        var deleteResp = await _client.DeleteAsync($"/api/applications/{lenser.Id}");
        Assert.AreEqual(HttpStatusCode.BadRequest, deleteResp.StatusCode);
    }

    [TestMethod]
    public async Task ApplicationAndKeyLifecycle_WorksAndRevokedKeyFailsIngestion()
    {
        await RegisterAndAuthorizeAsync();

        var createResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest(
                "LocalRoast",
                ApplicationEnvironment.Production,
                "Recipe app",
                LogRetentionDays: 7
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(created);
        Assert.AreEqual("localroast", created.Slug);

        var updateResp = await _client.PutAsJsonAsync(
            $"/api/applications/{created.Id}",
            new UpdateApplicationRequest(
                "LocalRoast Prod",
                ApplicationEnvironment.Staging,
                "Updated",
                LogRetentionDays: 10
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, updateResp.StatusCode);
        var updated = await updateResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(updated);
        Assert.AreEqual("LocalRoast Prod", updated.Name);
        Assert.AreEqual(ApplicationEnvironment.Staging, updated.Environment);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{created.Id}/keys",
            new CreateIngestionKeyRequest("Backend Key", IngestionKeyType.BackendOrRelay)
        );
        Assert.AreEqual(HttpStatusCode.Created, keyResp.StatusCode);
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);
        Assert.IsTrue(key.PlaintextKey.StartsWith("lns_in_", StringComparison.Ordinal));

        var revokeResp = await _client.PostAsync(
            $"/api/applications/{created.Id}/keys/{key.Key.Id}/revoke",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, revokeResp.StatusCode);

        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    Logs:
                    [
                        new IngestLogEntryItem(
                            TelemetrySourceRole.DotNetApi,
                            TelemetryLogLevel.Information,
                            "Test",
                            "should reject"
                        ),
                    ]
                )
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await _client.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Unauthorized, ingestResp.StatusCode);

        var deleteResp = await _client.DeleteAsync($"/api/applications/{created.Id}");
        Assert.AreEqual(HttpStatusCode.NoContent, deleteResp.StatusCode);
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
