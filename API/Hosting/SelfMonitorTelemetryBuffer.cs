using System.Threading.Channels;
using App.Core.Ingestion;

namespace App.API.Hosting;

public sealed class SelfMonitorTelemetryBuffer
{
    private readonly Channel<IngestInboundRequestItem> _requests =
        Channel.CreateBounded<IngestInboundRequestItem>(
            new BoundedChannelOptions(2000)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = false,
                SingleWriter = false,
            }
        );

    private readonly Channel<IngestLogEntryItem> _logs = Channel.CreateBounded<IngestLogEntryItem>(
        new BoundedChannelOptions(2000)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = false,
            SingleWriter = false,
        }
    );

    public void EnqueueRequest(IngestInboundRequestItem item) => _requests.Writer.TryWrite(item);

    public void EnqueueLog(IngestLogEntryItem item) => _logs.Writer.TryWrite(item);

    public (
        IReadOnlyList<IngestInboundRequestItem> Requests,
        IReadOnlyList<IngestLogEntryItem> Logs
    ) DrainBatch(int maxItemsPerKind = 100)
    {
        var reqs = new List<IngestInboundRequestItem>();
        while (reqs.Count < maxItemsPerKind && _requests.Reader.TryRead(out var req))
        {
            reqs.Add(req);
        }

        var logs = new List<IngestLogEntryItem>();
        while (logs.Count < maxItemsPerKind && _logs.Reader.TryRead(out var log))
        {
            logs.Add(log);
        }

        return (reqs, logs);
    }

    public bool HasPending => _requests.Reader.Count > 0 || _logs.Reader.Count > 0;
}
