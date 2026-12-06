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
