using System.Threading.Channels;
using Microsoft.Extensions.Options;
using TylerSmart.Lenser.Protocol;

namespace TylerSmart.Lenser.AspNetCore;

public sealed class LenserTelemetryQueue
{
    private readonly Channel<LenserRequestPayload> _requests;
    private readonly Channel<LenserSpanPayload> _spans;
    private readonly Channel<LenserLogPayload> _logs;
    private readonly Channel<LenserExceptionPayload> _exceptions;
    private readonly Channel<LenserWebVitalsPayload> _webVitals;
    private readonly Channel<LenserMetricSamplePayload> _metrics;

    public LenserTelemetryQueue(IOptions<LenserOptions> options)
    {
        var capacity = Math.Max(64, options.Value.QueueCapacity);
        _requests = CreateChannel<LenserRequestPayload>(capacity);
        _spans = CreateChannel<LenserSpanPayload>(capacity);
        _logs = CreateChannel<LenserLogPayload>(capacity);
        _exceptions = CreateChannel<LenserExceptionPayload>(capacity);
        _webVitals = CreateChannel<LenserWebVitalsPayload>(capacity);
        _metrics = CreateChannel<LenserMetricSamplePayload>(capacity);
    }

    public bool HasPending =>
        _requests.Reader.Count > 0
        || _spans.Reader.Count > 0
        || _logs.Reader.Count > 0
        || _exceptions.Reader.Count > 0
        || _webVitals.Reader.Count > 0
        || _metrics.Reader.Count > 0;

    public void EnqueueRequest(LenserRequestPayload item) => _requests.Writer.TryWrite(item);

    public void EnqueueSpan(LenserSpanPayload item) => _spans.Writer.TryWrite(item);

    public void EnqueueLog(LenserLogPayload item) => _logs.Writer.TryWrite(item);

    public void EnqueueException(LenserExceptionPayload item) => _exceptions.Writer.TryWrite(item);

    public void EnqueueWebVitals(LenserWebVitalsPayload item) => _webVitals.Writer.TryWrite(item);

    public void EnqueueMetric(LenserMetricSamplePayload item) => _metrics.Writer.TryWrite(item);

    public LenserBatchPayload? DrainBatch(
        int maxPerKind,
        string? defaultAppVersion,
        LenserHostPayload host
    )
    {
        var reqs = Drain(_requests.Reader, maxPerKind);
        var spans = Drain(_spans.Reader, maxPerKind);
        var logs = Drain(_logs.Reader, maxPerKind);
        var exceptions = Drain(_exceptions.Reader, maxPerKind);
        var vitals = Drain(_webVitals.Reader, maxPerKind);
        var metrics = Drain(_metrics.Reader, maxPerKind);

        if (
            reqs.Count == 0
            && spans.Count == 0
            && logs.Count == 0
            && exceptions.Count == 0
            && vitals.Count == 0
            && metrics.Count == 0
        )
        {
            return null;
        }

        return new LenserBatchPayload(
            AppVersion: defaultAppVersion,
            Host: host,
            Requests: reqs.Count > 0 ? reqs : null,
            Spans: spans.Count > 0 ? spans : null,
            Logs: logs.Count > 0 ? logs : null,
            Exceptions: exceptions.Count > 0 ? exceptions : null,
            WebVitals: vitals.Count > 0 ? vitals : null,
            Metrics: metrics.Count > 0 ? metrics : null
        );
    }

    private static Channel<T> CreateChannel<T>(int capacity) =>
        Channel.CreateBounded<T>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = false,
                SingleWriter = false,
            }
        );

    private static List<T> Drain<T>(ChannelReader<T> reader, int maxItems)
    {
        var list = new List<T>();
        while (list.Count < maxItems && reader.TryRead(out var item))
        {
            list.Add(item);
        }
        return list;
    }
}
