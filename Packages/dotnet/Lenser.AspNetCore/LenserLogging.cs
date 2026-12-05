using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Serilog.Core;
using Serilog.Events;
using TylerSmart.Lenser.Protocol;

namespace TylerSmart.Lenser.AspNetCore;

public sealed class LenserLogDeduplicator
{
    private volatile bool _serilogActive;

    public bool IsSerilogActive => _serilogActive;

    public void MarkSerilogActive() => _serilogActive = true;
}

public sealed class LenserSerilogSink(
    LenserTelemetryQueue queue,
    LenserLogDeduplicator deduplicator,
    IOptions<LenserOptions> options
) : ILogEventSink
{
    public void Emit(LogEvent logEvent)
    {
        deduplicator.MarkSerilogActive();

        if (LenserSuppressionScope.IsSuppressed)
        {
            return;
        }

        var category = logEvent.Properties.TryGetValue("SourceContext", out var sc)
            ? sc.ToString().Trim('"')
            : "App";

        if (
            category.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase)
            && logEvent.Level < LogEventLevel.Warning
        )
        {
            return;
        }

        if (
            logEvent.Properties.TryGetValue("RequestPath", out var reqPathVal)
            && LenserMiddleware.ShouldExclude(
                reqPathVal.ToString().Trim('"'),
                options.Value.ExcludedPathPrefixes
            )
        )
        {
            return;
        }

        var level = logEvent.Level switch
        {
            LogEventLevel.Verbose => LenserLogLevel.Trace,
            LogEventLevel.Debug => LenserLogLevel.Debug,
            LogEventLevel.Information => LenserLogLevel.Information,
            LogEventLevel.Warning => LenserLogLevel.Warning,
            LogEventLevel.Error => LenserLogLevel.Error,
            LogEventLevel.Fatal => LenserLogLevel.Critical,
            _ => LenserLogLevel.Information,
        };

        var (traceId, spanId) = ResolveActivityIds();

        string? propsJson = null;
        if (logEvent.Properties.Count > 0)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in logEvent.Properties)
            {
                dict[k] = v.ToString();
            }
            propsJson = JsonSerializer.Serialize(dict);
        }

        var message = logEvent.RenderMessage();
        if (logEvent.Exception is not null)
        {
            message = $"{message}{Environment.NewLine}{logEvent.Exception}";
        }

        queue.EnqueueLog(
            new LenserLogPayload(
                SourceRole: LenserSourceRole.DotNetApi,
                Level: level,
                Category: category,
                Message: message,
                MessageTemplate: logEvent.MessageTemplate.Text,
                PropertiesJson: propsJson,
                TraceId: traceId,
                SpanId: spanId,
                Timestamp: logEvent.Timestamp
            )
        );
    }

    internal static (string? TraceId, string? SpanId) ResolveActivityIds()
    {
        if (Activity.Current is { TraceId: var tId } && tId != default)
        {
            var traceHex = tId.ToHexString();
            var spanHex =
                Activity.Current.SpanId != default ? Activity.Current.SpanId.ToHexString() : null;
            return (traceHex, spanHex);
        }

        return (null, null);
    }
}

public sealed class LenserLoggerProvider(
    LenserTelemetryQueue queue,
    LenserLogDeduplicator deduplicator
) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) =>
        new LenserLogger(categoryName, queue, deduplicator);

    public void Dispose() { }

    private sealed class LenserLogger(
        string categoryName,
        LenserTelemetryQueue queue,
        LenserLogDeduplicator deduplicator
    ) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel is >= LogLevel.Information and < LogLevel.None
            && !deduplicator.IsSerilogActive
            && !LenserSuppressionScope.IsSuppressed;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            if (
                categoryName.StartsWith(
                    "Microsoft.EntityFrameworkCore",
                    StringComparison.OrdinalIgnoreCase
                )
                && logLevel < LogLevel.Warning
            )
            {
                return;
            }

            var level = logLevel switch
            {
                LogLevel.Trace => LenserLogLevel.Trace,
                LogLevel.Debug => LenserLogLevel.Debug,
                LogLevel.Information => LenserLogLevel.Information,
                LogLevel.Warning => LenserLogLevel.Warning,
                LogLevel.Error => LenserLogLevel.Error,
                LogLevel.Critical => LenserLogLevel.Critical,
                _ => LenserLogLevel.Information,
            };

            var message = formatter(state, exception);
            if (exception is not null)
            {
                message = $"{message}{Environment.NewLine}{exception}";
            }

            var (traceId, spanId) = LenserSerilogSink.ResolveActivityIds();
            queue.EnqueueLog(
                new LenserLogPayload(
                    SourceRole: LenserSourceRole.DotNetApi,
                    Level: level,
                    Category: categoryName,
                    Message: message,
                    TraceId: traceId,
                    SpanId: spanId,
                    Timestamp: DateTimeOffset.UtcNow
                )
            );
        }
    }
}
