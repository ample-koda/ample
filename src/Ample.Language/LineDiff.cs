namespace Ample.Language;

/// <summary>
/// A line diff with a bounded memory (the linear-space form of the algorithm of Myers: the middle snake of the shortest edit script, then both halves): the lines that
/// stay are the longest common subsequence, however long the text is, so a line a migration adds is one added line and never a change of every line after it. The cost is
/// proportional to the length times the number of changed lines, so a song with a few edits is cheap, also with ten thousand lines.
/// </summary>
internal static class LineDiff
{
    /// <summary>The pairs (index in <paramref name="a"/>, index in <paramref name="b"/>) of the lines that stay, in order.</summary>
    /// <param name="a">The old lines.</param>
    /// <param name="b">The new lines.</param>
    public static List<(int Old, int New)> Common(string[] a, string[] b)
    {
        List<(int, int)> pairs = [];
        Walk(a, 0, a.Length, b, 0, b.Length, pairs);
        return pairs;
    }

    private static bool Same(string[] a, int i, string[] b, int j) => string.Equals(a[i], b[j], StringComparison.Ordinal);

    private static void Walk(string[] a, int a0, int a1, string[] b, int b0, int b1, List<(int, int)> pairs)
    {
        // the same lines at the start and at the end stay
        int start = 0;
        while (a0 + start < a1 && b0 + start < b1 && Same(a, a0 + start, b, b0 + start)) start++;
        for (int i = 0; i < start; i++) pairs.Add((a0 + i, b0 + i));
        a0 += start;
        b0 += start;
        int end = 0;
        while (a1 - end > a0 && b1 - end > b0 && Same(a, a1 - end - 1, b, b1 - end - 1)) end++;
        a1 -= end;
        b1 -= end;
        if (a0 < a1 && b0 < b1)
        {
            (int x, int y, int u, int v) = MiddleSnake(a, a0, a1, b, b0, b1);
            Walk(a, a0, a0 + x, b, b0, b0 + y, pairs);
            for (int i = 0; i < u - x; i++) pairs.Add((a0 + x + i, b0 + y + i));
            Walk(a, a0 + u, a1, b, b0 + v, b1, pairs);
        }

        for (int i = 0; i < end; i++) pairs.Add((a1 + i, b1 + i));
    }

    // the snake in the middle of the shortest edit script, as (x, y) to (u, v) in the coordinates of the two ranges; both ranges are not empty and differ at both ends
    private static (int X, int Y, int U, int V) MiddleSnake(string[] a, int a0, int a1, string[] b, int b0, int b1)
    {
        int n = a1 - a0, m = b1 - b0, delta = n - m, max = ((n + m) / 2) + 1, offset = max + 1;
        bool odd = (delta & 1) != 0;
        int[] forward = new int[(2 * max) + 3], backward = new int[(2 * max) + 3];
        for (int d = 0; d <= max; d++)
        {
            for (int k = -d; k <= d; k += 2)
            {
                int x = k == -d || (k != d && forward[offset + k - 1] < forward[offset + k + 1]) ? forward[offset + k + 1] : forward[offset + k - 1] + 1, y = x - k, startX = x, startY = y;
                while (x < n && y < m && Same(a, a0 + x, b, b0 + y))
                {
                    x++;
                    y++;
                }

                forward[offset + k] = x;
                if (odd && k >= delta - (d - 1) && k <= delta + (d - 1) && forward[offset + k] + backward[offset + delta - k] >= n) return (startX, startY, x, y);
            }

            for (int k = -d; k <= d; k += 2)
            {
                int x = k == -d || (k != d && backward[offset + k - 1] < backward[offset + k + 1]) ? backward[offset + k + 1] : backward[offset + k - 1] + 1, y = x - k, startX = x, startY = y;
                while (x < n && y < m && Same(a, a0 + n - 1 - x, b, b0 + m - 1 - y))
                {
                    x++;
                    y++;
                }

                backward[offset + k] = x;
                if (!odd && k >= delta - d && k <= delta + d && backward[offset + k] + forward[offset + delta - k] >= n) return (n - x, m - y, n - startX, m - startY);
            }
        }

        throw new InvalidOperationException("The line diff found no middle snake.");
    }
}
