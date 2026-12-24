namespace Ample.Serendipity.MidiLive;

/// <summary>
/// Work off the window's thread whose answer counts only when nothing was asked after it: a slow older answer never replaces a newer one. On the window's thread.
/// </summary>
public sealed class LatestOnly
{
    private long asked;

    /// <summary>Asks, and uses the answer when it is still the last one.</summary>
    /// <typeparam name="T">The answer.</typeparam>
    /// <param name="work">Gives the answer.</param>
    /// <param name="use">Uses it, on the thread that asked.</param>
    /// <returns>Ends when it was used, or dropped.</returns>
    public async Task RunAsync<T>(Func<Task<T>> work, Action<T> use)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(use);
        long mine = ++asked;
        T answer = await work();
        if (mine == asked) use(answer);
    }

    /// <summary>What was asked before does not count any more.</summary>
    public void Drop() => asked++;
}
