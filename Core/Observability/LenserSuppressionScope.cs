namespace App.Core.Observability;

public static class LenserSuppressionScope
{
    private static readonly AsyncLocal<int> Depth = new();

    public static Func<IDisposable>? OnBeginExternalScope { get; set; }

    public static bool IsSuppressed => Depth.Value > 0;

    public static IDisposable Begin()
    {
        Depth.Value++;
        IDisposable? external = null;
        try
        {
            external = OnBeginExternalScope?.Invoke();
        }
        catch
        {
            if (Depth.Value > 0)
            {
                Depth.Value--;
            }

            throw;
        }

        return new ScopeGuard(external);
    }

    private sealed class ScopeGuard(IDisposable? external) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                external?.Dispose();
            }
            finally
            {
                if (Depth.Value > 0)
                {
                    Depth.Value--;
                }
            }
        }
    }
}
