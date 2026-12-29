using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using App.Core.Applications;
using App.Core.Ingestion;
using App.Core.Observability;
using Microsoft.Playwright;

namespace App.Client.E2ETests;

[TestClass]
public sealed class Milestone3HostsMetricsAndLiveTailE2ETests : E2ETestBase
{
    private const string DualGpuJson = """
        [
          {
            "index": 0,
            "name": "NVIDIA RTX 4090",
            "vendor": "NVIDIA",
            "utilizationPercent": 88.5,
            "vramUsedMb": 18432,
            "vramTotalMb": 24576,
            "vramPercent": 75.0,
            "temperatureC": 68,
            "powerDrawWatts": 355.0
          },
          {
            "index": 1,
            "name": "NVIDIA RTX 4090 #2",
            "vendor": "NVIDIA",
            "utilizationPercent": 42.0,
            "vramUsedMb": 8192,
            "vramTotalMb": 24576,
            "vramPercent": 33.3,
            "temperatureC": 55,
            "powerDrawWatts": 210.0
          }
        ]
        """;

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task HostsAndGpuFleet_And_OverviewRollupCharts_RenderEndToEnd()
    {
        await RegisterAndLoginAsync();

        var token = await GetAccessTokenAsync();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );

        var appResp = await httpClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Inference Cluster", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await httpClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Ollama Host Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "0.1.0",
                    Host: new IngestHostDescriptor(
                        HostName: "gpu-ollama-box",
                        InstanceId: "e2e-agent-gpu",
                        Role: HostRole.HostAgent,
                        OsDescription: "Ubuntu 24.04 LTS",
                        Architecture: "X64",
                        CpuModel: "AMD EPYC 7543",
                        LogicalCores: 32,
                        TotalMemoryMb: 131072,
                        GpuSummaryJson: DualGpuJson,
                        SdkVersion: "lenser-agent/0.1.0"
                    ),
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            DateTimeOffset.UtcNow,
                            "POST",
                            "/api/generate",
                            "/api/generate",
                            null,
                            200,
                            185.0
                        ),
                    ],
                    WebVitals: [new IngestWebVitalsItem(1120, 45, 0.015, "/dashboard")],
                    Metrics:
                    [
                        new IngestMetricSampleItem(
                            Timestamp: DateTimeOffset.UtcNow,
                            CpuPercent: 48.5,
                            ProcessCpuPercent: 18.2,
                            RamUsedMb: 52428,
                            RamTotalMb: 131072,
                            RamPercent: 40.0,
                            DiskUsedPercent: 35.4,
                            GpuMetricsJson: DualGpuJson
                        ),
                    ]
                )
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await httpClient.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        // 1. Verify /dashboard rollup Chart.js canvases + Web Vitals scoped to Inference Cluster
        await Page.ReloadAsync();
        await Page.Locator("#shell-app-select").ClickAsync();
        await Page.GetByTestId("shell-app-option-all").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = app.Name }).ClickAsync();
        await Page.Keyboard.PressAsync("Escape");
        var overviewCard = Page.GetByTestId("overview-timeseries-card");
        await Expect(overviewCard).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("vital-lcp")).ToContainTextAsync("1,120 ms");
        var overviewCharts = overviewCard.GetByTestId("telemetry-chart-canvas");
        await Expect(overviewCharts).ToHaveCountAsync(4);
        await Expect(overviewCharts.First).ToBeVisibleAsync();
        await overviewCharts.First.HoverAsync();

        // 2. Navigate to /hosts and verify Host & GPU fleet + live SignalR host metric push
        await Page.Locator("a[routerlink='/hosts']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Hosts & GPU Fleet");
        await Expect(Page.GetByTestId("hosts-live-socket-badge"))
            .ToContainTextAsync("Live", new() { Timeout = 15000 });

        var hostCard = Page.GetByTestId("host-card-link")
            .Filter(new() { HasText = "gpu-ollama-box" })
            .First;
        await Expect(hostCard).ToBeVisibleAsync();
        await Expect(hostCard.GetByTestId("host-gpu-badge")).ToContainTextAsync("2 GPU");

        var liveUpdateReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "0.1.0",
                    Host: new IngestHostDescriptor(
                        HostName: "gpu-ollama-box",
                        InstanceId: "e2e-agent-gpu",
                        Role: HostRole.HostAgent,
                        OsDescription: "Ubuntu 24.04 LTS",
                        Architecture: "X64",
                        CpuModel: "AMD EPYC 7543",
                        LogicalCores: 32,
                        TotalMemoryMb: 131072,
                        GpuSummaryJson: DualGpuJson,
                        SdkVersion: "lenser-agent/0.1.0"
                    ),
                    Metrics:
                    [
                        new IngestMetricSampleItem(
                            Timestamp: DateTimeOffset.UtcNow,
                            CpuPercent: 77.4,
                            ProcessCpuPercent: 25.0,
                            RamUsedMb: 83600,
                            RamTotalMb: 131072,
                            RamPercent: 63.8,
                            DiskUsedPercent: 35.4,
                            GpuMetricsJson: DualGpuJson
                        ),
                    ]
                )
            ),
        };
        liveUpdateReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var liveUpdateResp = await httpClient.SendAsync(liveUpdateReq);
        Assert.AreEqual(HttpStatusCode.Accepted, liveUpdateResp.StatusCode);

        // Updates live in place without reloading /hosts
        await Expect(hostCard).ToContainTextAsync("77.4%", new() { Timeout = 15000 });
        await Expect(hostCard).ToContainTextAsync("63.8%", new() { Timeout = 15000 });

        await Page.GetByTestId("toggle-agent-setup-btn").ClickAsync();
        await Expect(Page.GetByTestId("agent-setup-card")).ToBeVisibleAsync();

        // 3. Open Host Detail and verify Chart.js history charts + multi-GPU live SignalR updates
        await hostCard.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/hosts/.*"));
        await Expect(Page.Locator("h1")).ToContainTextAsync("gpu-ollama-box");
        await Expect(Page.GetByTestId("host-detail-live-socket-badge"))
            .ToContainTextAsync("Live", new() { Timeout = 15000 });
        await Expect(Page.GetByTestId("gpu-device-card")).ToHaveCountAsync(2);
        await Expect(Page.GetByTestId("gpu-device-card").First)
            .ToContainTextAsync("NVIDIA RTX 4090");
        var hostCharts = Page.GetByTestId("telemetry-chart-canvas");
        await Expect(hostCharts).ToHaveCountAsync(2);
        await hostCharts.First.HoverAsync();

        var updatedGpuJson = DualGpuJson.Replace("355.0", "399.0");
        var detailLiveReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "0.1.0",
                    Host: new IngestHostDescriptor(
                        HostName: "gpu-ollama-box",
                        InstanceId: "e2e-agent-gpu",
                        Role: HostRole.HostAgent,
                        OsDescription: "Ubuntu 24.04 LTS",
                        Architecture: "X64",
                        CpuModel: "AMD EPYC 7543",
                        LogicalCores: 32,
                        TotalMemoryMb: 131072,
                        GpuSummaryJson: updatedGpuJson,
                        SdkVersion: "lenser-agent/0.1.0"
                    ),
                    Metrics:
                    [
                        new IngestMetricSampleItem(
                            Timestamp: DateTimeOffset.UtcNow.AddSeconds(1),
                            CpuPercent: 81.2,
                            ProcessCpuPercent: 28.0,
                            RamUsedMb: 85000,
                            RamTotalMb: 131072,
                            RamPercent: 64.9,
                            DiskUsedPercent: 35.4,
                            GpuMetricsJson: updatedGpuJson
                        ),
                    ]
                )
            ),
        };
        detailLiveReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var detailLiveResp = await httpClient.SendAsync(detailLiveReq);
        Assert.AreEqual(HttpStatusCode.Accepted, detailLiveResp.StatusCode);

        await Expect(Page.GetByTestId("gpu-device-card").First)
            .ToContainTextAsync("399", new() { Timeout = 15000 });
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task DashboardLiveSyncAndAutoRefreshControl_UpdatesChartsWithoutReload_AndPausesWhenDisabled()
    {
        await RegisterAndLoginAsync();

        var token = await GetAccessTokenAsync();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );

        var appResp = await httpClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest(
                $"Live Dash {Guid.NewGuid():N}"[..20],
                ApplicationEnvironment.Production
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await httpClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Live Dash E2E Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        // Reload once so the shell application selector includes the newly created app, then stay on /dashboard
        await Page.ReloadAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Observability Overview");
        await Page.Locator("#shell-app-select").ClickAsync();
        await Page.GetByTestId("shell-app-option-all").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = app.Name }).ClickAsync();
        await Page.Keyboard.PressAsync("Escape");

        var syncBadge = Page.GetByTestId("dashboard-live-sync-badge");
        await Expect(syncBadge).ToContainTextAsync("Live Sync", new() { Timeout = 15000 });
        await Expect(Page.GetByTestId("dashboard-refresh-btn")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("dashboard-refresh-menu-btn")).ToBeVisibleAsync();

        var overviewCard = Page.GetByTestId("overview-timeseries-card");
        await Expect(overviewCard)
            .ToContainTextAsync("No metric rollup buckets recorded yet in the selected window.");

        // 1. Ingest telemetry while staying on /dashboard -> charts & Web Vitals appear automatically without reload
        var ingest1 = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "1.0.0",
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            DateTimeOffset.UtcNow,
                            "GET",
                            "/api/live-dash-1",
                            "/api/live-dash-1",
                            null,
                            200,
                            45.0
                        ),
                    ],
                    WebVitals: [new IngestWebVitalsItem(940, 25, 0.01, "/dashboard")],
                    Metrics:
                    [
                        new IngestMetricSampleItem(
                            DateTimeOffset.UtcNow,
                            41.5,
                            14.0,
                            4096,
                            16384,
                            25.0
                        ),
                    ]
                )
            ),
        };
        ingest1.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var resp1 = await httpClient.SendAsync(ingest1);
        Assert.AreEqual(HttpStatusCode.Accepted, resp1.StatusCode);

        await Expect(overviewCard.GetByTestId("telemetry-chart-canvas"))
            .ToHaveCountAsync(4, new() { Timeout = 15000 });
        await Expect(Page.GetByTestId("vital-lcp"))
            .ToContainTextAsync("940 ms", new() { Timeout = 15000 });

        // 2. Disable auto-refresh (Manual / Off) -> badge switches to Auto-Refresh Off & ignores live pushes
        await Page.GetByTestId("dashboard-refresh-menu-btn").ClickAsync();
        await Page.GetByTestId("refresh-interval-0").ClickAsync();
        await Expect(syncBadge).ToContainTextAsync("Auto-Refresh Off");

        var ingest2 = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "1.0.0",
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            DateTimeOffset.UtcNow,
                            "GET",
                            "/api/live-dash-2",
                            "/api/live-dash-2",
                            null,
                            200,
                            65.0
                        ),
                    ],
                    WebVitals: [new IngestWebVitalsItem(1860, 40, 0.02, "/dashboard")]
                )
            ),
        };
        ingest2.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var resp2 = await httpClient.SendAsync(ingest2);
        Assert.AreEqual(HttpStatusCode.Accepted, resp2.StatusCode);

        await Task.Delay(1500);
        await Expect(Page.GetByTestId("vital-lcp")).ToContainTextAsync("940 ms");

        // 3. Re-enable 15s auto-refresh -> immediately syncs missed telemetry & returns to Live Sync
        await Page.GetByTestId("dashboard-refresh-menu-btn").ClickAsync();
        await Page.GetByTestId("refresh-interval-15").ClickAsync();
        await Expect(syncBadge).ToContainTextAsync("Live Sync");
        await Expect(Page.GetByTestId("vital-lcp"))
            .ToContainTextAsync("1,400 ms", new() { Timeout = 15000 });

        // 4. Verify 360px mobile viewport renders zero horizontal overflow on /dashboard
        await Page.SetViewportSizeAsync(360, 640);
        var hasOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hasOverflow, "/dashboard overflowed horizontally at 360px width.");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task SignalRLiveTail_StreamsRealTimeEvents_PauseResumeAndNavigateToTrace()
    {
        await RegisterAndLoginAsync();

        await Page.Locator("a[routerlink='/live-tail']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Live Telemetry Tail");
        await Expect(Page.GetByTestId("live-tail-status"))
            .ToContainTextAsync("Connected", new() { Timeout = 15000 });

        var traceId = W3cTraceHelper.NewTraceId();
        var markerMsg = $"LiveSignalR_{Guid.NewGuid():N}"[..18];
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        var relayResp = await httpClient.PostAsJsonAsync(
            "/api/_lenser/ingest",
            new
            {
                appVersion = "0.1.0",
                logs = new[]
                {
                    new
                    {
                        sourceRole = 0,
                        level = 2,
                        category = "LiveTailE2E",
                        message = markerMsg,
                        traceId,
                    },
                },
            }
        );
        Assert.AreEqual(HttpStatusCode.Accepted, relayResp.StatusCode);

        var row = Page.GetByTestId("live-tail-row").Filter(new() { HasText = markerMsg }).First;
        await Expect(row).ToBeVisibleAsync(new() { Timeout = 15000 });

        await Page.Locator("#live-tail-search").FillAsync(markerMsg);
        await Expect(row).ToBeVisibleAsync();

        // Test Pause/Resume toggle
        var pauseBtn = Page.GetByTestId("live-tail-pause-btn");
        await pauseBtn.ClickAsync();
        await Expect(pauseBtn).ToContainTextAsync("Resume");
        await pauseBtn.ClickAsync();
        await Expect(pauseBtn).ToContainTextAsync("Pause");

        // Click Trace link on streamed row
        await row.Locator("a", new() { HasText = "Trace" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex($".*/traces/{traceId}.*"));
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task GlobalSearchShortcut_And_Mobile360pxViewport_ZeroOverflow()
    {
        await RegisterAndLoginAsync();

        var token = await GetAccessTokenAsync();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );

        var appResp = await httpClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Search Target Cluster", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await httpClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Search Seed Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var seedReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "0.1.0",
                    Host: new IngestHostDescriptor(
                        HostName: "gpu-search-node",
                        InstanceId: "search-inst-01",
                        Role: HostRole.HostAgent
                    )
                )
            ),
        };
        seedReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var seedResp = await httpClient.SendAsync(seedReq);
        Assert.AreEqual(HttpStatusCode.Accepted, seedResp.StatusCode);

        await Page.Keyboard.PressAsync("Control+k");
        var searchDialog = Page.Locator("app-global-search-dialog");
        await Expect(searchDialog).ToBeVisibleAsync();

        await searchDialog.GetByTestId("global-search-input").FillAsync("gpu-search-node");
        var hit = searchDialog
            .GetByTestId("global-search-hit")
            .Filter(new() { HasText = "gpu-search-node" })
            .First;
        await Expect(hit).ToBeVisibleAsync();
        await hit.ClickAsync();

        await Expect(Page).ToHaveURLAsync(new Regex(".*/hosts/.*"));
        var detailPath = Page.Url;

        await Page.SetViewportSizeAsync(360, 640);
        foreach (var url in new[] { $"{ServerUrl}/hosts", detailPath, $"{ServerUrl}/live-tail" })
        {
            await Page.GotoAsync(url);
            await Expect(Page.Locator("h1")).ToBeVisibleAsync();
            await Expect(Page.GetByTestId("mobile-bottom-nav")).ToBeVisibleAsync();

            var overflow = await Page.EvaluateAsync<bool>(
                "() => document.documentElement.scrollWidth > window.innerWidth + 1"
            );
            Assert.IsFalse(overflow, $"URL '{url}' overflowed horizontally at 360px width.");
        }
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task DashboardGranularitySelector_Supports24hAt5MinuteIncrementsAndResponsive360pxLayout()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await RegisterAndLoginAsync();
        var token = await GetAccessTokenAsync();

        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

        var appResp = await httpClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest($"GranE2E {suffix}", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await httpClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Gran Key")
        );
        Assert.AreEqual(HttpStatusCode.Created, keyResp.StatusCode);
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var now = DateTimeOffset.UtcNow;
        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "1.0.0",
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            now.AddHours(-12),
                            "GET",
                            "/api/past",
                            "/api/past",
                            null,
                            200,
                            30.0
                        ),
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            now.AddMinutes(-5),
                            "GET",
                            "/api/now",
                            "/api/now",
                            null,
                            200,
                            18.0
                        ),
                    ],
                    Metrics:
                    [
                        new IngestMetricSampleItem(now.AddHours(-12), 20.0, 5.0, 1024, 4096, 25.0),
                        new IngestMetricSampleItem(now.AddMinutes(-5), 35.0, 8.0, 1400, 4096, 34.0),
                    ]
                )
            ),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await httpClient.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        await Page.ReloadAsync();
        await Page.Locator("#shell-app-select").ClickAsync();
        await Page.GetByTestId("shell-app-option-all").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = app.Name }).ClickAsync();
        await Page.Keyboard.PressAsync("Escape");

        var rangeSelect = Page.Locator("#shell-range-select");
        await Expect(rangeSelect).ToContainTextAsync("Last 24h");

        var granularitySelect = Page.Locator("#shell-granularity-select");
        await Expect(granularitySelect).ToContainTextAsync("Auto (1h)");
        await Expect(Page.GetByTestId("timeseries-granularity-badge"))
            .ToContainTextAsync("1h buckets");

        await granularitySelect.ClickAsync();
        await Page.GetByTestId("shell-granularity-option-5m").ClickAsync();

        await Expect(granularitySelect).ToContainTextAsync("Every 5m");
        await Expect(Page.GetByTestId("timeseries-granularity-badge"))
            .ToContainTextAsync("5m buckets");
        await Expect(
                Page.GetByTestId("overview-timeseries-card").GetByTestId("telemetry-chart-canvas")
            )
            .ToHaveCountAsync(4);

        await Page.SetViewportSizeAsync(360, 640);
        await Expect(granularitySelect).ToBeVisibleAsync();
        var overflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(overflow, "/dashboard with granularity selector overflowed at 360px width.");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task DashboardCharts_PreserveDistinctSeriesColorsAndReadableTooltips_UnderReducedMotionAndThemes()
    {
        await Page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await RegisterAndLoginAsync();

        var token = await GetAccessTokenAsync();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var appResp = await httpClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest($"ChartRead {suffix}", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await httpClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Chart Readability E2E Key")
        );
        Assert.AreEqual(HttpStatusCode.Created, keyResp.StatusCode);
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var now = DateTimeOffset.UtcNow;
        var initialIngest = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "1.0.0",
                    Requests:
                    [
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            now.AddHours(-4),
                            "GET",
                            "/api/orders",
                            "/api/orders",
                            null,
                            200,
                            120.0
                        ),
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            now.AddHours(-4),
                            "GET",
                            "/api/orders",
                            "/api/orders",
                            null,
                            200,
                            20.0
                        ),
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            now.AddHours(-2),
                            "GET",
                            "/api/orders",
                            "/api/orders",
                            null,
                            200,
                            140.0
                        ),
                        new IngestInboundRequestItem(
                            W3cTraceHelper.NewTraceId(),
                            W3cTraceHelper.NewSpanId(),
                            null,
                            now.AddHours(-2),
                            "GET",
                            "/api/orders",
                            "/api/orders",
                            null,
                            200,
                            30.0
                        ),
                    ],
                    Metrics:
                    [
                        new IngestMetricSampleItem(now.AddHours(-4), 78.0, 22.0, 4096, 16384, 25.0),
                        new IngestMetricSampleItem(now.AddHours(-2), 72.0, 19.0, 4915, 16384, 30.0),
                    ]
                )
            ),
        };
        initialIngest.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var initialResp = await httpClient.SendAsync(initialIngest);
        Assert.AreEqual(HttpStatusCode.Accepted, initialResp.StatusCode);

        await Page.ReloadAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Observability Overview");

        // Force explicit Light mode regardless of OS theme preference
        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Light" }).ClickAsync();
        await Expect(Page.Locator("html")).ToHaveAttributeAsync("data-theme", "light");

        await Page.Locator("#shell-app-select").ClickAsync();
        await Page.GetByTestId("shell-app-option-all").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = app.Name }).ClickAsync();
        await Page.Keyboard.PressAsync("Escape");

        await Expect(Page.GetByTestId("dashboard-live-sync-badge"))
            .ToContainTextAsync("Live Sync", new() { Timeout = 15000 });
        var overviewCard = Page.GetByTestId("overview-timeseries-card");
        var overviewCharts = overviewCard.GetByTestId("telemetry-chart-canvas");
        await Expect(overviewCharts).ToHaveCountAsync(4, new() { Timeout = 15000 });

        var requestsKpi = Page.Locator("mat-card.kpi-card", new() { HasText = "Requests" });
        await Expect(requestsKpi).ToContainTextAsync("4", new() { Timeout = 15000 });

        // Trigger a live chart update (Pass 2+) while staying on /dashboard under reduced motion
        var liveIngest = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(
                new IngestBatchRequest(
                    AppVersion: "1.0.0",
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
                            150.0
                        ),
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
                            25.0
                        ),
                    ],
                    Metrics:
                    [
                        new IngestMetricSampleItem(
                            DateTimeOffset.UtcNow,
                            82.0,
                            24.0,
                            4587,
                            16384,
                            28.0
                        ),
                    ]
                )
            ),
        };
        liveIngest.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var liveResp = await httpClient.SendAsync(liveIngest);
        Assert.AreEqual(HttpStatusCode.Accepted, liveResp.StatusCode);

        await Expect(requestsKpi).ToContainTextAsync("6", new() { Timeout = 15000 });

        var cpuChart = overviewCharts.Nth(2);
        await cpuChart.ScrollIntoViewIfNeededAsync();
        await Page.Mouse.MoveAsync(0, 0);
        await Page.WaitForTimeoutAsync(150);

        // 1. Light mode: verify both primary Blue and tertiary Teal series remain distinct after Pass 2+
        var lightSeries = await cpuChart.EvaluateAsync<JsonElement>(
            """
            canvas => {
                const ctx = canvas.getContext('2d');
                const img = ctx.getImageData(0, 0, canvas.width, canvas.height);
                window.__preHoverCanvasData = new Uint8ClampedArray(img.data);
                const d = img.data;
                let blue = 0;
                let teal = 0;
                for (let i = 0; i < d.length; i += 4) {
                    if (d[i + 3] < 128) continue;
                    const r = d[i], g = d[i + 1], b = d[i + 2];
                    if (b > 170 && (b - r) > 100 && g < 150) blue++;
                    if (r < 50 && g > 90 && b > 85 && Math.abs(g - b) < 35) teal++;
                }
                return { blue, teal };
            }
            """
        );
        Assert.IsGreaterThan(
            20,
            lightSeries.GetProperty("blue").GetInt32(),
            $"Expected primary Blue series pixels in Light mode after live update, got {lightSeries}"
        );
        Assert.IsGreaterThan(
            20,
            lightSeries.GetProperty("teal").GetInt32(),
            $"Expected tertiary Teal series pixels in Light mode after live update, got {lightSeries}"
        );

        // Hover to display Light tooltip and verify high-contrast surface + dark ink text
        await cpuChart.ScrollIntoViewIfNeededAsync();
        var cpuBox = await cpuChart.BoundingBoxAsync();
        Assert.IsNotNull(cpuBox);
        await Page.Mouse.MoveAsync(
            cpuBox.X + cpuBox.Width * 0.55f,
            cpuBox.Y + cpuBox.Height * 0.55f,
            new() { Steps = 2 }
        );

        await Page.WaitForFunctionAsync(
            """
            () => {
                const canvas = document.querySelectorAll(
                    '[data-testid="overview-timeseries-card"] [data-testid="telemetry-chart-canvas"]'
                )[2];
                if (!canvas || !window.__preHoverCanvasData) return false;
                const d = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height).data;
                const prev = window.__preHoverCanvasData;
                if (d.length !== prev.length) return false;
                let changed = 0;
                for (let i = 0; i < d.length; i += 4) {
                    if (Math.abs(d[i] - prev[i]) + Math.abs(d[i + 1] - prev[i + 1]) + Math.abs(d[i + 2] - prev[i + 2]) > 25) {
                        changed++;
                    }
                }
                return changed > 200;
            }
            """
        );

        var lightTooltip = await cpuChart.EvaluateAsync<JsonElement>(
            """
            canvas => {
                const d = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height).data;
                const prev = window.__preHoverCanvasData;
                let changed = 0;
                let lightBg = 0;
                let darkInk = 0;
                let monochromeTeal = 0;
                for (let i = 0; i < d.length; i += 4) {
                    const diff = Math.abs(d[i] - prev[i]) + Math.abs(d[i + 1] - prev[i + 1]) + Math.abs(d[i + 2] - prev[i + 2]);
                    if (diff <= 25) continue;
                    changed++;
                    const r = d[i], g = d[i + 1], b = d[i + 2];
                    if (r >= 248 && g >= 248 && b >= 248) lightBg++;
                    if (Math.max(r, g, b) < 100) darkInk++;
                    if (r < 35 && g > 95 && g < 135 && b > 90 && b < 130) monochromeTeal++;
                }
                return { changed, lightBg, darkInk, monochromeTeal };
            }
            """
        );
        Assert.IsGreaterThan(
            200,
            lightTooltip.GetProperty("lightBg").GetInt32(),
            $"Expected bright Light tooltip surface pixels, got {lightTooltip}"
        );
        Assert.IsGreaterThan(
            20,
            lightTooltip.GetProperty("darkInk").GetInt32(),
            $"Expected high-contrast dark tooltip text pixels in Light mode, got {lightTooltip}"
        );
        Assert.IsLessThan(
            lightTooltip.GetProperty("lightBg").GetInt32() / 4,
            lightTooltip.GetProperty("monochromeTeal").GetInt32(),
            $"Tooltip unexpectedly collapsed to monochrome teal in Light mode: {lightTooltip}"
        );

        // 2. Dark mode: switch theme, verify distinct sky-blue/mint-teal series & readable tooltip
        await Page.Mouse.MoveAsync(0, 0);
        await Page.Locator("button[aria-label*='Theme:']").First.ClickAsync();
        await Page.Locator("button[role='menuitem']", new() { HasText = "Dark" }).ClickAsync();
        await Expect(Page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");

        await Page.WaitForFunctionAsync(
            """
            () => {
                const canvas = document.querySelectorAll(
                    '[data-testid="overview-timeseries-card"] [data-testid="telemetry-chart-canvas"]'
                )[2];
                if (!canvas) return false;
                const img = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height);
                const d = img.data;
                let skyBlue = 0;
                let mintTeal = 0;
                for (let i = 0; i < d.length; i += 4) {
                    if (d[i + 3] < 128) continue;
                    const r = d[i], g = d[i + 1], b = d[i + 2];
                    if (b > 200 && g > 130 && r < 140) skyBlue++;
                    if (g > 180 && b > 160 && r < 90) mintTeal++;
                }
                if (skyBlue > 20 && mintTeal > 20) {
                    window.__preHoverCanvasData = new Uint8ClampedArray(d);
                    return true;
                }
                return false;
            }
            """
        );

        await cpuChart.ScrollIntoViewIfNeededAsync();
        cpuBox = await cpuChart.BoundingBoxAsync();
        Assert.IsNotNull(cpuBox);
        await Page.Mouse.MoveAsync(
            cpuBox.X + cpuBox.Width * 0.55f,
            cpuBox.Y + cpuBox.Height * 0.55f,
            new() { Steps = 2 }
        );

        await Page.WaitForFunctionAsync(
            """
            () => {
                const canvas = document.querySelectorAll(
                    '[data-testid="overview-timeseries-card"] [data-testid="telemetry-chart-canvas"]'
                )[2];
                if (!canvas || !window.__preHoverCanvasData) return false;
                const d = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height).data;
                const prev = window.__preHoverCanvasData;
                if (d.length !== prev.length) return false;
                let changed = 0;
                for (let i = 0; i < d.length; i += 4) {
                    if (Math.abs(d[i] - prev[i]) + Math.abs(d[i + 1] - prev[i + 1]) + Math.abs(d[i + 2] - prev[i + 2]) > 25) {
                        changed++;
                    }
                }
                return changed > 200;
            }
            """
        );

        var darkTooltip = await cpuChart.EvaluateAsync<JsonElement>(
            """
            canvas => {
                const d = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height).data;
                const prev = window.__preHoverCanvasData;
                let changed = 0;
                let darkBg = 0;
                let brightInk = 0;
                let monochromeTeal = 0;
                for (let i = 0; i < d.length; i += 4) {
                    const diff = Math.abs(d[i] - prev[i]) + Math.abs(d[i + 1] - prev[i + 1]) + Math.abs(d[i + 2] - prev[i + 2]);
                    if (diff <= 25) continue;
                    changed++;
                    const r = d[i], g = d[i + 1], b = d[i + 2];
                    if (r >= 40 && r <= 75 && g >= 40 && g <= 75 && b >= 40 && b <= 75) darkBg++;
                    if (r > 190 && g > 190 && b > 190 && Math.abs(r - g) < 20 && Math.abs(g - b) < 20) brightInk++;
                    if (r < 65 && g > 180 && b > 160) monochromeTeal++;
                }
                return { changed, darkBg, brightInk, monochromeTeal };
            }
            """
        );
        Assert.IsGreaterThan(
            200,
            darkTooltip.GetProperty("darkBg").GetInt32(),
            $"Expected elevated Dark tooltip surface pixels, got {darkTooltip}"
        );
        Assert.IsGreaterThan(
            20,
            darkTooltip.GetProperty("brightInk").GetInt32(),
            $"Expected high-contrast light tooltip text pixels in Dark mode, got {darkTooltip}"
        );
        Assert.IsLessThan(
            darkTooltip.GetProperty("darkBg").GetInt32() / 4,
            darkTooltip.GetProperty("monochromeTeal").GetInt32(),
            $"Tooltip unexpectedly collapsed to monochrome teal in Dark mode: {darkTooltip}"
        );

        // 3. Verify 360px mobile viewport renders charts with zero horizontal overflow
        await Page.Mouse.MoveAsync(0, 0);
        await Page.SetViewportSizeAsync(360, 640);
        await Expect(overviewCharts).ToHaveCountAsync(4);
        var mobileOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(
            mobileOverflow,
            "/dashboard charts overflowed horizontally at 360px mobile width."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task PhysicalHostGrouping_ConsolidatesColocatedContainers_AndDeduplicatesSaturationAlarms()
    {
        await RegisterAndLoginAsync();

        var token = await GetAccessTokenAsync();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );

        foreach (var appName in new[] { "CoachNas", "SlideNas" })
        {
            var appResp = await httpClient.PostAsJsonAsync(
                "/api/applications",
                new CreateApplicationRequest(appName, ApplicationEnvironment.Production)
            );
            Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
            var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
            Assert.IsNotNull(app);

            var keyResp = await httpClient.PostAsJsonAsync(
                $"/api/applications/{app.Id}/keys",
                new CreateIngestionKeyRequest($"{appName} Key")
            );
            Assert.AreEqual(HttpStatusCode.Created, keyResp.StatusCode);
            var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
            Assert.IsNotNull(key);

            var req = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
            {
                Content = JsonContent.Create(
                    new IngestBatchRequest(
                        AppVersion: "1.12.2",
                        Host: new IngestHostDescriptor(
                            HostName: "docker-container",
                            InstanceId: "dotnet-api",
                            Role: HostRole.DotNetApi,
                            OsDescription: "Ubuntu 24.04.5 LTS",
                            Architecture: "X64",
                            CpuModel: "AMD EPYC 9124 16-Core Processor",
                            LogicalCores: 16,
                            TotalMemoryMb: 65536
                        ),
                        Metrics:
                        [
                            new IngestMetricSampleItem(
                                Timestamp: DateTimeOffset.UtcNow,
                                CpuPercent: 3.4,
                                ProcessCpuPercent: 0.9,
                                RamUsedMb: 60495,
                                RamTotalMb: 65536,
                                RamPercent: 92.3,
                                GcHeapMb: 46.8,
                                DiskUsedPercent: 10.9
                            ),
                        ]
                    )
                ),
            };
            req.Headers.Add("X-Lenser-Key", key.PlaintextKey);
            var resp = await httpClient.SendAsync(req);
            Assert.AreEqual(HttpStatusCode.Accepted, resp.StatusCode);
        }

        await Page.Locator("a[routerlink='/hosts']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Hosts & GPU Fleet");

        var banner = Page.GetByTestId("colocated-hosts-banner");
        await Expect(banner).ToBeVisibleAsync();

        await Page.GetByTestId("group-colocated-btn").ClickAsync();
        var dialog = Page.Locator("app-host-group-dialog");
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(dialog.GetByTestId("physical-host-name-input"))
            .ToHaveValueAsync("truenas-scale");

        await dialog.GetByTestId("save-host-group-btn").ClickAsync();
        await Expect(dialog).ToHaveCountAsync(0);

        var groupedCard = Page.GetByTestId("host-card").Filter(new() { HasText = "truenas-scale" });
        await Expect(groupedCard).ToHaveCountAsync(1);
        await Expect(groupedCard.GetByTestId("host-group-count-badge"))
            .ToContainTextAsync("2 containers");
        await Expect(groupedCard.GetByTestId("nested-host-instance")).ToHaveCountAsync(2);

        // Verify 1:1 circular geometry on compact icon button
        var editBtnBox = await groupedCard.GetByTestId("edit-host-group-btn").BoundingBoxAsync();
        Assert.IsNotNull(editBtnBox);
        Assert.IsLessThanOrEqualTo(
            1.5f,
            Math.Abs(editBtnBox.Width - editBtnBox.Height),
            $"Edit host group icon button must be 1:1 circular (got {editBtnBox.Width}x{editBtnBox.Height})."
        );

        // Navigate into container detail and verify sibling container switcher
        await groupedCard.GetByTestId("nested-host-instance").First.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex(".*/hosts/.*"));
        await Expect(Page.GetByTestId("sibling-instances-card")).ToBeVisibleAsync();
        await Expect(Page.GetByTestId("sibling-instance-link")).ToHaveCountAsync(2);

        // Evaluate alarms -> exactly 1 machine saturation incident
        await Page.Locator("a[routerlink='/alarms']").First.ClickAsync();
        await Page.GetByTestId("evaluate-alarms-btn").ClickAsync();
        var satCards = Page.GetByTestId("incident-card")
            .Filter(new() { HasText = "Resource saturation on truenas-scale" });
        await Expect(satCards).ToHaveCountAsync(1);

        // 360px mobile overflow checks across /hosts, dialog, and /hosts/:id
        await Page.SetViewportSizeAsync(360, 800);
        await Page.GotoAsync($"{ServerUrl}/hosts");
        await Expect(Page.GetByTestId("host-card").First).ToBeVisibleAsync();
        var hostsOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(hostsOverflow, "/hosts overflowed horizontally at 360px width.");

        await Page.GetByTestId("open-group-hosts-btn").ClickAsync();
        await Expect(Page.Locator("app-host-group-dialog")).ToBeVisibleAsync();
        var dialogOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(dialogOverflow, "HostGroupDialog overflowed horizontally at 360px width.");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(Page.Locator("app-host-group-dialog")).ToHaveCountAsync(0);

        await groupedCard.GetByTestId("nested-host-instance").First.ClickAsync();
        await Expect(Page.GetByTestId("sibling-instances-card")).ToBeVisibleAsync();
        var detailOverflow = await Page.EvaluateAsync<bool>(
            "() => document.documentElement.scrollWidth > window.innerWidth + 1"
        );
        Assert.IsFalse(detailOverflow, "/hosts/:id overflowed horizontally at 360px width.");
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
