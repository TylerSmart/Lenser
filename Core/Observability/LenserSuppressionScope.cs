namespace App.Core.Observability;

public static class LenserSuppressionScope
{
    private static readonly AsyncLocal<int> Depth = new();

    public static bool IsSuppressed => Depth.Value > 0;

    public static IDisposable Begin()
    {
        Depth.Value++;
        return new ScopeGuard();
    }

    private sealed class ScopeGuard : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (Depth.Value > 0)
            {
                Depth.Value--;
            }
        }
    }
}
