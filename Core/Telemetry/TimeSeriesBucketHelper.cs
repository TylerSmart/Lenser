namespace App.Core.Telemetry;

public static class TimeSeriesBucketHelper
{
    public static readonly int[] SupportedBucketMinutes = [1, 5, 15, 60, 360, 1440];
    public const int MaxBuckets = 2160;

    public static int GetAutoBucketMinutes(int windowMinutes) =>
        windowMinutes switch
        {
            <= 60 => 1,
            <= 360 => 5,
            <= 10080 => 60,
            <= 43200 => 360,
            _ => 1440,
        };

    public static int ResolveBucketMinutes(int clampedWindowMinutes, int? requestedBucketMinutes)
    {
        var window = Math.Max(5, clampedWindowMinutes);
        if (requestedBucketMinutes is null or <= 0)
        {
            return GetAutoBucketMinutes(window);
        }

        var clampedReq = Math.Clamp(requestedBucketMinutes.Value, 1, 1440);
        var idx = Array.FindIndex(SupportedBucketMinutes, b => b >= clampedReq);
        if (idx < 0)
        {
            idx = SupportedBucketMinutes.Length - 1;
        }

        while (
            idx < SupportedBucketMinutes.Length - 1
            && window / SupportedBucketMinutes[idx] > MaxBuckets
        )
        {
            idx++;
        }

        while (idx > 0 && SupportedBucketMinutes[idx] >= window)
        {
            idx--;
        }

        return SupportedBucketMinutes[idx];
    }

    public static DateTimeOffset FloorToBucketMinutes(DateTimeOffset timestamp, int bucketMinutes)
    {
        var utc = timestamp.ToUniversalTime();
        var stepTicks = TimeSpan.FromMinutes(Math.Max(1, bucketMinutes)).Ticks;
        var flooredTicks = utc.Ticks - (utc.Ticks % stepTicks);
        return new DateTimeOffset(flooredTicks, TimeSpan.Zero);
    }
}
