namespace Ample.Serendipity;

/// <summary>
/// The one write that a knob still owes when a take ends while it moves: the mouse that is let go a moment later. That movement belongs to the take, so its write is dropped. Nothing else is: the
/// first new movement of the knob takes the note away, and a write with another value is somebody's own. The web has the same in <c>web/lib/late-writes.mjs</c>. Pure.
/// </summary>
public sealed class LateWrites
{
    private readonly Dictionary<string, string> owed = new(StringComparer.Ordinal);

    /// <summary>A take ended.</summary>
    /// <param name="moving">The knobs that still moved, with the last value each showed.</param>
    public void Ended(IEnumerable<KeyValuePair<string, string>> moving)
    {
        ArgumentNullException.ThrowIfNull(moving);
        owed.Clear();
        foreach ((string knob, string value) in moving) owed[knob] = value;
    }

    /// <summary>A knob moves again: what it writes from now on is written.</summary>
    /// <param name="knob">The knob.</param>
    public void Moved(string knob) => owed.Remove(knob);

    /// <summary>Whether a write is the one that was owed; it is asked once.</summary>
    /// <param name="knob">The knob.</param>
    /// <param name="value">What it would write.</param>
    /// <returns>True when it is dropped.</returns>
    public bool Drops(string knob, string value) => owed.Remove(knob, out string? last) && last == value;

    /// <summary>Forgets everything.</summary>
    public void Clear() => owed.Clear();
}
