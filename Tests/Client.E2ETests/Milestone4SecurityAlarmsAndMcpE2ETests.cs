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
public sealed class Milestone4SecurityAlarmsAndMcpE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task SecurityRadar_DefaultAlarmPack_MockChannelNotifications_AndIncidentTriage_WorkEndToEnd()
    {
        await RegisterAndLoginAsync();

        // 1. Verify pre-seeded 7 default rules & configure mock:// ntfy channel via UI
        await Page.Locator("a[routerlink='/alarms']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Alarms, Incidents & Notifications");

        await Page.GetByTestId("tab-rules").ClickAsync();
        await Expect(Page.GetByTestId("alarm-rule-row")).ToHaveCountAsync(10);

        await Page.GetByTestId("tab-channels").ClickAsync();
        await Page.GetByTestId("add-channel-btn").ClickAsync();
        var chDialog = Page.Locator("app-notification-channel-dialog");
        await Expect(chDialog).ToBeVisibleAsync();
        await chDialog.Locator("input[formcontrolname='name']").FillAsync("SecOps Mock Ntfy");
        await chDialog
            .Locator("input[formcontrolname='endpointUrl']")
            .FillAsync("mock://ntfy.mock.local/ops");
        await chDialog.GetByTestId("save-channel-submit").ClickAsync();
        await Expect(chDialog).Not.ToBeVisibleAsync();

        await Expect(Page.GetByTestId("channel-card")).ToContainTextAsync("SecOps Mock Ntfy");
        await Page.GetByTestId("test-channel-btn").First.ClickAsync();
        await Expect(Page.GetByTestId("delivery-log-row").First)
            .ToContainTextAsync("Simulated 200 OK");

        await Page.GetByTestId("send-digest-btn").ClickAsync();
        await Expect(Page.GetByTestId("delivery-log-row")).ToHaveCountAsync(2);

        // 2. Register edge app & ingest passive exploit probe burst from 203.0.113.99
        var token = await GetAccessTokenAsync();
        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            token
        );

        var appResp = await httpClient.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Public Portal", ApplicationEnvironment.Production)
        );
        Assert.AreEqual(HttpStatusCode.Created, appResp.StatusCode);
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await httpClient.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Portal Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var probeBatch = new IngestBatchRequest(
            Requests: Enumerable
                .Range(0, 6)
                .Select(i => new IngestInboundRequestItem(
                    W3cTraceHelper.NewTraceId(),
                    W3cTraceHelper.NewSpanId(),
                    null,
                    DateTimeOffset.UtcNow,
                    "GET",
                    "/.env",
                    "/.env",
                    null,
                    404,
                    3.0 + i,
                    ClientIp: "203.0.113.99",
                    UserAgent: "nikto"
                ))
                .ToList()
        );
        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(probeBatch),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await httpClient.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        // 3. Open Passive Security Threat Radar & inspect offending IP
        await Page.Locator("a[routerlink='/security']").First.ClickAsync();
        await Expect(Page.Locator("h1")).ToContainTextAsync("Passive Security Threat Radar");
        await Expect(Page.GetByTestId("passive-mode-banner")).ToBeVisibleAsync();
        await Expect(
                Page.GetByTestId("offending-ip-row")
                    .Filter(new() { HasText = "203.0.113.99" })
                    .First
            )
            .ToBeVisibleAsync();

        // 4. Go back to /alarms -> evaluate rules -> live banner & incident & triage
        await Page.Locator("a[routerlink='/alarms']").First.ClickAsync();
        await Page.GetByTestId("tab-incidents").ClickAsync();
        await Page.GetByTestId("evaluate-alarms-btn").ClickAsync();

        var incidentCard = Page.GetByTestId("incident-card")
            .Filter(new() { HasText = "203.0.113.99" })
            .First;
        await Expect(incidentCard).ToBeVisibleAsync(new() { Timeout = 15000 });

        await incidentCard.GetByTestId("ack-incident-btn").ClickAsync();
        await Expect(incidentCard).ToContainTextAsync("Acknowledged");

        await incidentCard.GetByTestId("resolve-incident-btn").ClickAsync();
        await Expect(incidentCard).ToContainTextAsync("Resolved");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task MobileViewport_360px_SecurityAndAlarmsRenderWithZeroOverflow()
    {
        await RegisterAndLoginAsync();
        await Page.SetViewportSizeAsync(360, 640);

        foreach (var route in new[] { "/security", "/alarms" })
        {
            await Page.GotoAsync($"{ServerUrl}{route}");
            await Expect(Page.Locator("h1")).ToBeVisibleAsync();
            await Expect(Page.GetByTestId("mobile-bottom-nav")).ToBeVisibleAsync();

            var overflow = await Page.EvaluateAsync<bool>(
                "() => document.documentElement.scrollWidth > window.innerWidth + 1"
            );
            Assert.IsFalse(overflow, $"Route '{route}' overflowed horizontally at 360px width.");
        }

        // Also check Rules and Channels tabs at 360px
        await Page.GetByTestId("tab-rules").ClickAsync();
        Assert.IsFalse(
            await Page.EvaluateAsync<bool>(
                "() => document.documentElement.scrollWidth > window.innerWidth + 1"
            ),
            "/alarms Rules tab overflowed horizontally at 360px width."
        );

        await Page.GetByTestId("tab-channels").ClickAsync();
        Assert.IsFalse(
            await Page.EvaluateAsync<bool>(
                "() => document.documentElement.scrollWidth > window.innerWidth + 1"
            ),
            "/alarms Channels tab overflowed horizontally at 360px width."
        );
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs)]
    public async Task AlarmsChannels_DiscordWebhookAndPwaPushButton_WorkEndToEnd()
    {
        await RegisterAndLoginAsync();

        await Page.Locator("a[routerlink='/alarms']").First.ClickAsync();
        await Page.GetByTestId("tab-channels").ClickAsync();

        // 1. Add and test a mock Discord Webhook channel
        await Page.GetByTestId("add-channel-btn").ClickAsync();
        var chDialog = Page.Locator("app-notification-channel-dialog");
        await Expect(chDialog).ToBeVisibleAsync();

        await chDialog.Locator("input[formcontrolname='name']").FillAsync("SecOps Discord");
        await chDialog.Locator("mat-select[formcontrolname='channelType']").ClickAsync();
        await Page.Locator("mat-option").Filter(new() { HasText = "Discord Webhook" }).ClickAsync();
        await chDialog
            .Locator("input[formcontrolname='endpointUrl']")
            .FillAsync("mock://discord.mock.local/api/webhooks/1/tok");
        await chDialog.GetByTestId("save-channel-submit").ClickAsync();
        await Expect(chDialog).Not.ToBeVisibleAsync();

        var card = Page.GetByTestId("channel-card").Filter(new() { HasText = "SecOps Discord" });
        await Expect(card).ToContainTextAsync("SecOps Discord");
        await Expect(card).ToContainTextAsync("Discord Webhook");

        await card.GetByTestId("test-channel-btn").ClickAsync();
        await Expect(Page.GetByTestId("delivery-log-row").First)
            .ToContainTextAsync("Simulated 200 OK");

        // 2. Open PWA Push Devices panel directly from Alarms -> Channels card
        await Expect(Page.GetByTestId("pwa-push-card")).ToBeVisibleAsync();
        await Page.GetByTestId("manage-pwa-push-btn").ClickAsync();
        await Expect(Page.Locator("app-push-notifications-panel")).ToBeVisibleAsync();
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
