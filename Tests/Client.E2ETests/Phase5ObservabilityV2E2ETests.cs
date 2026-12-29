using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using App.Core.Applications;
using App.Core.Ingestion;
using App.Core.Observability;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Phase5ObservabilityV2E2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task TestTelemetry_WaterfallSqlAndLogDrawer_ExplorerEndpointsAndSecurityBlocklist_WorkEndToEnd()
    {
        await RegisterAndLoginAsync();

        // 1. Navigate to /applications -> trigger Send Test Telemetry -> open Trace Waterfall
        await Page.Locator("a[routerlink='/applications']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Applications");
        await Page.GetByTestId("send-test-telemetry-btn").First.ClickAsync();
        var inspectSnackAction = Page.Locator("button", new() { HasText = "Inspect Trace" });
        await Expect(inspectSnackAction).ToBeVisibleAsync();
        await inspectSnackAction.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/traces/.*"));
        await Expect(Page.GetByTestId("trace-copy-ai-brief-btn")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("waterfall-span-row").First).ToBeVisibleAsync();

        // Click SQL span -> formatted SQL & Copy SQL button visible
        var sqlSpan = Page.GetByTestId("waterfall-span-row")
            .Filter(new() { HasText = "EfCoreSql" })
            .First;
        await sqlSpan.ClickAsync();
        await Expect(Page.GetByTestId("formatted-sql-pre")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("copy-span-sql-btn")).ToBeVisibleAsync();

        // Click correlated log -> opens Log Detail Dialog
        await Page.GetByTestId("waterfall-log-row").First.ClickAsync();
        var logDialog = Page.Locator("app-log-detail-dialog");
        await Expect(logDialog).ToBeVisibleAsync();
        await Expect(logDialog.GetByTestId("log-properties-table")).ToBeVisibleAsync();
        await logDialog.Locator("button[aria-label='Close dialog']").ClickAsync();
        await Expect(logDialog).ToHaveCountAsync(0);

        // 2. Navigate to /explorer -> verify Endpoints tab & Request Detail Copy buttons
        await Page.Locator("a[routerlink='/explorer']").First.ClickAsync();
        await Page.GetByTestId("explorer-tab-endpoints").ClickAsync();
        await Expect(Page.GetByTestId("explorer-endpoint-row").First).ToBeVisibleAsync();

        await Page.Locator(".mdc-tab", new() { HasText = "Inbound Requests" }).ClickAsync();
        await Page.GetByTestId("explorer-request-row").First.ClickAsync();
        var reqDialog = Page.Locator("app-request-detail-dialog");
        await Expect(reqDialog).ToBeVisibleAsync();
        await Expect(reqDialog.GetByTestId("copy-request-curl-btn")).ToBeVisibleAsync();
        await reqDialog.Locator("button[aria-label='Close dialog']").ClickAsync();
        await Expect(reqDialog).ToHaveCountAsync(0);

        // 3. Ingest threat probe -> Security Radar Export Blocklist & IP pivot
        var token = await GetAccessTokenAsync();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );
        var appResp = await httpClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Edge App", ApplicationEnvironment.Production)
        );
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);
        var keyResp = await httpClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Edge Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var probeReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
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
                            "/.env",
                            "/.env",
                            null,
                            404,
                            2.1,
                            ClientIp: "198.51.100.88",
                            UserAgent: "sqlmap/1.7"
                        ),
                    ]
                )
            ),
        };
        probeReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await httpClient.SendAsync(probeReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        await Page.Locator("a[routerlink='/security']").First.ClickAsync();
        await Expect(Page.GetByTestId("offending-ip-pivot").First).ToBeVisibleAsync();
        await Page.GetByTestId("export-blocklist-btn").ClickAsync();
        var blockDialog = Page.Locator("app-blocklist-export-dialog");
        await Expect(blockDialog).ToBeVisibleAsync();
        await Expect(blockDialog.GetByTestId("blocklist-snippet-pre"))
            .ToContainTextAsync("deny 198.51.100.88;");
        await blockDialog.Locator("button[aria-label='Close dialog']").ClickAsync();
        await Expect(blockDialog).ToHaveCountAsync(0);

        await Page.GetByTestId("offending-ip-pivot")
            .Filter(new() { HasText = "198.51.100.88" })
            .First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/explorer.*clientIp=198\\.51\\.100\\.88.*"));
        await Expect(Page.GetByTestId("explorer-request-row").First).ToBeVisibleAsync();
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task Synthetics_AlarmsSilences_IssuesDetailAndBulk_TracesNumericDuration_AndMobile360_WorkCleanly()
    {
        await RegisterAndLoginAsync();

        // 1. Synthetic Monitors: create mock://ssl-expiring & Run Check Now
        await Page.Locator("a[routerlink='/monitors']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Synthetic Uptime & TLS Monitors");

        await Page.GetByTestId("add-monitor-btn").ClickAsync();
        var monDialog = Page.Locator("app-monitor-dialog");
        await Expect(monDialog).ToBeVisibleAsync();
        await monDialog.GetByTestId("monitor-name-input").FillAsync("Primary HTTPS Probe");
        await monDialog.GetByTestId("monitor-target-input").FillAsync("mock://ssl-expiring");
        await monDialog.GetByTestId("save-monitor-submit").ClickAsync();
        await Expect(monDialog).ToHaveCountAsync(0);

        await Expect(Page.GetByTestId("monitor-card").First)
            .ToContainTextAsync("Primary HTTPS Probe");
        await Page.GetByTestId("run-monitor-check-btn").First.ClickAsync();
        await Expect(Page.GetByTestId("monitor-status-pill").First).ToContainTextAsync("Degraded");
        await Expect(Page.GetByTestId("monitor-ssl-badge").First).ToContainTextAsync("TLS");

        // 2. Alarms: Silences tab create + delete
        await Page.Locator("a[routerlink='/alarms']").First.ClickAsync();
        await Page.GetByTestId("tab-silences").ClickAsync();
        await Page.GetByTestId("silence-name-input").FillAsync("Nightly Maintenance");
        await Page.GetByTestId("create-silence-submit").ClickAsync();
        await Expect(Page.GetByTestId("silence-window-card").First)
            .ToContainTextAsync("Nightly Maintenance");
        await Page.GetByTestId("delete-silence-btn").First.ClickAsync();
        await Page.Locator("app-confirm-dialog button", new() { HasText = "Remove" }).ClickAsync();
        await Expect(Page.GetByTestId("silence-window-card")).ToHaveCountAsync(0);

        // 3. Traces: Min Duration (ms) numeric input works without console crash
        var consoleErrors = new List<string>();
        Page.Console += (_, msg) =>
        {
            if (msg.Type == "error")
            {
                consoleErrors.Add(msg.Text);
            }
        };
        await Page.Locator("a[routerlink='/traces']").First.ClickAsync();
        await Page.Locator("input[type='number']").FillAsync("1");
        await Page.Locator("button", new() { HasText = "Search Traces" }).ClickAsync();
        Assert.IsFalse(
            consoleErrors.Any(e =>
                e.Contains("trim is not a function", StringComparison.OrdinalIgnoreCase)
            ),
            "Traces page minDurationMs trim() crash regressed."
        );

        // 4. Issues: Ingest 2 occurrences with inner exception -> verify occurrence switcher & bulk select
        var token = await GetAccessTokenAsync();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );
        var appResp = await httpClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Issue App", ApplicationEnvironment.Production)
        );
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);
        var keyResp = await httpClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Issue Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        for (var i = 0; i < 2; i++)
        {
            var errReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
            {
                Content = JsonContent.Create(
                    new IngestBatchRequest(
                        AppVersion: $"1.0.{i}",
                        Exceptions:
                        [
                            new IngestExceptionItem(
                                ExceptionType: "InvalidOperationException",
                                Message: "Double fault sample",
                                StackTrace: "at Service.Execute() in Service.cs:line 22",
                                InnerExceptionsJson: "[{\"exceptionType\":\"TimeoutException\",\"message\":\"Inner timeout\"}]",
                                AppVersion: $"1.0.{i}",
                                Timestamp: DateTimeOffset.UtcNow.AddSeconds(i)
                            ),
                        ]
                    )
                ),
            };
            errReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
            var r = await httpClient.SendAsync(errReq);
            Assert.AreEqual(HttpStatusCode.Accepted, r.StatusCode);
        }

        await Page.Locator("a[routerlink='/issues']").First.ClickAsync();
        await Expect(Page.GetByTestId("issue-card-link").First)
            .ToContainTextAsync("Double fault sample");
        await Page.GetByTestId("issue-card-link").First.ClickAsync();
        await Expect(Page.GetByTestId("occurrence-switcher")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("occurrence-counter"))
            .ToContainTextAsync("Occurrence 1 of 2");
        await Page.GetByTestId("occurrence-next-btn").ClickAsync();
        await Expect(Page.GetByTestId("occurrence-counter"))
            .ToContainTextAsync("Occurrence 2 of 2");
        await Expect(Page.GetByTestId("inner-exceptions-card")).ToContainTextAsync("Inner timeout");

        // 4b. Verify desktop top-nav count badge text is vertically centered inside its circular pill
        await Page.SetViewportSizeAsync(1440, 900);
        await Page.GotoAsync($"{ServerUrl}/dashboard");
        var issuesBadge = Page.GetByTestId("nav-issues-count");
        await Expect(issuesBadge).ToBeVisibleAsync();
        var verticalDeltaPx = await issuesBadge.EvaluateAsync<double>(
            """
            (badge) => {
                const range = document.createRange();
                range.selectNodeContents(badge);
                const badgeRect = badge.getBoundingClientRect();
                const textRect = range.getBoundingClientRect();
                if (!textRect.height) return 999;
                const topGap = textRect.top - badgeRect.top;
                const bottomGap = badgeRect.bottom - textRect.bottom;
                return Math.abs(topGap - bottomGap);
            }
            """
        );
        Assert.IsLessThanOrEqualTo(
            1.5,
            verticalDeltaPx,
            $"Nav badge text is not vertically centered (|topGap - bottomGap| = {verticalDeltaPx:F2}px)."
        );

        // 5. 360px Mobile Zero Horizontal Overflow across new/updated routes
        await Page.SetViewportSizeAsync(360, 800);
        foreach (var route in new[] { "/monitors", "/explorer", "/alarms", "/security", "/issues" })
        {
            await Page.GotoAsync($"{ServerUrl}{route}");
            await Expect(Page.Locator("h1")).ToBeVisibleAsync();
            var overflow = await Page.EvaluateAsync<bool>(
                "() => document.documentElement.scrollWidth > window.innerWidth + 1"
            );
            Assert.IsFalse(overflow, $"Horizontal overflow detected on {route} at 360px.");
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task LatencyAlarmFilters_EditMinSamplesAndExcludeEndpoint_WorkEndToEnd()
    {
        await RegisterAndLoginAsync();

        // 1. Open /alarms -> Rules tab -> edit High P95 Endpoint Latency rule to Min Requests = 2
        await Page.Locator("a[routerlink='/alarms']").First.ClickAsync();
        await Page.GetByTestId("tab-rules").ClickAsync();
        var latencyRow = Page.GetByTestId("alarm-rule-row")
            .Filter(new() { HasText = "High P95 Endpoint Latency (ms)" });
        await Expect(latencyRow).ToBeVisibleAsync();
        await latencyRow.GetByRole(AriaRole.Button, new() { Name = "Edit" }).ClickAsync();

        var ruleDialog = Page.Locator("app-alarm-rule-dialog");
        await Expect(ruleDialog).ToBeVisibleAsync();
        await ruleDialog.GetByTestId("rule-min-samples-input").FillAsync("2");
        await ruleDialog.GetByRole(AriaRole.Button, new() { Name = "Save Rule" }).ClickAsync();
        await Expect(ruleDialog).ToHaveCountAsync(0);
        await Expect(latencyRow).ToContainTextAsync("Min: 2 req");

        // 2. Seed an app and ingest 1 slow request -> should NOT trigger (below Min Requests = 2)
        var token = await GetAccessTokenAsync();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );
        var appResp = await httpClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("LLM Runtime", ApplicationEnvironment.Production)
        );
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);
        var keyResp = await httpClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("LLM Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        async Task IngestSlowLlmCallAsync()
        {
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
                                DateTimeOffset.UtcNow,
                                "POST",
                                "/v1/chat/completions-e2e",
                                "/v1/chat/completions-e2e",
                                null,
                                200,
                                3500
                            ),
                        ]
                    )
                ),
            };
            req.Headers.Add("X-Lenser-Key", key.PlaintextKey);
            var r = await httpClient.SendAsync(req);
            Assert.AreEqual(HttpStatusCode.Accepted, r.StatusCode);
        }

        await IngestSlowLlmCallAsync();
        await Page.GetByTestId("tab-incidents").ClickAsync();
        await Page.GetByTestId("evaluate-alarms-btn").ClickAsync();
        await Expect(
                Page.GetByTestId("incident-card")
                    .Filter(new() { HasText = "/v1/chat/completions-e2e" })
            )
            .ToHaveCountAsync(0);

        // 3. Ingest 2nd slow request -> triggers incident -> click Exclude Endpoint
        await IngestSlowLlmCallAsync();
        await Page.GetByTestId("evaluate-alarms-btn").ClickAsync();
        var incRow = Page.GetByTestId("incident-card")
            .Filter(new() { HasText = "/v1/chat/completions-e2e" })
            .First;
        await Expect(incRow).ToBeVisibleAsync();
        await incRow.GetByTestId("exclude-endpoint-btn").ClickAsync();

        await Expect(incRow).ToContainTextAsync("Resolved");
        await Page.GetByTestId("tab-rules").ClickAsync();
        await Expect(latencyRow.GetByTestId("rule-exclude-paths-pill"))
            .ToContainTextAsync("/v1/chat/completions-e2e");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task DashboardReleaseMarkers_NormalizePrefixedVersionAndRenderLegend_DesktopAndMobile360()
    {
        await RegisterAndLoginAsync();

        var token = await GetAccessTokenAsync();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );

        var appName = $"Release Marker App {Guid.NewGuid():N}"[..24];
        var appResp = await httpClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest(appName, ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await httpClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Release Marker Key")
        );
        Assert.AreEqual(HttpStatusCode.Created, keyResp.StatusCode);
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "v1.12.2",
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            DateTimeOffset.UtcNow,
                            "GET",
                            "/api/release-check",
                            "/api/release-check",
                            null,
                            200,
                            32.4
                        ),
                    ],
                    Exceptions:
                    [
                        new IngestExceptionItem(
                            ExceptionType: "InvalidOperationException",
                            Message: "Release marker verification error",
                            StackTrace: "at ReleaseCheck.Run() in ReleaseCheck.cs:line 14",
                            AppVersion: "v1.12.2",
                            Timestamp: DateTimeOffset.UtcNow
                        ),
                    ]
                )
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await httpClient.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        var consoleErrors = new List<string>();
        Page.Console += (_, msg) =>
        {
            if (msg.Type == "error")
            {
                consoleErrors.Add(msg.Text);
            }
        };

        await Page.SetViewportSizeAsync(1440, 900);
        await Page.GotoAsync($"{ServerUrl}/dashboard");
        await Expect(Page.Locator("h1")).ToContainTextAsync("Observability Overview");

        await Page.Locator("#shell-app-select").ClickAsync();
        await Page.GetByTestId("shell-app-option-all").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = appName }).ClickAsync();
        await Page.Keyboard.PressAsync("Escape");

        var overviewCard = Page.GetByTestId("overview-timeseries-card");
        var canvases = overviewCard.GetByTestId("telemetry-chart-canvas");
        await Expect(canvases).ToHaveCountAsync(4, new() { Timeout = 15000 });

        var legends = overviewCard.GetByTestId("chart-release-legend");
        await Expect(legends).ToHaveCountAsync(2);
        await Expect(legends.First).ToContainTextAsync("Release marker");

        await Expect(canvases.Nth(0)).ToHaveAttributeAsync("data-marker-labels", "Release v1.12.2");
        await Expect(canvases.Nth(1)).ToHaveAttributeAsync("data-marker-labels", "Release v1.12.2");
        Assert.IsNull(await canvases.Nth(2).GetAttributeAsync("data-marker-labels"));
        Assert.IsNull(await canvases.Nth(3).GetAttributeAsync("data-marker-labels"));

        var desktopLabels = await canvases.Nth(0).GetAttributeAsync("data-marker-labels");
        Assert.AreNotEqual(
            true,
            desktopLabels?.Contains("vv1.12.2", StringComparison.Ordinal),
            "Unexpected double-v prefix in release marker label."
        );

        var desktopOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(desktopOverflow, "Horizontal overflow detected on /dashboard at 1440px.");

        // Check 360px mobile layout has zero horizontal overflow and keeps marker labels clean
        await Page.SetViewportSizeAsync(360, 800);
        await Expect(legends.First).ToBeVisibleAsync();
        var mobileOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(mobileOverflow, "Horizontal overflow detected on /dashboard at 360px.");

        // Verify /issues and issue detail also normalize v1.12.2 without double-v
        await Page.SetViewportSizeAsync(1440, 900);
        await Page.Locator("a[routerlink='/issues']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Exception Issues");

        var issueRow = Page.GetByTestId("issue-card-link")
            .Filter(new() { HasText = "Release marker verification error" })
            .First;
        await Expect(issueRow).ToBeVisibleAsync();
        await Expect(issueRow).ToContainTextAsync("v1.12.2");
        var issueRowText = await issueRow.InnerTextAsync();
        Assert.IsFalse(
            issueRowText.Contains("vv1.12.2", StringComparison.Ordinal),
            "Unexpected double-v prefix on /issues row."
        );

        await issueRow.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Issue Detail");
        await Expect(Page.Locator("h2").First)
            .ToContainTextAsync("Release marker verification error");
        await Expect(Page.Locator(".badge-row")).ToContainTextAsync("Last seen v1.12.2");
        var detailBadgeText = await Page.Locator(".badge-row").InnerTextAsync();
        Assert.IsFalse(
            detailBadgeText.Contains("vv1.12.2", StringComparison.Ordinal),
            "Unexpected double-v prefix on issue detail page."
        );

        Assert.IsEmpty(
            consoleErrors,
            $"Unexpected browser console errors: {string.Join("; ", consoleErrors)}"
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task DashboardTimeSeriesErrorBanner_ShowsRetryAndRecoversWhenApiSucceeds()
    {
        var failTimeSeries = false;
        await Page.AddInitScriptAsync(
            "if ('serviceWorker' in navigator) { navigator.serviceWorker.register = () => new Promise(() => {}); }"
        );
        await Context.RouteAsync(
            "**/api/**",
            async route =>
            {
                if (
                    failTimeSeries
                    && route.Request.Url.Contains(
                        "/api/hubs/telemetry",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    await route.AbortAsync();
                    return;
                }

                if (
                    failTimeSeries
                    && route.Request.Url.Contains(
                        "/api/telemetry/timeseries",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    await route.FulfillAsync(
                        new RouteFulfillOptions
                        {
                            Status = 500,
                            ContentType = "application/problem+json",
                            Body =
                                "{\"title\":\"Time-Series Query Error\",\"detail\":\"Simulated rollup aggregation error\"}",
                        }
                    );
                    return;
                }

                await route.ContinueAsync();
            }
        );

        await RegisterAndLoginAsync();

        // Ensure at least one test telemetry batch exists so charts render once Retry succeeds
        await Page.Locator("a[routerlink='/applications']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Applications");
        await Page.GetByTestId("send-test-telemetry-btn").First.ClickAsync();
        await Expect(Page.Locator("button", new() { HasText = "Inspect Trace" }))
            .ToBeVisibleAsync();

        failTimeSeries = true;
        await Page.SetViewportSizeAsync(1440, 900);
        await Page.GotoAsync($"{ServerUrl}/dashboard");
        await Expect(Page.Locator("h1")).ToContainTextAsync("Observability Overview");

        var errorBanner = Page.GetByTestId("timeseries-error-banner");
        await Expect(errorBanner).ToBeVisibleAsync(new() { Timeout = 15000 });
        await Expect(errorBanner).ToContainTextAsync("Simulated rollup aggregation error");
        await Expect(errorBanner).ToContainTextAsync("Retry");

        var cardText = await Page.GetByTestId("overview-timeseries-card").InnerTextAsync();
        Assert.AreNotEqual(
            true,
            cardText.Contains(
                "No metric rollup buckets recorded yet",
                StringComparison.OrdinalIgnoreCase
            ),
            "Should display error banner instead of empty-state note when time-series API fails."
        );

        var desktopOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(desktopOverflow, "Horizontal overflow on desktop with time-series error.");

        await Page.SetViewportSizeAsync(360, 800);
        await Expect(errorBanner).ToBeVisibleAsync();
        var mobileOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(mobileOverflow, "Horizontal overflow at 360px with time-series error.");

        await Page.SetViewportSizeAsync(1440, 900);
        failTimeSeries = false;
        await errorBanner.GetByRole(AriaRole.Button, new() { Name = "Retry" }).ClickAsync();

        await Expect(errorBanner).ToHaveCountAsync(0, new() { Timeout = 15000 });
        await Expect(
                Page.GetByTestId("overview-timeseries-card").GetByTestId("telemetry-chart-canvas")
            )
            .ToHaveCountAsync(4, new() { Timeout = 15000 });
    }

    private async Task<string> GetAccessTokenAsync()
    {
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
        Assert.IsFalse(
            string.IsNullOrWhiteSpace(token),
            "Expected auth JWT token in localStorage."
        );
        return token!;
    }
}
