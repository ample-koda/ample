namespace Ample.Serendipity;

/// <summary>Whether a line is in both texts, only in the old one or only in the new one.</summary>
public enum DiffKind
{
    /// <summary>In both.</summary>
    Same,

    /// <summary>Only in the old text (the file as saved).</summary>
    Old,

    /// <summary>Only in the new text (the draft).</summary>
    New,

    /// <summary>No line of this text: a gap beside a line that only the other text has (see <see cref="DiffTable"/>).</summary>
    Gap,
}

/// <summary>One line of a comparison.</summary>
/// <param name="Kind">Where the line is.</param>
/// <param name="Text">The line.</param>
/// <param name="OldNumber">Its 1-based number in the old text, or 0.</param>
/// <param name="NewNumber">Its 1-based number in the new text, or 0.</param>
public sealed record DiffLine(DiffKind Kind, string Text, int OldNumber, int NewNumber);

/// <summary>
/// Compares two texts line by line (the longest run of common lines, after the common start and end are taken off). For two very different big texts the
/// work is bounded: past a limit the middle is shown as all old then all new, which is still right, only less fine.
/// </summary>
public static class LineDiff
{
    /// <summary>The largest middle (old lines times new lines) that is compared line by line.</summary>
    public const long MaxCells = 16_000_000;

    /// <summary>Splits a text into lines (\n, \r\n or \r).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The lines.</returns>
    public static string[] Lines(string text) => (text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');

    /// <summary>Compares two texts.</summary>
    /// <param name="oldText">The old text.</param>
    /// <param name="newText">The new text.</param>
    /// <returns>The lines in order: common lines once, old-only and new-only lines where they belong (old before new at a change).</returns>
    public static List<DiffLine> Compute(string oldText, string newText) => Compute(Lines(oldText), Lines(newText), MaxCells);

    /// <summary>Compares two lists of lines.</summary>
    /// <param name="a">The old lines.</param>
    /// <param name="b">The new lines.</param>
    /// <param name="maxCells">The largest middle (old lines times new lines) that is compared line by line.</param>
    /// <returns>The lines in order.</returns>
    public static List<DiffLine> Compute(string[] a, string[] b, long maxCells)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        int start = 0;
        while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
        int endA = a.Length, endB = b.Length;
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1])
        {
            endA--;
            endB--;
        }

        List<DiffLine> result = [];
        for (int i = 0; i < start; i++) result.Add(new DiffLine(DiffKind.Same, a[i], i + 1, i + 1));
        int n = endA - start, m = endB - start;
        if ((long)n * m <= maxCells) Middle(a, b, start, n, m, result);
        else
        {
            for (int i = 0; i < n; i++) result.Add(new DiffLine(DiffKind.Old, a[start + i], start + i + 1, 0));
            for (int j = 0; j < m; j++) result.Add(new DiffLine(DiffKind.New, b[start + j], 0, start + j + 1));
        }

        for (int i = 0; i < a.Length - endA; i++) result.Add(new DiffLine(DiffKind.Same, a[endA + i], endA + i + 1, endB + i + 1));
        return result;
    }

    // the longest common run of lines in the middle (a table of lengths from the back), then a walk from the front
    private static void Middle(string[] a, string[] b, int start, int n, int m, List<DiffLine> result)
    {
        int[,] len = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
        {
            for (int j = m - 1; j >= 0; j--)
            {
                len[i, j] = a[start + i] == b[start + j] ? len[i + 1, j + 1] + 1 : Math.Max(len[i + 1, j], len[i, j + 1]);
            }
        }

        int x = 0, y = 0;
        while (x < n || y < m)
        {
            if (x < n && y < m && a[start + x] == b[start + y])
            {
                result.Add(new DiffLine(DiffKind.Same, a[start + x], start + x + 1, start + y + 1));
                x++;
                y++;
            }
            else if (y >= m || (x < n && len[x + 1, y] >= len[x, y + 1]))
            {
                result.Add(new DiffLine(DiffKind.Old, a[start + x], start + x + 1, 0));
                x++;
            }
            else
            {
                result.Add(new DiffLine(DiffKind.New, b[start + y], 0, start + y + 1));
                y++;
            }
        }
    }
}
