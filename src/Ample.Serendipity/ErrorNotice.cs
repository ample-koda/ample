namespace Ample.Serendipity;

/// <summary>
/// Which errors that nothing caught are shown in a message: one at a time, and the same one at most once a minute. A control that fails while it is drawn fails
/// again at every try, also while the message about it is open: each try opened a message of its own (35 on top of each other, 2026-12-23). The log has them all.
/// </summary>
/// <param name="now">The time in milliseconds; null: the clock of the machine.</param>
internal sealed class ErrorNotice(Func<long>? now = null)
{
    /// <summary>How long the same words are not shown again, in milliseconds.</summary>
    internal const long AgainMs = 60_000;

    private readonly Func<long> clock = now ?? (() => Environment.TickCount64);
    private readonly Dictionary<string, long> closed = new(StringComparer.Ordinal);
    private bool open;

    /// <summary>Shows an error, or not. Only on the thread of the windows.</summary>
    /// <param name="words">What it says.</param>
    /// <param name="show">Shows it and returns when it is closed.</param>
    /// <returns>Whether it was shown.</returns>
    public bool Show(string words, Action<string> show)
    {
        if (open || (closed.TryGetValue(words, out long at) && clock() - at < AgainMs)) return false;
        open = true;
        try
        {
            show(words);
        }
        finally
        {
            open = false;
            closed[words] = clock();
        }

        return true;
    }
}
