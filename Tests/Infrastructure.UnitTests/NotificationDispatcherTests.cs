using System.Net;
using App.Core.Notifications;
using App.Core.Observability;
using App.Infrastructure.Notifications;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Infrastructure.UnitTests;

[TestClass]
public sealed class NotificationDispatcherTests
{
    private sealed class CapturingHttpHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }
        public bool HadInternalMarker { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            LastRequest = request;
            LastBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            HadInternalMarker =
                request.Options.TryGetValue(
                    new HttpRequestOptionsKey<bool>("Lenser.SdkInternalRequest"),
                    out var val
                ) && val;

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [TestMethod]
    public async Task DispatchAsync_SimulatesMockExampleAndInvalidEndpoints()
    {
        using var client = new HttpClient();
        var dispatcher = new NotificationDispatcher(client);

        var ntfyMock = await dispatcher.DispatchAsync(
            new NotificationDispatchCommand(
                NotificationChannelType.Ntfy,
                "Ops",
                "mock://ntfy.mock.local/ops",
                null,
                null,
                null,
                null,
                null,
                null,
                true,
                "Alert",
                "Something happened",
                AlarmSeverity.Critical
            )
        );
        Assert.IsTrue(ntfyMock.Success);
        StringAssert.Contains(ntfyMock.ResponseSummary, "Simulated 200 OK");

        var slackMock = await dispatcher.DispatchAsync(
            new NotificationDispatchCommand(
                NotificationChannelType.SlackWebhook,
                "Slack",
                "https://hooks.example.com/services/123",
                null,
                null,
                null,
                null,
                null,
                null,
                true,
                "Alert",
                "Body"
            )
        );
        Assert.IsTrue(slackMock.Success);
        StringAssert.Contains(slackMock.ResponseSummary, "Simulated 200 OK");

        var smtpMock = await dispatcher.DispatchAsync(
            new NotificationDispatchCommand(
                NotificationChannelType.SmtpEmail,
                "SMTP",
                null,
                null,
                "ops@example.com",
                "smtp.example.invalid",
                587,
                null,
                null,
                true,
                "Alert",
                "Body"
            )
        );
        Assert.IsTrue(smtpMock.Success);
        StringAssert.Contains(smtpMock.ResponseSummary, "Simulated SMTP 250 OK");
    }

    [TestMethod]
    public async Task DispatchAsync_RealHttpRequests_SetAntiRecursionMarkerAndPayload()
    {
        using var handler = new CapturingHttpHandler();
        using var client = new HttpClient(handler);
        var dispatcher = new NotificationDispatcher(client);

        var res = await dispatcher.DispatchAsync(
            new NotificationDispatchCommand(
                NotificationChannelType.SlackWebhook,
                "Slack Real",
                "https://hooks.slack.test/services/abc",
                null,
                null,
                null,
                null,
                null,
                null,
                true,
                "CPU Spike",
                "CPU at 96%"
            )
        );

        Assert.IsTrue(res.Success);
        Assert.IsTrue(handler.HadInternalMarker);
        Assert.IsNotNull(handler.LastBody);
        StringAssert.Contains(handler.LastBody, "CPU Spike");
        StringAssert.Contains(handler.LastBody, "CPU at 96%");
    }

    [TestMethod]
    public async Task DispatchAsync_DiscordWebhook_PostsSeverityEmbedAndRejectsLocalhost()
    {
        using var handler = new CapturingHttpHandler();
        using var client = new HttpClient(handler);
        var dispatcher = new NotificationDispatcher(client);

        var criticalRes = await dispatcher.DispatchAsync(
            new NotificationDispatchCommand(
                NotificationChannelType.DiscordWebhook,
                "Ops Discord",
                "https://discord.com/api/webhooks/123456/abcdef",
                null,
                null,
                null,
                null,
                null,
                null,
                true,
                new string('A', 300),
                "Critical failure detected",
                AlarmSeverity.Critical
            )
        );

        Assert.IsTrue(criticalRes.Success);
        Assert.IsTrue(handler.HadInternalMarker);
        Assert.IsNotNull(handler.LastBody);
        StringAssert.Contains(handler.LastBody, "\"username\":\"Lenser\"");
        StringAssert.Contains(handler.LastBody, "\"color\":15548997");
        StringAssert.Contains(handler.LastBody, "Lenser \\u00B7 Ops Discord");

        var warningRes = await dispatcher.DispatchAsync(
            new NotificationDispatchCommand(
                NotificationChannelType.DiscordWebhook,
                "Warn Discord",
                "https://discord.com/api/webhooks/123456/abcdef",
                null,
                null,
                null,
                null,
                null,
                null,
                true,
                "High Latency",
                "p95 elevated",
                AlarmSeverity.Warning
            )
        );
        Assert.IsTrue(warningRes.Success);
        StringAssert.Contains(handler.LastBody!, "\"color\":16096779");

        var ssrfRes = await dispatcher.DispatchAsync(
            new NotificationDispatchCommand(
                NotificationChannelType.DiscordWebhook,
                "Local Discord",
                "http://127.0.0.1:8080/api/webhooks/1/2",
                null,
                null,
                null,
                null,
                null,
                null,
                true,
                "Subject",
                "Body",
                AlarmSeverity.Info
            )
        );
        Assert.IsFalse(ssrfRes.Success);
        StringAssert.Contains(ssrfRes.ResponseSummary, "not permitted");

        var simRes = await dispatcher.DispatchAsync(
            new NotificationDispatchCommand(
                NotificationChannelType.DiscordWebhook,
                "Mock Discord",
                "mock://discord.mock.local/api/webhooks/1/2",
                null,
                null,
                null,
                null,
                null,
                null,
                true,
                "Sim",
                "Sim Body",
                AlarmSeverity.Info
            )
        );
        Assert.IsTrue(simRes.Success);
        StringAssert.Contains(simRes.ResponseSummary, "Simulated 200 OK");
    }
}
