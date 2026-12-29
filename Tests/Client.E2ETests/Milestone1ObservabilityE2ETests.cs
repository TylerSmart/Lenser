using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using App.Core.Ingestion;
using App.Core.Observability;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Milestone1ObservabilityE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task BuiltInSelfMonitoring_SeedsLenserAppAndCapturesApiTrafficWithoutRecursion()
    {
        await RegisterAndLoginAsync();

        var lenserCard = Page.Locator("mat-card.app-card", new() { HasText = "Lenser" });
        await Expect(lenserCard).ToBeVisibleAsync();
        await Expect(lenserCard).ToContainTextAsync("System Self-Monitor");
        var healthPill = lenserCard.Locator(".health-pill");
        await Expect(healthPill).ToHaveTextAsync("Healthy");
        var healthPillBox = await healthPill.BoundingBoxAsync();
        Assert.IsNotNull(healthPillBox);
        Assert.IsLessThan(
            32,
            healthPillBox.Height,
            $"Health pill should stay single-line, got height {healthPillBox.Height}"
        );

        // Wait briefly for SelfMonitorBackgroundService 1s flush interval
        await Task.Delay(1800);

        await Page.Locator("a[routerlink='/explorer']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Logs, Requests & Endpoints Explorer");

        var rows = Page.GetByTestId("explorer-request-row");
        await Expect(rows.First).ToBeVisibleAsync();

        var allText = await Page.Locator("body").InnerTextAsync();
        Assert.IsFalse(
            allText.Contains("/api/ingest", StringComparison.OrdinalIgnoreCase),
            "Self-monitoring anti-recursion must never record /api/ingest requests."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task EndToEndTraceWaterfall_MintKeyIngestBatchInspectRedactedRequestAndWaterfall()
    {
        await RegisterAndLoginAsync();

        // 1. Create Application & Mint Ingestion Key in UI
        await Page.Locator("a[routerlink='/applications']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Applications");

        var appName = $"Checkout API {Guid.NewGuid():N}"[..22];
        await Page.GetByTestId("apps-register-btn").ClickAsync();
        var appDialog = Page.Locator("app-application-dialog");
        await Expect(appDialog).ToBeVisibleAsync();
        await appDialog.Locator("input[formcontrolname='name']").FillAsync(appName);
        await appDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(appDialog).Not.ToBeVisibleAsync();

        await Expect(Page.Locator("h2", new() { HasText = appName })).ToBeVisibleAsync();
        await Page.GetByTestId("create-key-btn").ClickAsync();
        var keyDialog = Page.Locator("app-ingestion-key-dialog");
        await Expect(keyDialog).ToBeVisibleAsync();
        await keyDialog.Locator("input[formcontrolname='name']").FillAsync("E2E Checkout Key");
        await keyDialog.GetByTestId("create-key-submit").ClickAsync();

        var secretEl = keyDialog.GetByTestId("created-ingestion-key");
        await Expect(secretEl).ToBeVisibleAsync();
        var plaintextKey = (await secretEl.InnerTextAsync()).Trim();
        Assert.StartsWith("lns_in_", plaintextKey);

        await keyDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(keyDialog).Not.ToBeVisibleAsync();

        // 2. Post multi-span W3C batch via /api/ingest
        var traceId = W3cTraceHelper.NewTraceId();
        var browserSpanId = W3cTraceHelper.NewSpanId();
        var apiSpanId = W3cTraceHelper.NewSpanId();
        var sqlSpanId = W3cTraceHelper.NewSpanId();
        var httpSpanId = W3cTraceHelper.NewSpanId();
        var t0 = DateTimeOffset.UtcNow.AddSeconds(-2);

        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "1.4.0",
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            TraceId: traceId,
                            SpanId: apiSpanId,
                            ParentSpanId: browserSpanId,
                            Timestamp: t0.AddMilliseconds(20),
                            Method: "POST",
                            RouteTemplate: "/api/checkout/.env",
                            Path: "/api/checkout/.env",
                            QueryString: "?token=raw-query-secret",
                            StatusCode: 401,
                            DurationMs: 145.0,
                            ClientIp: "203.0.113.42",
                            UserAgent: "Mozilla/5.0",
                            RequestHeadersJson: """{"Authorization":"Bearer super-secret-jwt","Accept":"application/json"}""",
                            RequestContentType: "application/json",
                            RequestBody: """{"password":"top-secret-pw","item":"espresso"}"""
                        ),
                    ],
                    Spans:
                    [
                        new IngestDependencySpanItem(
                            TraceId: traceId,
                            SpanId: browserSpanId,
                            ParentSpanId: null,
                            SpanKind: DependencySpanKind.BrowserHttp,
                            Target: "api.checkout.local",
                            OperationName: "POST /api/checkout/.env",
                            DurationMs: 180.0,
                            StatusCode: 401,
                            Success: false,
                            Timestamp: t0
                        ),
                        new IngestDependencySpanItem(
                            TraceId: traceId,
                            SpanId: sqlSpanId,
                            ParentSpanId: apiSpanId,
                            SpanKind: DependencySpanKind.EfCoreSql,
                            Target: "CheckoutDb",
                            OperationName: "SELECT * FROM Orders",
                            DurationMs: 18.5,
                            Success: true,
                            MetadataJson: """{"command":"SELECT * FROM Orders"}""",
                            Timestamp: t0.AddMilliseconds(40)
                        ),
                        new IngestDependencySpanItem(
                            TraceId: traceId,
                            SpanId: httpSpanId,
                            ParentSpanId: apiSpanId,
                            SpanKind: DependencySpanKind.HttpClient,
                            Target: "stripe.example",
                            OperationName: "POST https://stripe.example/charge",
                            DurationMs: 44.0,
                            StatusCode: 200,
                            Success: true,
                            Timestamp: t0.AddMilliseconds(70)
                        ),
                    ],
                    Logs:
                    [
                        new IngestLogEntryItem(
                            TelemetrySourceRole.DotNetApi,
                            TelemetryLogLevel.Warning,
                            "CheckoutController",
                            "Checkout token rejected",
                            TraceId: traceId,
                            SpanId: apiSpanId,
                            Timestamp: t0.AddMilliseconds(50)
                        ),
                    ]
                )
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", plaintextKey);
        var ingestResp = await httpClient.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        // 3. Inspect in Explorer with Threat Probes Only + Redacted Request Detail Dialog
        await Page.Locator("a[routerlink='/explorer']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Logs, Requests & Endpoints Explorer");

        await Page.GetByTestId("threat-only-checkbox").Locator("input").ClickAsync();
        var matchingRow = Page.GetByTestId("explorer-request-row")
            .Filter(new() { HasText = "/api/checkout/.env" })
            .First;
        await Expect(matchingRow).ToBeVisibleAsync();
        await Expect(matchingRow).ToContainTextAsync("DotEnvProbe");
        await Expect(matchingRow).ToContainTextAsync("AuthFailure");

        await matchingRow.ClickAsync();
        var detailDialog = Page.Locator("app-request-detail-dialog");
        await Expect(detailDialog).ToBeVisibleAsync();

        var headersPre = detailDialog.GetByTestId("request-headers-pre");
        var bodyPre = detailDialog.GetByTestId("request-body-pre");
        await Expect(headersPre).ToContainTextAsync("[REDACTED]");
        await Expect(bodyPre).ToContainTextAsync("[REDACTED]");
        var dialogText = await detailDialog.InnerTextAsync();
        Assert.IsFalse(dialogText.Contains("super-secret-jwt", StringComparison.Ordinal));
        Assert.IsFalse(dialogText.Contains("top-secret-pw", StringComparison.Ordinal));
        Assert.IsFalse(dialogText.Contains("raw-query-secret", StringComparison.Ordinal));
        StringAssert.Contains(dialogText, $"TraceId: {traceId}");

        // 4. Open Trace Waterfall and verify all 4 spans + correlated log
        await detailDialog.GetByTestId("view-trace-waterfall-btn").ClickAsync();
        await Expect(Page)
            .ToHaveURLAsync(new System.Text.RegularExpressions.Regex($".*/traces/{traceId}.*"));
        await Expect(Page.Locator("h1")).ToContainTextAsync("Trace Waterfall");

        var spanRows = Page.GetByTestId("waterfall-span-row");
        await Expect(spanRows).ToHaveCountAsync(4);
        await spanRows.First.ClickAsync();
        var selectedRow = Page.Locator(".span-row.selected-span");
        await Expect(selectedRow).ToBeVisibleAsync();
        var timelineBox = await Page.GetByTestId("waterfall-timeline").BoundingBoxAsync();
        var selectedRowBox = await selectedRow.BoundingBoxAsync();
        Assert.IsNotNull(timelineBox);
        Assert.IsNotNull(selectedRowBox);
        Assert.IsGreaterThanOrEqualTo(
            timelineBox.Y - 0.5f,
            selectedRowBox.Y,
            "Selected span highlight clipped on top."
        );
        Assert.IsLessThanOrEqualTo(
            timelineBox.Y + timelineBox.Height + 0.5f,
            selectedRowBox.Y + selectedRowBox.Height,
            "Selected span highlight clipped on bottom."
        );

        var timelineText = await Page.GetByTestId("waterfall-timeline").InnerTextAsync();
        StringAssert.Contains(timelineText, "BrowserHttp");
        StringAssert.Contains(timelineText, "InboundRequest");
        StringAssert.Contains(timelineText, "EfCoreSql");
        StringAssert.Contains(timelineText, "HttpClient");

        await Expect(Page.GetByTestId("waterfall-log-row").First)
            .ToContainTextAsync("Checkout token rejected");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task RetentionAndStorageInspector_ConfigurePolicyAndPurgeExpiredTelemetryInUI()
    {
        await RegisterAndLoginAsync();

        // Register app & mint key via UI
        await Page.Locator("a[routerlink='/applications']").First.ClickAsync();
        await Page.GetByTestId("apps-register-btn").ClickAsync();
        var appDialog = Page.Locator("app-application-dialog");
        await appDialog
            .Locator("input[formcontrolname='name']")
            .FillAsync($"Retention UI {Guid.NewGuid():N}"[..20]);
        await appDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(appDialog).Not.ToBeVisibleAsync();

        await Page.GetByTestId("create-key-btn").ClickAsync();
        var keyDialog = Page.Locator("app-ingestion-key-dialog");
        await keyDialog.Locator("input[formcontrolname='name']").FillAsync("Retention Key");
        await keyDialog.GetByTestId("create-key-submit").ClickAsync();
        var plaintextKey = (
            await keyDialog.GetByTestId("created-ingestion-key").InnerTextAsync()
        ).Trim();
        await keyDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();

        // Ingest expired telemetry (-45 days)
        var oldTs = DateTimeOffset.UtcNow.AddDays(-45);
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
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
                            "/legacy",
                            "/legacy",
                            null,
                            200,
                            5.0
                        ),
                    ],
                    Logs:
                    [
                        new IngestLogEntryItem(
                            TelemetrySourceRole.DotNetApi,
                            TelemetryLogLevel.Information,
                            "RetentionTest",
                            "Expired log entry",
                            Timestamp: oldTs
                        ),
                    ]
                )
            ),
        };
        req.Headers.Add("X-Lenser-Key", plaintextKey);
        var resp = await httpClient.SendAsync(req);
        Assert.AreEqual(HttpStatusCode.Accepted, resp.StatusCode);

        await Page.Locator("a[routerlink='/settings']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Retention & Storage Inspector");

        var expiredBadge = Page.GetByTestId("total-expired-rows");
        await Expect(expiredBadge).ToBeVisibleAsync();
        await Expect(expiredBadge).Not.ToContainTextAsync("Expired rows: 0");

        await Page.GetByTestId("purge-expired-btn").ClickAsync();
        await Page.Locator("app-confirm-dialog button", new() { HasText = "Purge" }).ClickAsync();
        await Expect(Page.GetByTestId("purge-result-banner")).ToBeVisibleAsync();
        await Expect(expiredBadge).ToContainTextAsync("Expired rows: 0");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task MobileViewport_360px_AllMilestone1ViewsRenderWithZeroOverflow()
    {
        await RegisterAndLoginAsync();
        await Page.SetViewportSizeAsync(360, 640);

        await Expect(Page.GetByTestId("mobile-bottom-nav")).ToBeVisibleAsync();

        foreach (
            var route in new[]
            {
                "/dashboard",
                "/explorer",
                "/traces",
                "/applications",
                "/settings",
            }
        )
        {
            await Page.GotoAsync($"{ServerUrl}{route}");
            await Expect(Page.Locator("h1")).ToBeVisibleAsync();
            await Expect(Page.GetByTestId("mobile-bottom-nav")).ToBeVisibleAsync();

            var hasOverflow = await Page.EvaluateAsync<bool>(
                "() => document.documentElement.scrollWidth > window.innerWidth + 1"
            );
            Assert.IsFalse(hasOverflow, $"Route '{route}' overflowed horizontally at 360px width.");
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task MaterialTablesAndPagination_ExplorerAndTracesPageCleanlyAcrossPages()
    {
        await RegisterAndLoginAsync();

        // 1. Register dedicated app & mint ingestion key
        await Page.Locator("a[routerlink='/applications']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Applications");

        var appName = $"Paged App {Guid.NewGuid():N}"[..20];
        await Page.GetByTestId("apps-register-btn").ClickAsync();
        var appDialog = Page.Locator("app-application-dialog");
        await appDialog.Locator("input[formcontrolname='name']").FillAsync(appName);
        await appDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(appDialog).Not.ToBeVisibleAsync();

        await Page.GetByTestId("create-key-btn").ClickAsync();
        var keyDialog = Page.Locator("app-ingestion-key-dialog");
        await keyDialog.Locator("input[formcontrolname='name']").FillAsync("Pagination Key");
        await keyDialog.GetByTestId("create-key-submit").ClickAsync();
        var plaintextKey = (
            await keyDialog.GetByTestId("created-ingestion-key").InnerTextAsync()
        ).Trim();
        await keyDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(keyDialog).Not.ToBeVisibleAsync();

        // 2. Ingest 15 distinct requests/traces
        var now = DateTimeOffset.UtcNow;
        var requests = Enumerable
            .Range(1, 15)
            .Select(i => new IngestInboundRequestItem(
                TraceId: W3cTraceHelper.NewTraceId(),
                SpanId: W3cTraceHelper.NewSpanId(),
                ParentSpanId: null,
                Timestamp: now.AddSeconds(-15 + i),
                Method: "GET",
                RouteTemplate: $"/api/paged-item-{i:D2}",
                Path: $"/api/paged-item-{i:D2}",
                QueryString: null,
                StatusCode: 200,
                DurationMs: 12.0 + i
            ))
            .ToList();

        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(new IngestBatchRequest(Requests: requests)),
        };
        ingestReq.Headers.Add("X-Lenser-Key", plaintextKey);
        var ingestResp = await httpClient.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        // Isolate global application filter to the newly created app
        await Page.Locator("#shell-app-select").ClickAsync();
        await Page.GetByTestId("shell-app-option-all").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = appName }).ClickAsync();
        await Page.Keyboard.PressAsync("Escape");

        // 3. Verify Explorer renders mat-table + mat-paginator and pages 10 + 5
        await Page.Locator("a[routerlink='/explorer']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Logs, Requests & Endpoints Explorer");
        await Expect(Page.Locator("table.mat-mdc-table").First).ToBeVisibleAsync();

        var explorerPaginator = Page.GetByTestId("explorer-requests-paginator");
        await Expect(explorerPaginator).ToBeVisibleAsync();
        await explorerPaginator.Locator(".mat-mdc-paginator-page-size-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "10" }).First.ClickAsync();

        var explorerRows = Page.GetByTestId("explorer-request-row");
        await Expect(explorerRows).ToHaveCountAsync(10);
        await explorerPaginator.Locator("button.mat-mdc-paginator-navigation-next").ClickAsync();
        await Expect(explorerRows).ToHaveCountAsync(5);

        // 4. Verify Traces renders mat-table + mat-paginator and pages 10 + 5
        await Page.Locator("a[routerlink='/traces']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Distributed Traces");
        await Expect(Page.Locator("table.mat-mdc-table").First).ToBeVisibleAsync();

        var tracesPaginator = Page.GetByTestId("traces-paginator");
        await Expect(tracesPaginator).ToBeVisibleAsync();
        await tracesPaginator.Locator(".mat-mdc-paginator-page-size-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "10" }).First.ClickAsync();

        var traceRows = Page.GetByTestId("trace-table-row");
        await Expect(traceRows).ToHaveCountAsync(10);
        await tracesPaginator.Locator("button.mat-mdc-paginator-navigation-next").ClickAsync();
        await Expect(traceRows).ToHaveCountAsync(5);

        // 5. Verify 360px mobile viewport has zero horizontal overflow with mat-table + mat-paginator
        await Page.SetViewportSizeAsync(360, 640);
        await Expect(Page.GetByTestId("mobile-bottom-nav")).ToBeVisibleAsync();
        var overflowTraces = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(
            overflowTraces,
            "/traces mat-table/paginator overflowed horizontally at 360px."
        );

        await Page.GotoAsync($"{ServerUrl}/explorer");
        await Expect(Page.Locator("h1")).ToContainTextAsync("Logs, Requests & Endpoints Explorer");
        await Expect(Page.GetByTestId("explorer-request-row").First).ToBeVisibleAsync();
        var overflowExplorer = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(
            overflowExplorer,
            "/explorer mat-table/paginator overflowed horizontally at 360px."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task ApplicationHealthWarning_DisplaysActionableSignalsDeepLinksAndRecoversWhenResolved()
    {
        await RegisterAndLoginAsync();

        // 1. Register dedicated app & mint ingestion key
        await Page.Locator("a[routerlink='/applications']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Applications");

        var appName = $"Payments {Guid.NewGuid():N}"[..20];
        await Page.GetByTestId("apps-register-btn").ClickAsync();
        var appDialog = Page.Locator("app-application-dialog");
        await appDialog.Locator("input[formcontrolname='name']").FillAsync(appName);
        await appDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(appDialog).Not.ToBeVisibleAsync();

        await Page.GetByTestId("create-key-btn").ClickAsync();
        var keyDialog = Page.Locator("app-ingestion-key-dialog");
        await keyDialog.Locator("input[formcontrolname='name']").FillAsync("Payments Key");
        await keyDialog.GetByTestId("create-key-submit").ClickAsync();
        var plaintextKey = (
            await keyDialog.GetByTestId("created-ingestion-key").InnerTextAsync()
        ).Trim();
        await keyDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(keyDialog).Not.ToBeVisibleAsync();

        // 2. Ingest one HTTP 500 request -> produces Warning health status with actionable HTTP 5xx diagnostic
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        var http500Req = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "1.0.0",
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            TraceId: W3cTraceHelper.NewTraceId(),
                            SpanId: W3cTraceHelper.NewSpanId(),
                            ParentSpanId: null,
                            Timestamp: DateTimeOffset.UtcNow,
                            Method: "GET",
                            RouteTemplate: "/api/payments/charge",
                            Path: "/api/payments/charge",
                            QueryString: null,
                            StatusCode: 500,
                            DurationMs: 42.5
                        ),
                    ]
                )
            ),
        };
        http500Req.Headers.Add("X-Lenser-Key", plaintextKey);
        var http500Resp = await httpClient.SendAsync(http500Req);
        Assert.AreEqual(HttpStatusCode.Accepted, http500Resp.StatusCode);

        // 3. Open /dashboard -> verify Warning badge, diagnostic callout reason, and actionable 5xx deep-link chip
        await Page.Locator("a[routerlink='/dashboard']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Observability Overview");

        var paymentsCard = Page.Locator("mat-card.app-card", new() { HasText = appName });
        await Expect(paymentsCard).ToBeVisibleAsync();
        await Expect(paymentsCard.Locator(".health-pill")).ToHaveTextAsync("Warning");

        var callout = paymentsCard.GetByTestId("app-health-callout");
        await Expect(callout).ToBeVisibleAsync();
        await Expect(callout).ToContainTextAsync("/api/payments/charge (500)");

        var httpChip = paymentsCard
            .GetByTestId("app-health-signal-chip")
            .Filter(new() { HasText = "1 HTTP 5xx" });
        await Expect(httpChip).ToBeVisibleAsync();

        // Verify 360px mobile viewport renders warning callout & signal chips with zero overflow
        await Page.SetViewportSizeAsync(360, 640);
        var overflowAt360 = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(overflowAt360, "/dashboard warning card overflowed horizontally at 360px.");
        await Page.SetViewportSizeAsync(1280, 800);

        // 4. Click "1 HTTP 5xx" chip -> lands on /explorer pre-filtered to 5xx for Payments
        await httpChip.ClickAsync();
        await Expect(Page)
            .ToHaveURLAsync(new System.Text.RegularExpressions.Regex(".*/explorer.*"));
        await Expect(
                Page.GetByTestId("explorer-request-row")
                    .Filter(new() { HasText = "/api/payments/charge" })
                    .First
            )
            .ToBeVisibleAsync();

        // 5. Register a second app with an open exception -> triage issue + incident -> recovers to Healthy
        await Page.Locator("#shell-app-select").ClickAsync();
        await Page.GetByTestId("shell-app-option-all").ClickAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Page.Locator("a[routerlink='/applications']").First.ClickAsync();

        var billingApp = $"Billing {Guid.NewGuid():N}"[..19];
        await Page.GetByTestId("apps-register-btn").ClickAsync();
        var billingDialog = Page.Locator("app-application-dialog");
        await billingDialog.Locator("input[formcontrolname='name']").FillAsync(billingApp);
        await billingDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(billingDialog).Not.ToBeVisibleAsync();

        var billingItemCard = Page.Locator(
            "mat-card.app-item-card",
            new() { HasText = billingApp }
        );
        await billingItemCard.GetByTestId("app-select-btn").ClickAsync();
        await Page.GetByTestId("create-key-btn").ClickAsync();
        var billingKeyDialog = Page.Locator("app-ingestion-key-dialog");
        await billingKeyDialog.Locator("input[formcontrolname='name']").FillAsync("Billing Key");
        await billingKeyDialog.GetByTestId("create-key-submit").ClickAsync();
        var billingKey = (
            await billingKeyDialog.GetByTestId("created-ingestion-key").InnerTextAsync()
        ).Trim();
        await billingKeyDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(billingKeyDialog).Not.ToBeVisibleAsync();

        var excReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "1.0.0",
                    Exceptions:
                    [
                        new IngestExceptionItem(
                            ExceptionType: "InvalidOperationException",
                            Message: "Billing Redis pool exhausted",
                            StackTrace: "at BillingService.ReserveAsync() in BillingService.cs:line 42",
                            SourceRole: TelemetrySourceRole.DotNetApi,
                            AppVersion: "1.0.0"
                        ),
                    ]
                )
            ),
        };
        excReq.Headers.Add("X-Lenser-Key", billingKey);
        var excResp = await httpClient.SendAsync(excReq);
        Assert.AreEqual(HttpStatusCode.Accepted, excResp.StatusCode);

        await Page.Locator("a[routerlink='/dashboard']").First.ClickAsync();
        var billingCard = Page.Locator("mat-card.app-card", new() { HasText = billingApp });
        await Expect(billingCard.GetByTestId("app-health-callout"))
            .ToContainTextAsync("Billing Redis pool exhausted");

        // Resolve the open issue via its chip deep-link
        await billingCard
            .GetByTestId("app-health-signal-chip")
            .Filter(new() { HasText = "1 open issue" })
            .ClickAsync();
        await Expect(Page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(".*/issues.*"));
        var issueRow = Page.GetByTestId("issue-card-link")
            .Filter(new() { HasText = "Billing Redis pool exhausted" })
            .First;
        await Expect(issueRow).ToBeVisibleAsync();
        await issueRow.GetByTestId("resolve-issue-btn").ClickAsync();
        await Expect(issueRow).Not.ToBeVisibleAsync();

        // Resolve the auto-triggered active incident via its chip deep-link -> card recovers to Healthy
        await Page.Locator("#shell-app-select").ClickAsync();
        await Page.GetByTestId("shell-app-option-all").ClickAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Page.Locator("a[routerlink='/dashboard']").First.ClickAsync();
        billingCard = Page.Locator("mat-card.app-card", new() { HasText = billingApp });
        var incidentChip = billingCard
            .GetByTestId("app-health-signal-chip")
            .Filter(new() { HasText = "1 active incident" });
        await Expect(incidentChip).ToBeVisibleAsync();
        await incidentChip.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(".*/alarms.*"));
        var incidentRow = Page.GetByTestId("incident-card")
            .Filter(new() { HasText = "Billing Redis pool exhausted" })
            .First;
        await Expect(incidentRow).ToBeVisibleAsync();
        await incidentRow.GetByTestId("resolve-incident-btn").ClickAsync();
        await Expect(incidentRow).ToContainTextAsync("Resolved");

        await Page.Locator("#shell-app-select").ClickAsync();
        await Page.GetByTestId("shell-app-option-all").ClickAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Page.Locator("a[routerlink='/dashboard']").First.ClickAsync();
        var recoveredCard = Page.Locator("mat-card.app-card", new() { HasText = billingApp });
        await Expect(recoveredCard).ToBeVisibleAsync();
        await Expect(recoveredCard.Locator(".health-pill")).ToHaveTextAsync("Healthy");
        await Expect(recoveredCard.GetByTestId("app-health-callout")).Not.ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task MultiSelectApplicationFilter_ScopesDashboardAndExplorerToMultipleSelectedApps()
    {
        await RegisterAndLoginAsync();

        var token = await Page.EvaluateAsync<string?>(
            """
            () => {
                for (let i = 0; i < window.localStorage.length; i++) {
                    const k = window.localStorage.key(i);
                    if (k && k.endsWith('-token')) return window.localStorage.getItem(k);
                }
                return null;
            }
            """
        );
        Assert.IsFalse(string.IsNullOrWhiteSpace(token));

        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var alphaName = $"AlphaSvc {suffix}";
        var betaName = $"BetaSvc {suffix}";
        var gammaName = $"GammaSvc {suffix}";

        async Task CreateAndSeedAppAsync(string name, string path)
        {
            var appResp = await httpClient.PostAsJsonAsync(
                "/api/applications",
                new App.Core.Applications.CreateApplicationRequest(
                    name,
                    ApplicationEnvironment.Production
                )
            );
            Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
            var app =
                await appResp.Content.ReadFromJsonAsync<App.Core.Applications.ApplicationDto>();
            Assert.IsNotNull(app);

            var keyResp = await httpClient.PostAsJsonAsync(
                $"/api/applications/{app.Id}/keys",
                new App.Core.Applications.CreateIngestionKeyRequest($"{name} Key")
            );
            var key =
                await keyResp.Content.ReadFromJsonAsync<App.Core.Applications.CreatedIngestionKeyDto>();
            Assert.IsNotNull(key);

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
                                path,
                                path,
                                null,
                                200,
                                15.0
                            ),
                        ]
                    )
                ),
            };
            ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
            var ingestResp = await httpClient.SendAsync(ingestReq);
            Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);
        }

        await CreateAndSeedAppAsync(alphaName, "/api/alpha-check");
        await CreateAndSeedAppAsync(betaName, "/api/beta-check");
        await CreateAndSeedAppAsync(gammaName, "/api/gamma-check");

        await Page.ReloadAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Observability Overview");

        // Open multi-select dropdown: All Applications and every app checkbox start checked
        var appSelect = Page.Locator("#shell-app-select");
        await appSelect.ClickAsync();

        var alphaOption = Page.Locator("mat-option", new() { HasText = alphaName });
        var betaOption = Page.Locator("mat-option", new() { HasText = betaName });
        var gammaOption = Page.Locator("mat-option", new() { HasText = gammaName });
        var allOption = Page.GetByTestId("shell-app-option-all");

        await Expect(allOption).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(alphaOption).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(betaOption).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(gammaOption).ToHaveAttributeAsync("aria-selected", "true");

        // Deselect a single app (GammaSvc) -> All Applications unchecks, Alpha/Beta stay checked
        await gammaOption.ClickAsync();
        await Expect(gammaOption).ToHaveAttributeAsync("aria-selected", "false");
        await Expect(allOption).ToHaveAttributeAsync("aria-selected", "false");
        await Expect(alphaOption).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(betaOption).ToHaveAttributeAsync("aria-selected", "true");

        await Page.Keyboard.PressAsync("Escape");
        await Expect(allOption).ToHaveCountAsync(0);
        await Expect(Page.Locator("mat-card.app-card", new() { HasText = alphaName }))
            .ToBeVisibleAsync();
        await Expect(Page.Locator("mat-card.app-card", new() { HasText = betaName }))
            .ToBeVisibleAsync();
        await Expect(Page.Locator("mat-card.app-card", new() { HasText = gammaName }))
            .ToHaveCountAsync(0);

        // Toggle All Applications ON -> checks all; toggle All Applications OFF -> unchecks all
        await appSelect.ClickAsync();
        await allOption.ClickAsync();
        await Expect(allOption).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(gammaOption).ToHaveAttributeAsync("aria-selected", "true");

        await allOption.ClickAsync();
        await Expect(allOption).ToHaveAttributeAsync("aria-selected", "false");
        await Expect(alphaOption).ToHaveAttributeAsync("aria-selected", "false");
        await Expect(betaOption).ToHaveAttributeAsync("aria-selected", "false");
        await Expect(gammaOption).ToHaveAttributeAsync("aria-selected", "false");

        // Pick AlphaSvc + BetaSvc cleanly from unchecked state
        await alphaOption.ClickAsync();
        await betaOption.ClickAsync();
        await Expect(alphaOption).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(betaOption).ToHaveAttributeAsync("aria-selected", "true");

        await Page.Keyboard.PressAsync("Escape");
        await Expect(allOption).ToHaveCountAsync(0);
        await Expect(appSelect).ToContainTextAsync($"{alphaName}, {betaName}");

        // Dashboard shows AlphaSvc and BetaSvc cards while excluding GammaSvc and Lenser
        await Expect(Page.Locator("mat-card.app-card", new() { HasText = alphaName }))
            .ToBeVisibleAsync();
        await Expect(Page.Locator("mat-card.app-card", new() { HasText = betaName }))
            .ToBeVisibleAsync();
        await Expect(Page.Locator("mat-card.app-card", new() { HasText = gammaName }))
            .ToHaveCountAsync(0);
        await Expect(Page.Locator("mat-card.app-card", new() { HasText = "Lenser" }))
            .ToHaveCountAsync(0);

        // Verify 360px mobile viewport renders cleanly with 2 apps selected
        await Page.SetViewportSizeAsync(360, 640);
        var overflowAt360 = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(overflowAt360, "/dashboard multi-select overflowed at 360px width.");
        await Page.SetViewportSizeAsync(1280, 720);

        // Navigate to Explorer and verify rows from AlphaSvc & BetaSvc are included while GammaSvc is excluded
        await Page.Locator("a[routerlink='/explorer']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Logs, Requests & Endpoints Explorer");
        await Expect(
                Page.GetByTestId("explorer-request-row")
                    .Filter(new() { HasText = "/api/alpha-check" })
            )
            .ToBeVisibleAsync();
        await Expect(
                Page.GetByTestId("explorer-request-row")
                    .Filter(new() { HasText = "/api/beta-check" })
            )
            .ToBeVisibleAsync();
        await Expect(
                Page.GetByTestId("explorer-request-row")
                    .Filter(new() { HasText = "/api/gamma-check" })
            )
            .ToHaveCountAsync(0);

        // Clicking All Applications checks every option and restores all apps after closing
        await appSelect.ClickAsync();
        await allOption.ClickAsync();
        await Expect(allOption).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(gammaOption).ToHaveAttributeAsync("aria-selected", "true");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(appSelect).ToContainTextAsync("All Applications");
        await Page.Locator(".search-field input").FillAsync("/api/gamma-check");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true }).ClickAsync();
        await Expect(
                Page.GetByTestId("explorer-request-row")
                    .Filter(new() { HasText = "/api/gamma-check" })
            )
            .ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task LargeCounts_FormatWithCommasAcrossDashboardExplorerAndRetentionPurge()
    {
        await RegisterAndLoginAsync();

        var appName = $"Comma App {Guid.NewGuid():N}"[..18];
        await Page.Locator("a[routerlink='/applications']").First.ClickAsync();
        await Page.GetByTestId("apps-register-btn").ClickAsync();
        var appDialog = Page.Locator("app-application-dialog");
        await appDialog.Locator("input[formcontrolname='name']").FillAsync(appName);
        await appDialog.Locator("button[type='submit']").ClickAsync();
        await Expect(appDialog).Not.ToBeVisibleAsync();

        await Page.GetByTestId("create-key-btn").ClickAsync();
        var keyDialog = Page.Locator("app-ingestion-key-dialog");
        await keyDialog.Locator("input[formcontrolname='name']").FillAsync("Comma Key");
        await keyDialog.GetByTestId("create-key-submit").ClickAsync();
        var plaintextKey = (
            await keyDialog.GetByTestId("created-ingestion-key").InnerTextAsync()
        ).Trim();
        await keyDialog.Locator("button", new() { HasText = "Done" }).ClickAsync();
        await Expect(keyDialog).Not.ToBeVisibleAsync();

        var oldTs = DateTimeOffset.UtcNow.AddDays(-45);
        var freshTs = DateTimeOffset.UtcNow.AddMinutes(-2);
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };

        // Seed 1,200 expired requests + 1,200 expired logs across 3 batches of 800 items (< 1,000 limit)
        for (var batch = 0; batch < 3; batch++)
        {
            var expiredRequests = Enumerable
                .Range(0, 400)
                .Select(i => new IngestInboundRequestItem(
                    W3cTraceHelper.NewTraceId(),
                    W3cTraceHelper.NewSpanId(),
                    null,
                    oldTs,
                    "GET",
                    $"/old-comma/{batch}/{i}",
                    $"/old-comma/{batch}/{i}",
                    null,
                    200,
                    4.0
                ))
                .ToList();
            var expiredLogs = Enumerable
                .Range(0, 400)
                .Select(i => new IngestLogEntryItem(
                    TelemetrySourceRole.DotNetApi,
                    TelemetryLogLevel.Information,
                    "CommaRetention",
                    $"Expired log {batch}-{i}",
                    Timestamp: oldTs
                ))
                .ToList();

            var expReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
            {
                Content = JsonContent.Create(
                    new IngestBatchRequest(Requests: expiredRequests, Logs: expiredLogs)
                ),
            };
            expReq.Headers.Add("X-Lenser-Key", plaintextKey);
            var expResp = await httpClient.SendAsync(expReq);
            Assert.AreEqual(HttpStatusCode.Accepted, expResp.StatusCode);
        }

        // Seed 1,200 fresh requests across 2 batches of 600 items for 24h overview & explorer checks
        for (var batch = 0; batch < 2; batch++)
        {
            var freshRequests = Enumerable
                .Range(0, 600)
                .Select(i => new IngestInboundRequestItem(
                    W3cTraceHelper.NewTraceId(),
                    W3cTraceHelper.NewSpanId(),
                    null,
                    freshTs,
                    "GET",
                    $"/fresh-comma/{batch}/{i}",
                    $"/fresh-comma/{batch}/{i}",
                    null,
                    200,
                    3.5
                ))
                .ToList();

            var freshReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
            {
                Content = JsonContent.Create(new IngestBatchRequest(Requests: freshRequests)),
            };
            freshReq.Headers.Add("X-Lenser-Key", plaintextKey);
            var freshResp = await httpClient.SendAsync(freshReq);
            Assert.AreEqual(HttpStatusCode.Accepted, freshResp.StatusCode);
        }

        // Navigate to Overview and isolate to the new app
        await Page.Locator("a[routerlink='/dashboard']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Observability Overview");

        await Page.Locator("#shell-app-select").ClickAsync();
        await Page.GetByTestId("shell-app-option-all").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = appName }).ClickAsync();
        await Page.Keyboard.PressAsync("Escape");

        var requestsKpiCard = Page.Locator("mat-card.kpi-card", new() { HasText = "Requests" });
        await Expect(requestsKpiCard.Locator(".kpi-value")).ToHaveTextAsync("1,200");

        var appCard = Page.Locator("mat-card.app-card", new() { HasText = appName });
        await Expect(appCard).ToContainTextAsync("1,200 reqs");

        // Navigate to Explorer and switch to Last 90d so both fresh and expired rows appear (2,400 reqs, 1,200 logs)
        await Page.Locator("a[routerlink='/explorer']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Logs, Requests & Endpoints Explorer");

        await Page.Locator("#shell-range-select").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "Last 90d" }).ClickAsync();

        await Expect(Page.Locator(".mat-mdc-tab", new() { HasText = "Inbound Requests (2,400)" }))
            .ToBeVisibleAsync();
        await Expect(Page.Locator(".mat-mdc-tab", new() { HasText = "Structured Logs (1,200)" }))
            .ToBeVisibleAsync();
        await Expect(Page.GetByTestId("explorer-requests-paginator"))
            .ToContainTextAsync("1 – 25 of 2,400");

        // Navigate to Settings and verify comma formatting before & after purge
        await Page.Locator("a[routerlink='/settings']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Retention & Storage Inspector");

        var expiredBadge = Page.GetByTestId("total-expired-rows");
        await Expect(expiredBadge).ToContainTextAsync(new Regex(@"Expired rows:\s*2,\d{3}"));
        await Expect(Page.Locator("table[aria-label='Storage inspector tables']"))
            .ToContainTextAsync("1,200 expired");

        await Page.GetByTestId("purge-expired-btn").ClickAsync();
        await Page.Locator("app-confirm-dialog button", new() { HasText = "Purge" }).ClickAsync();

        var purgeBanner = Page.GetByTestId("purge-result-banner");
        await Expect(purgeBanner).ToBeVisibleAsync();
        await Expect(purgeBanner)
            .ToContainTextAsync(
                new Regex(
                    @"Purged 2,\d{3} expired rows \(1,\d{3} requests, \d[\d,]* spans, 1,\d{3} logs\)"
                )
            );
        await Expect(expiredBadge).ToContainTextAsync("Expired rows: 0");
    }
}
