using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using TylerSmart.Lenser.Protocol;

namespace TylerSmart.Lenser.AspNetCore;

public sealed class LenserDiagnosticObserver(
    LenserTelemetryQueue queue,
    IOptions<LenserOptions> options
) : IHostedService, IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
{
    private static readonly HttpRequestOptionsKey<long> StartTimestampKey = new(
        "Lenser.HttpOutStartTimestamp"
    );
    private static readonly HttpRequestOptionsKey<DateTimeOffset> StartWallTimeKey = new(
        "Lenser.HttpOutStartWallTime"
    );
    private readonly ConcurrentDictionary<string, PropertyInfo?> _propCache = new(
        StringComparer.Ordinal
    );
    private readonly Lock _subLock = new();
    private readonly List<IDisposable> _subscriptions = [];
    private IDisposable? _allListenersSubscription;
    private bool _stopped;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_subLock)
        {
            _stopped = false;
        }
        _allListenersSubscription = DiagnosticListener.AllListeners.Subscribe(this);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _allListenersSubscription?.Dispose();
        IDisposable[] snapshot;
        lock (_subLock)
        {
            _stopped = true;
            snapshot = [.. _subscriptions];
            _subscriptions.Clear();
        }
        foreach (var sub in snapshot)
        {
            sub.Dispose();
        }
        return Task.CompletedTask;
    }

    public void OnNext(DiagnosticListener listener)
    {
        if (
            listener.Name == "HttpHandlerDiagnosticListener"
            || listener.Name == "Microsoft.EntityFrameworkCore"
        )
        {
            var sub = listener.Subscribe(this);
            lock (_subLock)
            {
                if (_stopped)
                {
                    sub.Dispose();
                }
                else
                {
                    _subscriptions.Add(sub);
                }
            }
        }
    }

    public void OnNext(KeyValuePair<string, object?> evt)
    {
        if (LenserSuppressionScope.IsSuppressed)
        {
            return;
        }

        try
        {
            switch (evt.Key)
            {
                case "System.Net.Http.HttpRequestOut.Start":
                    HandleHttpOutStart(evt.Value);
                    break;
                case "System.Net.Http.HttpRequestOut.Stop":
                    HandleHttpOutStop(evt.Value);
                    break;
                case "Microsoft.EntityFrameworkCore.Database.Command.CommandExecuted":
                    HandleEfCommand(evt.Value, success: true);
                    break;
                case "Microsoft.EntityFrameworkCore.Database.Command.CommandError":
                    HandleEfCommand(evt.Value, success: false);
                    break;
            }
        }
        catch
        {
            // Diagnostic observers must never throw into host execution
        }
    }

    public void OnError(Exception error) { }

    public void OnCompleted() { }

    private void HandleHttpOutStart(object? payload)
    {
        var req = GetPropertyValue<HttpRequestMessage>(payload, "Request");
        if (req is null || IsExcludedHttpRequest(req))
        {
            return;
        }

        req.Options.Set(StartTimestampKey, Stopwatch.GetTimestamp());
        req.Options.Set(StartWallTimeKey, DateTimeOffset.UtcNow);

        var suppressTraceParent =
            (
                req.Options.TryGetValue(
                    HttpLenserTransport.SuppressTraceParentMarker,
                    out var suppress
                ) && suppress
            ) || LenserRedactor.IsCapabilityHost(req.RequestUri?.DnsSafeHost);

        var activity = Activity.Current;
        if (!suppressTraceParent && activity is not null && !req.Headers.Contains("traceparent"))
        {
            var traceId = activity.TraceId != default ? activity.TraceId.ToHexString() : null;
            var spanId = activity.SpanId != default ? activity.SpanId.ToHexString() : null;
            if (traceId is not null && spanId is not null)
            {
                req.Headers.TryAddWithoutValidation(
                    "traceparent",
                    LenserW3cTrace.FormatTraceParent(traceId, spanId)
                );
            }
        }
    }

    private void HandleHttpOutStop(object? payload)
    {
        var req = GetPropertyValue<HttpRequestMessage>(payload, "Request");
        if (req is null || IsExcludedHttpRequest(req) || req.RequestUri is null)
        {
            return;
        }

        var resp = GetPropertyValue<HttpResponseMessage>(payload, "Response");
        var activity = Activity.Current;
        var traceId =
            activity is { TraceId: var tid } && tid != default
                ? tid.ToHexString()
                : LenserW3cTrace.NewTraceId();
        var spanId =
            activity is { SpanId: var sid } && sid != default
                ? sid.ToHexString()
                : LenserW3cTrace.NewSpanId();
        var parentSpanId =
            activity is { ParentSpanId: var pid } && pid != default ? pid.ToHexString() : null;

        var durationMs =
            req.Options.TryGetValue(StartTimestampKey, out var startTs) && startTs > 0
                ? Stopwatch.GetElapsedTime(startTs).TotalMilliseconds
                : activity?.Duration.TotalMilliseconds ?? 0;
        var startedAt = req.Options.TryGetValue(StartWallTimeKey, out var startWallTime)
            ? startWallTime
            : DateTimeOffset.UtcNow.AddMilliseconds(-Math.Max(0, durationMs));
        var statusCode = resp is not null ? (int)resp.StatusCode : (int?)null;
        var success = resp is not null && (int)resp.StatusCode < 400;
        var safePath = LenserRedactor.RedactOutboundPath(req.RequestUri);

        queue.EnqueueSpan(
            new LenserSpanPayload(
                TraceId: traceId,
                SpanId: spanId,
                ParentSpanId: parentSpanId,
                SpanKind: LenserSpanKind.HttpClient,
                Target: req.RequestUri.Authority,
                OperationName: $"{req.Method.Method} {safePath}",
                DurationMs: Math.Round(Math.Max(0, durationMs), 2),
                StatusCode: statusCode,
                Success: success,
                Timestamp: startedAt
            )
        );
    }

    private void HandleEfCommand(object? payload, bool success)
    {
        var cmd = GetPropertyValue<DbCommand>(payload, "Command");
        if (cmd is null)
        {
            return;
        }

        var sanitizedSql = LenserRedactor.SanitizeSqlCommandText(cmd.CommandText);
        if (string.IsNullOrWhiteSpace(sanitizedSql))
        {
            return;
        }

        var duration = GetPropertyValue<TimeSpan>(payload, "Duration");
        var database = string.IsNullOrWhiteSpace(cmd.Connection?.Database)
            ? "Database"
            : cmd.Connection.Database;

        var activity = Activity.Current;
        var traceId = activity is { TraceId: var tid } && tid != default ? tid.ToHexString() : null;
        if (traceId is null)
        {
            return;
        }

        var parentSpanId =
            activity is { SpanId: var sid } && sid != default ? sid.ToHexString() : null;

        var firstLine = sanitizedSql.Split('\n', '\r')[0];
        var opName = firstLine.Length <= 120 ? firstLine : firstLine[..120];
        var metadata = JsonSerializer.Serialize(new { command = sanitizedSql });
        var startedAt = DateTimeOffset.UtcNow.AddMilliseconds(
            -Math.Max(0, duration.TotalMilliseconds)
        );

        queue.EnqueueSpan(
            new LenserSpanPayload(
                TraceId: traceId,
                SpanId: LenserW3cTrace.NewSpanId(),
                ParentSpanId: parentSpanId,
                SpanKind: LenserSpanKind.EfCoreSql,
                Target: database,
                OperationName: opName,
                DurationMs: Math.Round(Math.Max(0, duration.TotalMilliseconds), 2),
                StatusCode: null,
                Success: success,
                MetadataJson: metadata,
                Timestamp: startedAt
            )
        );
    }

    private bool IsExcludedHttpRequest(HttpRequestMessage req)
    {
        if (
            req.Options.TryGetValue(HttpLenserTransport.LenserInternalMarker, out var isInternal)
            && isInternal
        )
        {
            return true;
        }

        var path = req.RequestUri?.AbsolutePath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (
            !string.IsNullOrWhiteSpace(options.Value.Endpoint)
            && req.RequestUri is not null
            && req.RequestUri.AbsoluteUri.StartsWith(
                options.Value.Endpoint.TrimEnd('/'),
                StringComparison.OrdinalIgnoreCase
            )
            && path.Contains("/ingest", StringComparison.OrdinalIgnoreCase)
        )
        {
            return true;
        }

        return LenserMiddleware.IsExcludedPrefix(path, options.Value.ExcludedPathPrefixes);
    }

    private T? GetPropertyValue<T>(object? target, string propertyName)
    {
        if (target is null)
        {
            return default;
        }

        var key = $"{target.GetType().FullName}:{propertyName}";
        var prop = _propCache.GetOrAdd(
            key,
            _ =>
                target
                    .GetType()
                    .GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance)
        );
        if (prop is null)
        {
            return default;
        }

        var val = prop.GetValue(target);
        return val is T typed ? typed : default;
    }
}
