using Microsoft.AspNetCore.Hosting;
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
    }
}
