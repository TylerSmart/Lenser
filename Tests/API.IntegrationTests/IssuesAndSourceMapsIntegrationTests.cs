using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Common;
using App.Core.Ingestion;
using App.Core.Issues;
using App.Core.Observability;
using App.Core.SourceMaps;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TylerSmart.Lenser.AspNetCore;
using TylerSmart.Lenser.Protocol;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class IssuesAndSourceMapsIntegrationTests
{
    private const string SampleSourceMapJson = """
        {
          "version": 3,
          "file": "chunk-XYZ999.js",
          "sources": ["src/app/checkout/checkout.component.ts"],
          "sourcesContent": ["export class CheckoutComponent {\n  title = 'Checkout';\n  submitOrder(): void {\n    throw new Error('boom');\n  }\n}"],
          "names": ["submitOrder"],
          "mappings": "oBAGIA"
        }
        """;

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
    public async Task UploadSourceMap_IngestMinifiedException_UnminifiesGroupsAndAutoRegresses()
    {
        await RegisterAndAuthorizeAsync();

        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Storefront SPA", ApplicationEnvironment.Production)
        );
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("CI & Ingest Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        // 1. Upload .js.map via X-Lenser-Key (CI mode)
        using var anonClient = _factory.CreateClient();
        var uploadReq = new HttpRequestMessage(HttpMethod.Post, "/api/sourcemaps")
        {
            Content = JsonContent.Create(
                new UploadSourceMapRequest(app.Id, "1.0.0", "chunk-XYZ999.js", SampleSourceMapJson)
            ),
        };
        uploadReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var uploadResp = await anonClient.SendAsync(uploadReq);
        Assert.AreEqual(HttpStatusCode.Created, uploadResp.StatusCode);

        // 2. Ingest minified Angular exception at 1.0.0
        var minifiedStack = "Error: boom\n    at e (https://shop.local/chunk-XYZ999.js:1:21)";
        var breadcrumbs =
            """[{"timestamp":"2026-12-05T00:00:00Z","category":"ui.click","level":"info","message":"Clicked Pay Now"}]""";

        await IngestExceptionAsync(
            anonClient,
            key.PlaintextKey,
            "1.0.0",
            minifiedStack,
            breadcrumbs
        );
        await IngestExceptionAsync(
            anonClient,
            key.PlaintextKey,
            "1.0.0",
            minifiedStack,
            breadcrumbs
        );

        // Verify grouped into 1 issue with OccurrenceCount == 2 and unminified TypeScript stack frame
        var issuesPage = await _client.GetFromJsonAsync<PagedResultDto<ExceptionIssueSummaryDto>>(
            $"/api/issues?applicationId={app.Id}"
        );
        Assert.IsNotNull(issuesPage);
        Assert.AreEqual(1, issuesPage.TotalCount);
        var issue = issuesPage.Items[0];
        Assert.AreEqual(2, issue.OccurrenceCount);
        Assert.AreEqual(ExceptionIssueStatus.Open, issue.Status);

        var detail = await _client.GetFromJsonAsync<ExceptionIssueDetailDto>(
            $"/api/issues/{issue.Id}"
        );
        Assert.IsNotNull(detail?.LatestOccurrence);
        Assert.HasCount(1, detail.LatestOccurrence.Frames);
        var frame = detail.LatestOccurrence.Frames[0];
        Assert.IsTrue(frame.IsResolved);
        Assert.AreEqual("submitOrder", frame.FunctionName);
        Assert.AreEqual("src/app/checkout/checkout.component.ts", frame.FilePath);
        Assert.AreEqual(4, frame.LineNumber);
        Assert.AreEqual("    throw new Error('boom');", frame.ContextLine);

        // 3. Resolve in 1.0.0
        var resolveResp = await _client.PatchAsJsonAsync(
            $"/api/issues/{issue.Id}/status",
            new UpdateIssueStatusRequest(ExceptionIssueStatus.Resolved, "1.0.0")
        );
        Assert.AreEqual(HttpStatusCode.OK, resolveResp.StatusCode);
        var resolved = await resolveResp.Content.ReadFromJsonAsync<ExceptionIssueSummaryDto>();
        Assert.AreEqual(ExceptionIssueStatus.Resolved, resolved?.Status);

        // 4. Upload same map for 1.1.0 and ingest same error -> auto-reopens & flags regression!
        var upload110Req = new HttpRequestMessage(HttpMethod.Post, "/api/sourcemaps")
        {
            Content = JsonContent.Create(
                new UploadSourceMapRequest(app.Id, "1.1.0", "chunk-ABC110.js", SampleSourceMapJson)
            ),
        };
        upload110Req.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var upload110Resp = await anonClient.SendAsync(upload110Req);
        Assert.AreEqual(HttpStatusCode.Created, upload110Resp.StatusCode);

        await IngestExceptionAsync(
            anonClient,
            key.PlaintextKey,
            "1.1.0",
            "Error: boom\n    at t (https://shop.local/chunk-ABC110.js:1:21)",
            breadcrumbs
        );

        var regressedDetail = await _client.GetFromJsonAsync<ExceptionIssueDetailDto>(
            $"/api/issues/{issue.Id}"
        );
        Assert.IsNotNull(regressedDetail);
        Assert.AreEqual(ExceptionIssueStatus.Open, regressedDetail.Issue.Status);
        Assert.IsTrue(regressedDetail.Issue.IsRegressed);
        Assert.AreEqual(1, regressedDetail.Issue.RegressionCount);
        Assert.AreEqual(3, regressedDetail.Issue.OccurrenceCount);
    }

    [TestMethod]
    public async Task HybridBrowserRelay_AcceptsTelemetryAndPersistsToSelfMonitorApp()
    {
        await RegisterAndAuthorizeAsync();

        var relayResp = await _client.PostAsJsonAsync(
            "/api/_lenser/ingest",
            new LenserBatchPayload(
                AppVersion: "0.1.0",
                Exceptions:
                [
                    new LenserExceptionPayload(
                        "TypeError",
                        "Relay browser test error",
                        "at handler (https://localhost/main.js:1:10)",
                        SourceRole: LenserSourceRole.AngularClient
                    ),
                ]
            )
        );
        Assert.AreEqual(HttpStatusCode.Accepted, relayResp.StatusCode);

        var shipper = _factory.Services.GetRequiredService<LenserBatchShipperService>();
        await shipper.FlushNowAsync();

        var issues = await _client.GetFromJsonAsync<PagedResultDto<ExceptionIssueSummaryDto>>(
            "/api/issues?search=Relay%20browser%20test%20error"
        );
        Assert.IsNotNull(issues);
        Assert.IsGreaterThan(0, issues.TotalCount);
    }

    private static async Task IngestExceptionAsync(
        HttpClient client,
        string key,
        string appVersion,
        string stackTrace,
        string breadcrumbs
    )
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: appVersion,
                    Exceptions:
                    [
                        new IngestExceptionItem(
                            ExceptionType: "Error",
                            Message: "boom",
                            StackTrace: stackTrace,
                            BreadcrumbsJson: breadcrumbs,
                            SourceRole: TelemetrySourceRole.AngularClient,
                            BrowserUrl: "https://shop.local/checkout",
                            AppVersion: appVersion
                        ),
                    ]
                )
            ),
        };
        req.Headers.Add("X-Lenser-Key", key);
        var resp = await client.SendAsync(req);
        Assert.AreEqual(HttpStatusCode.Accepted, resp.StatusCode);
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
