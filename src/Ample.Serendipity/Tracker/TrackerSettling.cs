namespace Ample.Serendipity.Tracker;

/// <summary>
/// The tracker works an edit out aside, so the text has it a moment after the hand. Before a document closes, that work is waited for: the question to save knows of it and
/// nothing is lost. For every edit: a key, the mouse and a MIDI control go through the same queue.
/// </summary>
internal static class TrackerSettling
{
    /// <summary>Waits until the text of every editor has what was done in it.</summary>
    /// <param name="editors">The editors.</param>
    /// <param name="limit">How long at most.</param>
    /// <param name="clock">The clock.</param>
    /// <returns>False when one of them still works after that time. At once when nothing waits.</returns>
    public static async Task<bool> SettleAsync(IReadOnlyCollection<TrackerController> editors, TimeSpan limit, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(editors);
        if (!editors.Any(e => e.HasWork)) return true;
        try
        {
            await DoneAsync(editors).WaitAsync(limit, clock);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private static async Task DoneAsync(IReadOnlyCollection<TrackerController> editors)
    {
        while (editors.Where(e => e.HasWork).Select(e => e.Idle).ToList() is { Count: > 0 } busy) await Task.WhenAll(busy);
    }
}
