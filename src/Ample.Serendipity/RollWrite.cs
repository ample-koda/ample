namespace Ample.Serendipity;

/// <summary>What the piano roll does with the text after a gesture: write it, take it back (a read-only roll) or nothing (the text did not change).</summary>
public static class RollWrite
{
    /// <summary>The outcomes.</summary>
    public enum Outcome
    {
        /// <summary>Write the new text.</summary>
        Write,

        /// <summary>Take the change back: the roll is read-only.</summary>
        Refuse,

        /// <summary>Nothing changed (a click that only selected).</summary>
        Nothing,
    }

    /// <summary>Decides what happens after a gesture.</summary>
    /// <param name="readOnly">Whether the roll is read-only.</param>
    /// <param name="before">The text before the gesture, or null.</param>
    /// <param name="after">The text after it.</param>
    /// <returns>The outcome.</returns>
    public static Outcome Decide(bool readOnly, string? before, string after) =>
        before is not null && string.Equals(before, after, StringComparison.Ordinal) ? (readOnly ? Outcome.Nothing : Outcome.Write) : readOnly ? Outcome.Refuse : Outcome.Write;
}
