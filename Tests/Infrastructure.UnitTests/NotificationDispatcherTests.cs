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
}
