using System.Threading.Channels;

namespace App.Core.Retention;

public interface IRetentionPurgeSignal
{
    void RequestImmediateContinuation();

    ValueTask WaitForTriggerOrDelayAsync(TimeSpan delay, CancellationToken cancellationToken);
}

public sealed class RetentionPurgeSignal : IRetentionPurgeSignal
{
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest }
    );

    public void RequestImmediateContinuation()
    {
        _channel.Writer.TryWrite(true);
    }

    public async ValueTask WaitForTriggerOrDelayAsync(
        TimeSpan delay,
        CancellationToken cancellationToken
    )
    {
        if (_channel.Reader.TryRead(out _))
        {
            return;
        }

        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        delayCts.CancelAfter(delay);

        try
        {
            if (await _channel.Reader.WaitToReadAsync(delayCts.Token))
            {
                while (_channel.Reader.TryRead(out _)) { }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Normal delay timeout elapsed without a continuation trigger
        }
    }
}
