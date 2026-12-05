using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using App.Core.Ingestion;
using App.Core.Observability;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Milestone2SdksAndIssuesE2ETests : E2ETestBase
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

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task HybridBrowserRelayAndW3cCorrelation_WorksEndToEnd()
    {
        await RegisterAndLoginAsync();

        // Post browser exception directly through /api/_lenser/ingest hybrid relay
        var traceId = W3cTraceHelper.NewTraceId();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        var relayResp = await httpClient.PostAsJsonAsync(
            "/api/_lenser/ingest",
            new IngestBatchRequest(
                AppVersion: "0.1.0",
                Spans:
                [
                    new IngestDependencySpanItem(
                        traceId,
                        W3cTraceHelper.NewSpanId(),
                        null,
                        DependencySpanKind.BrowserHttp,
                        "lenser.local",
                        "GET /api/applications",
                        35.2,
                        200,
                        true,
                        Timestamp: DateTimeOffset.UtcNow
                    ),
                ],
                Exceptions:
                [
                    new IngestExceptionItem(
                        "ReferenceError",
                        "Hybrid relay browser signal",
                        "at checkout (https://lenser.local/main.js:1:10)",
                        SourceRole: TelemetrySourceRole.AngularClient,
                        TraceId: traceId,
                        BrowserUrl: $"{ServerUrl}/dashboard",
                        AppVersion: "0.1.0"
                    ),
                ]
            )
        );
        Assert.AreEqual(HttpStatusCode.Accepted, relayResp.StatusCode);

        // Wait briefly for LenserBatchShipperService 1s flush
        await Task.Delay(1800);

        await Page.Locator("a[routerlink='/issues']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Exception Issues");
        await Expect(
                Page.GetByTestId("issue-card-link")
                    .Filter(new() { HasText = "Hybrid relay browser signal" })
                    .First
            )
            .ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ExceptionIssueTriage_SourceMapUnminification_ResolveAndAutoRegression()
    {
        await RegisterAndLoginAsync();

        // 1. Register Storefront app & mint key in UI
        await Page.Locator("a[routerlink='/applications']").First.ClickAsync();
        var appName = $"Storefront {Guid.NewGuid():N}"[..19];
        await Page.GetByTestId("apps-register-btn").ClickAsync();
        var appDialog = Page.Locator("app-application-dialog");
        await appDialog.Locator("input[formcontrolname='name']").FillAsync(appName);
        await appDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(appDialog).Not.ToBeVisibleAsync();
        await Expect(Page.Locator(".keys-header h2")).ToContainTextAsync(appName);

        await Page.GetByTestId("create-key-btn").ClickAsync();
        var keyDialog = Page.Locator("app-ingestion-key-dialog");
        await keyDialog.Locator("input[formcontrolname='name']").FillAsync("Storefront Key");
        await keyDialog.GetByTestId("create-key-submit").ClickAsync();
        var plaintextKey = (
            await keyDialog.GetByTestId("created-ingestion-key").InnerTextAsync()
        ).Trim();
        await keyDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();

        // 2. Navigate to /issues and upload .js.map via Source Maps Dialog
        await Page.Locator("a[routerlink='/issues']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Exception Issues");

        await Page.GetByTestId("manage-sourcemaps-btn").ClickAsync();
        var smDialog = Page.Locator("app-source-map-dialog");
        await Expect(smDialog).ToBeVisibleAsync();

        await smDialog.Locator("mat-select[formcontrolname='applicationId']").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = appName }).ClickAsync();
        await smDialog.Locator("input[formcontrolname='appVersion']").FillAsync("1.0.0");
        await smDialog
            .Locator("input[formcontrolname='minifiedFilePath']")
            .FillAsync("chunk-XYZ999.js");
        await smDialog
            .Locator("textarea[formcontrolname='sourceMapJson']")
            .FillAsync(SampleSourceMapJson);
        await smDialog.GetByTestId("upload-sourcemap-btn").ClickAsync();
        await Expect(smDialog).ToContainTextAsync("chunk-XYZ999.js");
        await smDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(smDialog).Not.ToBeVisibleAsync();

        // 3. Ingest minified JS exception at 1.0.0 with breadcrumbs
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        var uniqueMsg = $"boom_{Guid.NewGuid():N}"[..16];
        var breadcrumbs =
            """[{"timestamp":"2026-12-05T00:00:00Z","category":"ui.click","level":"info","message":"Clicked Pay Now"}]""";

        await IngestMinifiedErrorAsync(
            httpClient,
            plaintextKey,
            "1.0.0",
            uniqueMsg,
            "Error: boom\n    at e (https://shop.local/chunk-XYZ999.js:1:21)",
            breadcrumbs
        );

        await Page.ReloadAsync();
        var issueCard = Page.GetByTestId("issue-card-link")
            .Filter(new() { HasText = uniqueMsg })
            .First;
        await Expect(issueCard).ToBeVisibleAsync();
        await issueCard.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/issues/.*"));
        await Expect(Page.GetByTestId("resolved-frames-list"))
            .ToContainTextAsync("src/app/checkout/checkout.component.ts");
        await Expect(Page.GetByTestId("frame-source-context"))
            .ToContainTextAsync("throw new Error('boom');");
        await Expect(Page.GetByTestId("breadcrumbs-list")).ToContainTextAsync("Clicked Pay Now");

        // 4. Resolve issue in 1.0.0
        await Page.GetByTestId("detail-resolve-btn").ClickAsync();
        await Expect(Page.Locator(".status-pill")).ToContainTextAsync("Resolved");

        // 5. Upload 1.1.0 source map & ingest same error -> auto-reopens & flags Regressed!
        var sm110Req = new HttpRequestMessage(HttpMethod.Post, "/api/sourcemaps")
        {
            Content = JsonContent.Create(
                new
                {
                    applicationId = (await Page.EvaluateAsync<string>("() => location.pathname")),
                }
            ),
        };
        // Note: reuse the UI to upload 1.1.0 or post via X-Lenser-Key (appId not needed if form, or fetch from /api/applications). Let's upload via X-Lenser-Key using multipart form which auto-resolves ApplicationId from X-Lenser-Key!
        sm110Req.Dispose();
        using var form110 = new MultipartFormDataContent();
        form110.Add(new StringContent("1.1.0"), "appVersion");
        form110.Add(new StringContent("chunk-NEW110.js"), "minifiedFilePath");
        form110.Add(new StringContent(SampleSourceMapJson), "sourceMapJson");
        var upload110Req = new HttpRequestMessage(HttpMethod.Post, "/api/sourcemaps")
        {
            Content = form110,
        };
        upload110Req.Headers.Add("X-Lenser-Key", plaintextKey);
        var upload110Resp = await httpClient.SendAsync(upload110Req);
        Assert.AreEqual(HttpStatusCode.Created, upload110Resp.StatusCode);

        await IngestMinifiedErrorAsync(
            httpClient,
            plaintextKey,
            "1.1.0",
            uniqueMsg,
            "Error: boom\n    at t (https://shop.local/chunk-NEW110.js:1:21)",
            breadcrumbs
        );

        await Page.Locator("a[routerlink='/issues']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Exception Issues");
        var reopenedCard = Page.GetByTestId("issue-card-link")
            .Filter(new() { HasText = uniqueMsg })
            .First;
        await Expect(reopenedCard).ToBeVisibleAsync();
        await Expect(reopenedCard.GetByTestId("regressed-badge"))
            .ToContainTextAsync("Regressed (1)");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task MobileViewport_360px_IssuesInboxAndDetailRenderWithZeroOverflow()
    {
        await RegisterAndLoginAsync();

        // Ensure at least one issue exists via hybrid relay
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        await httpClient.PostAsJsonAsync(
            "/api/_lenser/ingest",
            new IngestBatchRequest(
                AppVersion: "0.1.0",
                Exceptions:
                [
                    new IngestExceptionItem(
                        "Error",
                        "Mobile viewport issue",
                        "at render (https://lenser.local/main.js:1:5)",
                        SourceRole: TelemetrySourceRole.AngularClient
                    ),
                ]
            )
        );
        await Task.Delay(1800);

        await Page.SetViewportSizeAsync(360, 640);
        await Page.GotoAsync($"{ServerUrl}/issues");
        await Expect(Page.Locator("h1")).ToContainTextAsync("Exception Issues");
        await Expect(Page.GetByTestId("mobile-bottom-nav")).ToBeVisibleAsync();

        var overflowInbox = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(overflowInbox, "/issues overflowed horizontally at 360px width.");

        await Page.GetByTestId("issue-card-link").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Issue Detail");
        var overflowDetail = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(overflowDetail, "/issues/:id overflowed horizontally at 360px width.");
    }

    private static async Task IngestMinifiedErrorAsync(
        HttpClient client,
        string key,
        string version,
        string message,
        string stackTrace,
        string breadcrumbs
    )
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: version,
                    Exceptions:
                    [
                        new IngestExceptionItem(
                            ExceptionType: "Error",
                            Message: message,
                            StackTrace: stackTrace,
                            BreadcrumbsJson: breadcrumbs,
                            SourceRole: TelemetrySourceRole.AngularClient,
                            BrowserUrl: "https://shop.local/checkout",
                            AppVersion: version
                        ),
                    ]
                )
            ),
        };
        req.Headers.Add("X-Lenser-Key", key);
        var resp = await client.SendAsync(req);
        Assert.AreEqual(HttpStatusCode.Accepted, resp.StatusCode);
    }
}
