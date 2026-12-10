namespace Ample.Serendipity;

/// <summary>
/// Gathers what comes from any thread and hands it over in one go (the UI never lags, plan/native-studio-fuse.md): the first item asks
/// <c>post</c> for one flush (on the UI thread, now or after a pause), and every item that comes before that flush runs joins it, so a burst of N
/// events costs one refresh of the window, not N.
/// </summary>
/// <typeparam name="T">The item.</typeparam>
/// <param name="post">Runs the flush later (a dispatcher post, or a timer); called once per burst.</param>
/// <param name="flush">Gets the items of a burst, in the order they came.</param>
internal sealed class Coalescer<T>(Action<Action> post, Action<IReadOnlyList<T>> flush)
{
    private readonly List<T> waiting = [];
    private bool queued;

    /// <summary>Gets how many flushes were asked for (a measurement and a test).</summary>
    public int Posts { get; private set; }

    /// <summary>Adds an item; the first of a burst asks for the flush.</summary>
    /// <param name="item">The item.</param>
    public void Add(T item)
    {
        lock (waiting)
        {
            waiting.Add(item);
            if (queued) return;
            queued = true;
            Posts++;
        }

        post(Flush);
    }

    /// <summary>Forgets what waits (a stop or another song): a flush that is on its way finds nothing.</summary>
    public void Clear()
    {
        lock (waiting) waiting.Clear();
    }

    private void Flush()
    {
        T[] items;
        lock (waiting)
        {
            items = [.. waiting];
            waiting.Clear();
            queued = false;
        }

        if (items.Length > 0) flush(items);
    }
}
