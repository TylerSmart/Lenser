using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Serilog.Events;
using Serilog.Parsing;
using TylerSmart.Lenser.AspNetCore;
using TylerSmart.Lenser.Protocol;

namespace App.Core.UnitTests;

[TestClass]
public sealed class LenserDotNetSdkTests
{
    [TestMethod]
    public void AddLenser_WhenUnconfigured_IsSafeNoOp()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();

        services.AddLenser(config);

        Assert.IsFalse(services.Any(s => s.ServiceType == typeof(IStartupFilter)));
        Assert.IsFalse(services.Any(s => s.ServiceType == typeof(LenserTelemetryQueue)));
    }

    [TestMethod]
    public void LogDeduplicator_SuppressesILoggerProviderWhenSerilogSinkIsActive()
    {
        var queue = new LenserTelemetryQueue(Options.Create(new LenserOptions()));
        var dedup = new LenserLogDeduplicator();
        var sink = new LenserSerilogSink(queue, dedup, Options.Create(new LenserOptions()));
        using var provider = new LenserLoggerProvider(queue, dedup);
        var logger = provider.CreateLogger("OrdersController");

        // Before Serilog emits, ILoggerProvider captures logs
        logger.LogInformation("Before serilog");
        var batch1 = queue.DrainBatch(50, "1.0.0", new LenserHostPayload("host", "inst"));
        Assert.IsNotNull(batch1?.Logs);
        Assert.HasCount(1, batch1.Logs);

        // Once Serilog sink emits, ILoggerProvider suppresses duplicates
        var logEvent = new LogEvent(
            DateTimeOffset.UtcNow,
            LogEventLevel.Information,
            null,
            new MessageTemplateParser().Parse("Via serilog"),
            []
        );
        sink.Emit(logEvent);
        logger.LogInformation("Duplicate via ILogger");

        var batch2 = queue.DrainBatch(50, "1.0.0", new LenserHostPayload("host", "inst"));
        Assert.IsNotNull(batch2?.Logs);
        Assert.HasCount(1, batch2.Logs);
        Assert.AreEqual("Via serilog", batch2.Logs[0].Message);
    }

    [TestMethod]
    public void ProtocolRedactorAndFingerprinter_SanitizeSqlAndGroupStackTraces()
    {
        var sql = LenserRedactor.SanitizeSqlCommandText(
            "SELECT * FROM Users WHERE Email = 'alice@example.com' AND Id = @p0"
        );
        Assert.AreEqual("SELECT * FROM Users WHERE Email = '?' AND Id = @p0", sql);

        var fp1 = LenserExceptionFingerprinter.ComputeFingerprint(
            "TypeError",
            "at submit (https://host/chunk-AAAAAA.js:1:20)"
        );
        var fp2 = LenserExceptionFingerprinter.ComputeFingerprint(
            "TypeError",
            "at submit (https://host/chunk-BBBBBB.js:1:99)"
        );
        Assert.AreEqual(fp1, fp2);

        Assert.IsTrue(LenserRedactor.IsCapabilityHost("web.push.apple.com"));
        Assert.IsTrue(LenserRedactor.IsCapabilityHost("fcm.googleapis.com"));
        Assert.IsFalse(LenserRedactor.IsCapabilityHost("api.example.com"));
        Assert.AreEqual(
            "/[REDACTED]",
            LenserRedactor.RedactOutboundPath(new Uri("https://web.push.apple.com/QsecretToken"))
        );
        Assert.AreEqual(
            "/api/orders",
            LenserRedactor.RedactOutboundPath(new Uri("https://api.example.com/api/orders"))
        );
    }

    [TestMethod]
    public void DiagnosticObserver_Records4xxAsFailure_RedactsCapabilityPaths_AndSuppressesTraceParent()
    {
        var queue = new LenserTelemetryQueue(Options.Create(new LenserOptions()));
        var observer = new LenserDiagnosticObserver(queue, Options.Create(new LenserOptions()));

        using var activity = new Activity("TestRequest").SetIdFormat(ActivityIdFormat.W3C).Start();
        using var pushReq = new HttpRequestMessage(
            HttpMethod.Post,
            "https://web.push.apple.com/QsecretPushToken"
        );
        using var pushResp = new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            RequestMessage = pushReq,
        };

        observer.OnNext(
            new KeyValuePair<string, object?>(
                "System.Net.Http.HttpRequestOut.Start",
                new { Request = pushReq }
            )
        );
        Assert.IsFalse(
            pushReq.Headers.Contains("traceparent"),
            "Push gateway requests must not leak traceparent."
        );

        observer.OnNext(
            new KeyValuePair<string, object?>(
                "System.Net.Http.HttpRequestOut.Stop",
                new { Request = pushReq, Response = pushResp }
            )
        );

        using var apiReq = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/v1/ok");
        using var apiResp = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = apiReq };

        observer.OnNext(
            new KeyValuePair<string, object?>(
                "System.Net.Http.HttpRequestOut.Start",
                new { Request = apiReq }
            )
        );
        Assert.IsTrue(
            apiReq.Headers.Contains("traceparent"),
            "Normal outbound API requests should receive traceparent."
        );

        observer.OnNext(
            new KeyValuePair<string, object?>(
                "System.Net.Http.HttpRequestOut.Stop",
                new { Request = apiReq, Response = apiResp }
            )
        );

        var batch = queue.DrainBatch(50, "1.7.2", new LenserHostPayload("host", "inst"));
        Assert.IsNotNull(batch?.Spans);
        Assert.HasCount(2, batch.Spans);

        var pushSpan = batch.Spans[0];
        Assert.AreEqual("web.push.apple.com", pushSpan.Target);
        Assert.AreEqual("POST /[REDACTED]", pushSpan.OperationName);
        Assert.AreEqual(400, pushSpan.StatusCode);
        Assert.IsFalse(pushSpan.Success);
        Assert.IsFalse(
            pushSpan.OperationName.Contains("QsecretPushToken", StringComparison.Ordinal)
        );

        var okSpan = batch.Spans[1];
        Assert.AreEqual("GET /v1/ok", okSpan.OperationName);
        Assert.AreEqual(200, okSpan.StatusCode);
        Assert.IsTrue(okSpan.Success);
    }

    [TestMethod]
    public async Task Middleware_UsesActiveActivitySpanId_SoChildSpansNestUnderInboundRequest()
    {
        var queue = new LenserTelemetryQueue(Options.Create(new LenserOptions()));
        var options = Options.Create(new LenserOptions());
        string? observedActivitySpanId = null;

        var middleware = new LenserMiddleware(
            ctx =>
            {
                observedActivitySpanId = Activity.Current?.SpanId.ToHexString();
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                return Task.CompletedTask;
            },
            queue,
            options
        );

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = HttpMethods.Post;
        httpContext.Request.Path = "/api/push/test";

        await middleware.InvokeAsync(httpContext);

        var batch = queue.DrainBatch(50, "1.7.2", new LenserHostPayload("host", "inst"));
        Assert.IsNotNull(batch?.Requests);
        Assert.HasCount(1, batch.Requests);
        Assert.IsNotNull(observedActivitySpanId);
        Assert.AreEqual(observedActivitySpanId, batch.Requests[0].SpanId);
    }

    [TestMethod]
    public async Task Middleware_SuppressesDownstreamTelemetryOnExcludedPath_PreventingOrphanSpans()
    {
        var queue = new LenserTelemetryQueue(Options.Create(new LenserOptions()));
        var options = Options.Create(new LenserOptions());
        var observer = new LenserDiagnosticObserver(queue, options);
        bool? suppressedInsideNext = null;

        var middleware = new LenserMiddleware(
            ctx =>
            {
                suppressedInsideNext = LenserSuppressionScope.IsSuppressed;
                using var req = new HttpRequestMessage(
                    HttpMethod.Get,
                    "https://downstream.example/internal"
                );
                using var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = req,
                };
                observer.OnNext(
                    new KeyValuePair<string, object?>(
                        "System.Net.Http.HttpRequestOut.Start",
                        new { Request = req }
                    )
                );
                observer.OnNext(
                    new KeyValuePair<string, object?>(
                        "System.Net.Http.HttpRequestOut.Stop",
                        new { Request = req, Response = resp }
                    )
                );
                ctx.Response.StatusCode = StatusCodes.Status202Accepted;
                return Task.CompletedTask;
            },
            queue,
            options
        );

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = HttpMethods.Post;
        httpContext.Request.Path = "/api/ingest";

        using var activity = new Activity("ExcludedIngest")
            .SetIdFormat(ActivityIdFormat.W3C)
            .Start();
        await middleware.InvokeAsync(httpContext);

        Assert.IsTrue(suppressedInsideNext);
        Assert.IsFalse(LenserSuppressionScope.IsSuppressed);
        Assert.IsNull(queue.DrainBatch(50, "1.12.1", new LenserHostPayload("host", "inst")));
    }

    [TestMethod]
    public void CoreSuppressionScope_BridgesToSdkSuppressionScopeAndRestoresOnDispose()
    {
        var prevHook = App.Core.Observability.LenserSuppressionScope.OnBeginExternalScope;
        try
        {
            App.Core.Observability.LenserSuppressionScope.OnBeginExternalScope =
                LenserSuppressionScope.Begin;

            Assert.IsFalse(App.Core.Observability.LenserSuppressionScope.IsSuppressed);
            Assert.IsFalse(LenserSuppressionScope.IsSuppressed);

            using (App.Core.Observability.LenserSuppressionScope.Begin())
            {
                Assert.IsTrue(App.Core.Observability.LenserSuppressionScope.IsSuppressed);
                Assert.IsTrue(LenserSuppressionScope.IsSuppressed);
            }

            Assert.IsFalse(App.Core.Observability.LenserSuppressionScope.IsSuppressed);
            Assert.IsFalse(LenserSuppressionScope.IsSuppressed);
        }
        finally
        {
            App.Core.Observability.LenserSuppressionScope.OnBeginExternalScope = prevHook;
        }
    }
}
