namespace App.Core.LiveTail;

public interface ITelemetryStreamBroadcaster
{
    Task PublishBatchAsync(
        IReadOnlyList<LiveTelemetryEventDto> events,
        CancellationToken cancellationToken = default
    );
}

public sealed class NoOpTelemetryStreamBroadcaster : ITelemetryStreamBroadcaster
{
    public static readonly NoOpTelemetryStreamBroadcaster Instance = new();

    public Task PublishBatchAsync(
        IReadOnlyList<LiveTelemetryEventDto> events,
        CancellationToken cancellationToken = default
    ) => Task.CompletedTask;
}
