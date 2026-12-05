using System.Diagnostics;
using System.Text.Json;
using App.Core.Ingestion;
using App.Core.Observability;
using Serilog.Core;
using Serilog.Events;

namespace App.API.Hosting;

public sealed class SelfMonitoringSerilogSink(SelfMonitorTelemetryBuffer buffer) : ILogEventSink
{
    public void Emit(LogEvent logEvent)
    {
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
            && SelfMonitoringMiddleware.ShouldExclude(reqPathVal.ToString().Trim('"'))
        )
        {
            return;
        }

        var level = logEvent.Level switch
        {
            LogEventLevel.Verbose => TelemetryLogLevel.Trace,
            LogEventLevel.Debug => TelemetryLogLevel.Debug,
            LogEventLevel.Information => TelemetryLogLevel.Information,
            LogEventLevel.Warning => TelemetryLogLevel.Warning,
            LogEventLevel.Error => TelemetryLogLevel.Error,
            LogEventLevel.Fatal => TelemetryLogLevel.Critical,
            _ => TelemetryLogLevel.Information,
        };

        string? traceId = null;
        string? spanId = null;
        if (Activity.Current is { TraceId: var tId } && tId != default)
        {
            traceId = tId.ToHexString();
            if (Activity.Current.SpanId != default)
            {
                spanId = Activity.Current.SpanId.ToHexString();
            }
        }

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

        buffer.EnqueueLog(
            new IngestLogEntryItem(
                SourceRole: TelemetrySourceRole.DotNetApi,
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
}
