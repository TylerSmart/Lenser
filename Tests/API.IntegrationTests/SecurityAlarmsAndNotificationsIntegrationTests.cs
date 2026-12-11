using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using App.Core.Alarms;
using App.Core.Applications;
using App.Core.Authentication;
using App.Core.Common;
using App.Core.Ingestion;
using App.Core.Notifications;
using App.Core.Observability;
using App.Core.Push;
using App.Core.Security;
using App.Infrastructure.Push;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class SecurityAlarmsAndNotificationsIntegrationTests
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
    public async Task SecurityRadar_DefaultAlarms_MockNotifications_AndSignalRAlert_WorkEndToEnd()
    {
        var auth = await RegisterAndAuthorizeAsync("secops@example.com", "secops", "Password123!");

        // 1. Verify startup seeded all 7 default alarm rules
        var rules = await _client.GetFromJsonAsync<List<AlarmRuleDto>>("/api/alarms/rules");
        Assert.IsNotNull(rules);
        Assert.IsGreaterThanOrEqualTo(7, rules.Count);

        // 2. Create mock:// ntfy channel & verify Test + Digest notifications
        var chResp = await _client.PostAsJsonAsync(
            "/api/notifications/channels",
            new CreateNotificationChannelRequest(
                Name: "SecOps Mock Ntfy",
                ChannelType: NotificationChannelType.Ntfy,
                EndpointUrl: "mock://ntfy.mock.local/secops",
                MinSeverity: AlarmSeverity.Warning,
                EnableScheduledDigest: true
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, chResp.StatusCode);
        var channel = await chResp.Content.ReadFromJsonAsync<NotificationChannelDto>();
        Assert.IsNotNull(channel);

        var testResp = await _client.PostAsync(
            $"/api/notifications/channels/{channel.Id}/test",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, testResp.StatusCode);
        var testRes = await testResp.Content.ReadFromJsonAsync<NotificationDispatchResultDto>();
        Assert.IsNotNull(testRes);
        Assert.AreEqual(1, testRes.SuccessCount);

        var digestResp = await _client.PostAsJsonAsync(
            "/api/notifications/digest",
            new SendNotificationDigestRequest(channel.Id, 24)
        );
        Assert.AreEqual(HttpStatusCode.OK, digestResp.StatusCode);

        // 3. Connect SignalR WebSocket to observe real-time Alarm broadcast
        var negResp = await _client.PostAsync(
            "/api/hubs/telemetry/negotiate?negotiateVersion=1",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, negResp.StatusCode);
        using var negDoc = JsonDocument.Parse(await negResp.Content.ReadAsStringAsync());
        var connToken = negDoc.RootElement.GetProperty("connectionToken").GetString()!;

        var wsClient = _factory.Server.CreateWebSocketClient();
        using var ws = await wsClient.ConnectAsync(
            new Uri(
                _factory.Server.BaseAddress,
                $"/api/hubs/telemetry?id={Uri.EscapeDataString(connToken)}&access_token={Uri.EscapeDataString(auth.Token)}"
            ),
            CancellationToken.None
        );
        await ws.SendAsync(
            Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e"),
            WebSocketMessageType.Text,
            true,
            CancellationToken.None
        );
        var ackBuf = new byte[512];
        await ws.ReceiveAsync(ackBuf, CancellationToken.None);

        // 4. Create app + key & ingest 6 passive exploit probe bursts from 198.51.100.88
        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Edge API", ApplicationEnvironment.Production)
        );
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);

        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Edge Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var probeItems = Enumerable
            .Range(0, 6)
            .Select(i => new IngestInboundRequestItem(
                W3cTraceHelper.NewTraceId(),
                W3cTraceHelper.NewSpanId(),
                null,
                DateTimeOffset.UtcNow,
                "GET",
                "/.env",
                "/.env",
                "q=' OR 1=1--",
                404,
                2.5 + i,
                ClientIp: "198.51.100.88",
                UserAgent: "nikto"
            ))
            .ToList();

        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(new IngestBatchRequest(Requests: probeItems)),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await _client.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        // 5. Verify passive Security Radar
        var radar = await _client.GetFromJsonAsync<SecurityRadarOverviewDto>(
            $"/api/security/radar?applicationId={app.Id}&windowMinutes=60"
        );
        Assert.IsNotNull(radar);
        Assert.AreEqual(6L, radar.TotalThreatEvents);
        Assert.AreEqual("198.51.100.88", radar.TopOffendingIps[0].ClientIp);

        // 6. Evaluate alarm rules -> triggers incident, notifies mock:// channel & broadcasts over SignalR
        var evalResp = await _client.PostAsync("/api/alarms/evaluate", null);
        Assert.AreEqual(HttpStatusCode.OK, evalResp.StatusCode);
        var evalSummary = await evalResp.Content.ReadFromJsonAsync<AlarmEvaluationSummaryDto>();
        Assert.IsNotNull(evalSummary);
        Assert.IsGreaterThanOrEqualTo(1, evalSummary.IncidentsTriggered);
        Assert.IsGreaterThanOrEqualTo(1, evalSummary.NotificationsDispatched);

        // Read SignalR alarm frame
        using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var msgBuf = new byte[16384];
        var sb = new StringBuilder();
        while (!readCts.IsCancellationRequested)
        {
            var r = await ws.ReceiveAsync(msgBuf, readCts.Token);
            sb.Append(Encoding.UTF8.GetString(msgBuf, 0, r.Count));
            if (sb.ToString().Contains("Exploit probes", StringComparison.Ordinal))
            {
                break;
            }
        }
        StringAssert.Contains(sb.ToString(), "Exploit probes");
        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", CancellationToken.None);

        // 7. Acknowledge and resolve incident via REST API
        var incidents = await _client.GetFromJsonAsync<PagedResultDto<AlarmIncidentDto>>(
            $"/api/alarms/incidents?applicationId={app.Id}"
        );
        Assert.IsNotNull(incidents);
        Assert.IsGreaterThanOrEqualTo(1, incidents.TotalCount);
        var incId = incidents.Items[0].Id;

        var ackResp = await _client.PostAsync($"/api/alarms/incidents/{incId}/acknowledge", null);
        Assert.AreEqual(HttpStatusCode.OK, ackResp.StatusCode);
        var resResp = await _client.PostAsync($"/api/alarms/incidents/{incId}/resolve", null);
        Assert.AreEqual(HttpStatusCode.OK, resResp.StatusCode);

        var deliveryLogs = await _client.GetFromJsonAsync<List<NotificationDeliveryLogDto>>(
            $"/api/notifications/deliveries?channelId={channel.Id}"
        );
        Assert.IsNotNull(deliveryLogs);
        Assert.IsGreaterThanOrEqualTo(3, deliveryLogs.Count); // Test + Digest + Alarm
    }

    [TestMethod]
    public async Task DiscordWebhook_AndWebPush_AlarmAndDigestDelivery_WorkEndToEnd()
    {
        await RegisterAndAuthorizeAsync("discordpush@example.com", "discordpush", "Password123!");

        // 1. Create DiscordWebhook channel and test + digest
        var chResp = await _client.PostAsJsonAsync(
            "/api/notifications/channels",
            new CreateNotificationChannelRequest(
                Name: "SecOps Mock Discord",
                ChannelType: NotificationChannelType.DiscordWebhook,
                EndpointUrl: "mock://discord.mock.local/api/webhooks/1/tok",
                MinSeverity: AlarmSeverity.Info,
                EnableScheduledDigest: true
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, chResp.StatusCode);
        var channel = await chResp.Content.ReadFromJsonAsync<NotificationChannelDto>();
        Assert.IsNotNull(channel);
        Assert.AreEqual(NotificationChannelType.DiscordWebhook, channel.ChannelType);

        var testResp = await _client.PostAsync(
            $"/api/notifications/channels/{channel.Id}/test",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, testResp.StatusCode);
        var testRes = await testResp.Content.ReadFromJsonAsync<NotificationDispatchResultDto>();
        Assert.IsNotNull(testRes);
        Assert.AreEqual(1, testRes.SuccessCount);

        // 2. Register simulated Web Push subscription
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var p = ecdh.ExportParameters(false);
        var pub = new byte[65];
        pub[0] = 0x04;
        Buffer.BlockCopy(p.Q.X!, 0, pub, 33 - p.Q.X!.Length, p.Q.X!.Length);
        Buffer.BlockCopy(p.Q.Y!, 0, pub, 65 - p.Q.Y!.Length, p.Q.Y!.Length);
        var p256dh = WebPushCrypto.Base64UrlEncode(pub);
        var authSecret = WebPushCrypto.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));

        var subResp = await _client.PostAsJsonAsync(
            "/api/push/subscriptions",
            new RegisterPushSubscriptionRequest(
                "https://push.example.com/lenser-alarm-device",
                p256dh,
                authSecret,
                "OnCall Phone"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, subResp.StatusCode);

        // 3. Broadcast health digest -> delivers Discord channel AND Web Push subscription
        var digestResp = await _client.PostAsJsonAsync(
            "/api/notifications/digest",
            new SendNotificationDigestRequest(null, 24)
        );
        Assert.AreEqual(HttpStatusCode.OK, digestResp.StatusCode);

        var subsAfterDigest = await _client.GetFromJsonAsync<List<PushSubscriptionDto>>(
            "/api/push/subscriptions"
        );
        Assert.IsNotNull(subsAfterDigest);
        Assert.HasCount(1, subsAfterDigest);
        var firstDelivery = subsAfterDigest[0].LastDeliveredAt;
        Assert.IsNotNull(firstDelivery);
        StringAssert.Contains(subsAfterDigest[0].LastDeliveryStatus ?? "", "201");

        // 4. Ingest probe burst & evaluate alarms -> pushes incident notification to Web Push device
        var appResp = await _client.PostAsJsonAsync(
            "/api/applications",
            new CreateApplicationRequest("Push Edge API", ApplicationEnvironment.Production)
        );
        var app = await appResp.Content.ReadFromJsonAsync<ApplicationDto>();
        Assert.IsNotNull(app);
        var keyResp = await _client.PostAsJsonAsync(
            $"/api/applications/{app.Id}/keys",
            new CreateIngestionKeyRequest("Push Edge Key")
        );
        var key = await keyResp.Content.ReadFromJsonAsync<CreatedIngestionKeyDto>();
        Assert.IsNotNull(key);

        var probeItems = Enumerable
            .Range(0, 6)
            .Select(i => new IngestInboundRequestItem(
                W3cTraceHelper.NewTraceId(),
                W3cTraceHelper.NewSpanId(),
                null,
                DateTimeOffset.UtcNow,
                "GET",
                "/.env",
                "/.env",
                "q=' OR 1=1--",
                404,
                2.5 + i,
                ClientIp: "198.51.100.77",
                UserAgent: "nikto"
            ))
            .ToList();

        var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/ingest")
        {
            Content = JsonContent.Create(new IngestBatchRequest(Requests: probeItems)),
        };
        ingestReq.Headers.Add("X-Lenser-Key", key.PlaintextKey);
        var ingestResp = await _client.SendAsync(ingestReq);
        Assert.AreEqual(HttpStatusCode.Accepted, ingestResp.StatusCode);

        var evalResp = await _client.PostAsync("/api/alarms/evaluate", null);
        Assert.AreEqual(HttpStatusCode.OK, evalResp.StatusCode);
        var evalSummary = await evalResp.Content.ReadFromJsonAsync<AlarmEvaluationSummaryDto>();
        Assert.IsNotNull(evalSummary);
        Assert.IsGreaterThanOrEqualTo(1, evalSummary.IncidentsTriggered);
        Assert.IsGreaterThanOrEqualTo(2, evalSummary.NotificationsDispatched);

        var subsAfterAlarm = await _client.GetFromJsonAsync<List<PushSubscriptionDto>>(
            "/api/push/subscriptions"
        );
        Assert.IsNotNull(subsAfterAlarm);
        Assert.IsTrue(subsAfterAlarm[0].LastDeliveredAt >= firstDelivery);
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
}
