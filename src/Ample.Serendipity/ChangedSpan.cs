namespace Ample.Serendipity;

/// <summary>The one part of a text that differs from another text: what an edit replaces, so the rest of the editor (caret, foldings, marks) stays.</summary>
public static class ChangedSpan
{
    /// <summary>Finds the part of <paramref name="before"/> that <paramref name="after"/> replaces.</summary>
    /// <param name="before">The text now.</param>
    /// <param name="after">The text it becomes.</param>
    /// <returns>Where the part starts, how long it is in <paramref name="before"/>, and the text that goes in its place; a length of 0 and an empty text when both are the same.</returns>
    /// <remarks>The part never starts or ends inside a line break written as CR LF or inside a surrogate pair.</remarks>
    public static (int Start, int Length, string Insert) Of(string before, string after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        int max = Math.Min(before.Length, after.Length);
        int head = 0;
        while (head < max && before[head] == after[head]) head++;
        if (head == before.Length && head == after.Length) return (0, 0, string.Empty);
        while (head > 0 && Splits(before, head)) head--;

        int tail = 0;
        while (tail < max - head && before[before.Length - 1 - tail] == after[after.Length - 1 - tail]) tail++;
        while (tail > 0 && (Splits(before, before.Length - tail) || Splits(after, after.Length - tail))) tail--;

        return (head, before.Length - head - tail, after.Substring(head, after.Length - head - tail));
    }

    // true when a cut at `at` falls between CR and LF or between the two halves of a surrogate pair
    private static bool Splits(string text, int at) =>
        at > 0 && at < text.Length && ((text[at - 1] == '\r' && text[at] == '\n') || (char.IsHighSurrogate(text[at - 1]) && char.IsLowSurrogate(text[at])));
}
