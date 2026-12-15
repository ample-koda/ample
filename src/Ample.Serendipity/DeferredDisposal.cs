namespace Ample.Serendipity;

/// <summary>Defers resource disposal until every in-flight operation has released its lease.</summary>
internal sealed class DeferredDisposal(IDisposable resource) : IDisposable
{
    private readonly object gate = new();
    private int leases;
    private bool closing;

    /// <summary>Reserves the resource before a possibly asynchronous wait.</summary>
    public IDisposable Acquire()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closing, this);
            leases++;
            return new Lease(this);
        }
    }

    /// <summary>Stops new reservations and releases the resource after the final lease.</summary>
    public void Dispose()
    {
        lock (gate)
        {
            if (closing) return;
            closing = true;
            if (leases == 0) resource.Dispose();
        }
    }

    private void Release()
    {
        lock (gate)
        {
            leases--;
            if (closing && leases == 0) resource.Dispose();
        }
    }

    private sealed class Lease(DeferredDisposal owner) : IDisposable
    {
        private DeferredDisposal? current = owner;
        public void Dispose() => Interlocked.Exchange(ref current, null)?.Release();
    }
}
