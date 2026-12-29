using System.Globalization;

namespace Ample.Serendipity;

/// <summary>A piece of a line that differs from the line it is compared with; a length of zero is the place where the other line has something more.</summary>
/// <param name="Start">The first character, from 0.</param>
/// <param name="Length">How many characters.</param>
public readonly record struct DiffSpan(int Start, int Length);

/// <summary>What differs between two texts, counted once for each line: a line that changed is one changed line, not one added and one removed.</summary>
/// <param name="Changed">The lines that both texts have, with another content.</param>
/// <param name="Added">The lines that only the new text has.</param>
/// <param name="Removed">The lines that only the old text has.</param>
public readonly record struct DiffCount(int Changed, int Added, int Removed)
{
    /// <summary>Gets whether a line differs.</summary>
    public bool Any => Changed + Added + Removed > 0;

    /// <summary>Gets the count as a text: "1 line changed, 2 added", or "No lines differ".</summary>
    public string Text => !Any
        ? "No lines differ"
        : string.Join(", ", Parts().Select((p, i) => Invariant(p.Count) + (i > 0 ? " " : p.Count == 1 ? " line " : " lines ") + p.What));

    /// <summary>Counts a comparison: in every run of lines that differ, an old and a new line together are one changed line.</summary>
    /// <param name="lines">The comparison.</param>
    /// <returns>The count.</returns>
    public static DiffCount Of(IReadOnlyList<DiffLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        int changed = 0, added = 0, removed = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            int before = 0, after = 0;
            for (; i < lines.Count && lines[i].Kind != DiffKind.Same; i++)
            {
                if (lines[i].Kind == DiffKind.Old) before++;
                else after++;
            }

            int both = Math.Min(before, after);
            changed += both;
            added += after - both;
            removed += before - both;
        }

        return new DiffCount(changed, added, removed);
    }

    private static string Invariant(int count) => count.ToString(CultureInfo.InvariantCulture);

    private IEnumerable<(int Count, string What)> Parts()
    {
        if (Changed > 0) yield return (Changed, "changed");
        if (Added > 0) yield return (Added, "added");
        if (Removed > 0) yield return (Removed, "removed");
    }
}

/// <summary>One line as a side of a comparison draws it.</summary>
/// <param name="Kind">Whether it is in both texts, in one of them, or a gap that keeps the other side level.</param>
/// <param name="Text">The line (empty for a gap).</param>
/// <param name="Number">Its number in its own text, from 1; 0 for a gap.</param>
/// <param name="Spans">The pieces that differ from the line it is compared with; empty when the whole line is only here.</param>
public sealed record DiffSideLine(DiffKind Kind, string Text, int Number, IReadOnlyList<DiffSpan> Spans);

/// <summary>Lines that differ and lie together.</summary>
/// <param name="First">The first line of the side, from 1.</param>
/// <param name="Last">The last line.</param>
/// <param name="Column">The character in the first line where the first difference is, from 0.</param>
public readonly record struct DiffBlock(int First, int Last, int Column);

/// <summary>One text as a comparison draws it.</summary>
public sealed class DiffSide
{
    /// <summary>Initializes a new instance of the <see cref="DiffSide"/> class.</summary>
    /// <param name="lines">Its lines, gaps included.</param>
    /// <param name="blocks">The places where something differs, from top to bottom.</param>
    public DiffSide(IReadOnlyList<DiffSideLine> lines, IReadOnlyList<DiffBlock> blocks)
    {
        Lines = lines ?? throw new ArgumentNullException(nameof(lines));
        Blocks = blocks ?? throw new ArgumentNullException(nameof(blocks));
        Text = string.Join('\n', lines.Select(l => l.Text));
    }

    /// <summary>Gets the lines, gaps included.</summary>
    public IReadOnlyList<DiffSideLine> Lines { get; }

    /// <summary>Gets the places where something differs, from top to bottom.</summary>
    public IReadOnlyList<DiffBlock> Blocks { get; }

    /// <summary>Gets the lines as one text.</summary>
    public string Text { get; }
}

/// <summary>
/// Two texts laid out for a view: next to each other with gaps, so that a line stands beside the line it is compared with, and below each other. Only lines count: a text
/// with other line ends, or without one after its last line, has the same lines. It has no WPF, so it is worked out away from the thread of the window.
/// </summary>
public sealed class DiffTable
{
    private const int MaxPairs = 10_000;           // old lines times new lines of one block that look for the best partner; above it they go in their order
    private const int MaxTokens = 250_000;         // tokens times tokens of one line
    private const long MaxAllTokens = 20_000_000;  // and of all lines together
    private static readonly DiffSideLine Gap = new(DiffKind.Gap, string.Empty, 0, []);
    private long tokensLeft = MaxAllTokens;

    private DiffTable(string before, string after)
    {
        List<DiffLine> lines = LineDiff.Compute(LinesOf(before), LinesOf(after), LineDiff.MaxCells);
        Count = DiffCount.Of(lines);
        OnlyLineEnds = !Count.Any && before != after;
        List<DiffSideLine> old = [], @new = [], unified = [];
        List<DiffBlock> beside = [], below = [];
        for (int i = 0; i < lines.Count;)
        {
            if (lines[i].Kind == DiffKind.Same)
            {
                old.Add(new(DiffKind.Same, lines[i].Text, lines[i].OldNumber, []));
                @new.Add(new(DiffKind.Same, lines[i].Text, lines[i].NewNumber, []));
                unified.Add(@new[^1]);
                i++;
                continue;
            }

            List<DiffLine> gone = [], come = [];
            for (; i < lines.Count && lines[i].Kind != DiffKind.Same; i++) (lines[i].Kind == DiffKind.Old ? gone : come).Add(lines[i]);
            int row = old.Count, first = unified.Count;
            int column = Lay(gone, come, old, @new);
            beside.Add(new DiffBlock(row + 1, old.Count, column));
            unified.AddRange(old.GetRange(row, old.Count - row).Where(l => l.Kind != DiffKind.Gap));
            unified.AddRange(@new.GetRange(row, @new.Count - row).Where(l => l.Kind != DiffKind.Gap));
            below.Add(new DiffBlock(first + 1, unified.Count, column));
        }

        Old = new DiffSide(old, beside);
        New = new DiffSide(@new, beside);
        Unified = new DiffSide(unified, below);
    }

    /// <summary>Gets how many lines differ.</summary>
    public DiffCount Count { get; }

    /// <summary>Gets whether the texts differ only in how their lines end.</summary>
    public bool OnlyLineEnds { get; }

    /// <summary>Gets the old text, with a gap where only the new one has a line.</summary>
    public DiffSide Old { get; }

    /// <summary>Gets the new text, with a gap where only the old one has a line; it has as many lines as <see cref="Old"/>.</summary>
    public DiffSide New { get; }

    /// <summary>Gets both texts below each other: at a difference the old lines, then the new ones.</summary>
    public DiffSide Unified { get; }

    /// <summary>Compares two texts.</summary>
    /// <param name="before">The old text.</param>
    /// <param name="after">The new text.</param>
    /// <returns>The comparison.</returns>
    public static DiffTable Of(string before, string after) => new(before ?? string.Empty, after ?? string.Empty);

    /// <summary>Counts what differs between two texts, without laying them out.</summary>
    /// <param name="before">The old text.</param>
    /// <param name="after">The new text.</param>
    /// <returns>The same count as <see cref="Count"/> of the whole comparison.</returns>
    public static DiffCount CountOf(string before, string after) =>
        DiffCount.Of(LineDiff.Compute(LinesOf(before ?? string.Empty), LinesOf(after ?? string.Empty), LineDiff.MaxCells));

    /// <summary>Finds the pieces that differ between two lines.</summary>
    /// <param name="before">The old line.</param>
    /// <param name="after">The new line.</param>
    /// <returns>The pieces of each, in pairs.</returns>
    internal static (IReadOnlyList<DiffSpan> Old, IReadOnlyList<DiffSpan> New) SpansOf(string before, string after) =>
        new DiffTable(string.Empty, string.Empty).Spans(before, after);

    // an empty text has no lines, and a line end closes its line: it does not begin another one
    private static string[] LinesOf(string text)
    {
        if (text.Length == 0) return [];
        string[] lines = LineDiff.Lines(text);
        return lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    // puts the lines of one block beside each other; gives the column of the first difference in its first row
    private int Lay(List<DiffLine> before, List<DiffLine> after, List<DiffSideLine> old, List<DiffSideLine> @new)
    {
        int row = old.Count, i = 0, j = 0;
        void Alone(int untilOld, int untilNew)
        {
            for (; i < untilOld; i++)
            {
                old.Add(new(DiffKind.Old, before[i].Text, before[i].OldNumber, []));
                @new.Add(Gap);
            }

            for (; j < untilNew; j++)
            {
                old.Add(Gap);
                @new.Add(new(DiffKind.New, after[j].Text, after[j].NewNumber, []));
            }
        }

        foreach ((int a, int b) in Pairs(before, after))
        {
            Alone(a, b);
            (IReadOnlyList<DiffSpan> left, IReadOnlyList<DiffSpan> right) = Spans(before[a].Text, after[b].Text);
            old.Add(new(DiffKind.Old, before[a].Text, before[a].OldNumber, left));
            @new.Add(new(DiffKind.New, after[b].Text, after[b].NewNumber, right));
            (i, j) = (a + 1, b + 1);
        }

        Alone(before.Count, after.Count);
        return old[row].Spans.Concat(@new[row].Spans).Select(s => s.Start).DefaultIfEmpty(0).Min();
    }

    // every line of the shorter side gets a partner, in order, and the partners are as alike as they can be: a line that was put before a changed one does not take its place
    private static IEnumerable<(int Old, int New)> Pairs(List<DiffLine> before, List<DiffLine> after)
    {
        bool turned = before.Count > after.Count;
        (List<DiffLine> few, List<DiffLine> many) = turned ? (after, before) : (before, after);
        int n = few.Count, m = many.Count, spare = m - n;
        if (spare == 0 || (long)n * m > MaxPairs)
        {
            for (int i = 0; i < n; i++) yield return (i, i);
            yield break;
        }

        double[,] best = new double[n + 1, m + 1], paired = new double[n, m];
        for (int i = n - 1; i >= 0; i--)
        {
            for (int j = i + spare; j >= i; j--)
            {
                paired[i, j] = Alike(few[i].Text, many[j].Text) + best[i + 1, j + 1];
                best[i, j] = j < i + spare ? Math.Max(paired[i, j], best[i, j + 1]) : paired[i, j];
            }
        }

        for (int i = 0, j = 0; i < n; i++, j++)
        {
            while (j < i + spare && paired[i, j] < best[i, j + 1]) j++;
            yield return turned ? (j, i) : (i, j);
        }
    }

    private static double Alike(string a, string b)
    {
        a = a.Trim();
        b = b.Trim();
        int longest = Math.Max(a.Length, b.Length);
        if (longest == 0) return 1;
        (int start, int end) = Ends(a, b);
        return (double)(start + end) / longest;
    }

    // how many characters two lines share at their start and at their end; a character of two parts is never cut
    private static (int Start, int End) Ends(string a, string b)
    {
        int most = Math.Min(a.Length, b.Length), start = 0, end = 0;
        while (start < most && a[start] == b[start]) start++;
        if (start > 0 && char.IsHighSurrogate(a[start - 1])) start--;
        while (end < most - start && a[^(end + 1)] == b[^(end + 1)]) end++;
        if (end > 0 && char.IsLowSurrogate(a[^end])) end--;
        return (start, end);
    }

    private (IReadOnlyList<DiffSpan> Old, IReadOnlyList<DiffSpan> New) Spans(string a, string b)
    {
        (int start, int end) = Ends(a, b);
        int inA = a.Length - start - end, inB = b.Length - start - end;
        List<DiffSpan> old = [], @new = [];
        if (inA == 0 || inB == 0) return ([new(start, inA)], [new(start, inB)]);
        if (inA == inB && InPlace(a, b, start, inA) is { } places) return (places, places);
        List<DiffSpan> left = Tokens(a, start, inA), right = Tokens(b, start, inB);
        long cells = (long)left.Count * right.Count;
        if (cells > MaxTokens || cells > tokensLeft) return ([new(start, inA)], [new(start, inB)]);
        tokensLeft -= cells;
        int kept = start + end + Common(a, b, left, right, (start, start), (a.Length - end, b.Length - end), old, @new);
        bool another = kept * 4 < Math.Max(a.Length, b.Length);   // hardly anything is shared: another line
        return another ? ([new(0, a.Length)], [new(0, b.Length)]) : (old, @new);
    }

    // two lines of one length (the steps of a pattern): the characters that differ at their own places, or null when that is most of them
    private static List<DiffSpan>? InPlace(string a, string b, int start, int length)
    {
        int differ = 0;
        for (int i = start; i < start + length; i++) differ += a[i] == b[i] ? 0 : 1;
        if (length > 16 && differ * 2 > length) return null;
        List<DiffSpan> places = [];
        for (int i = start; i < start + length; i++)
        {
            int from = i;
            while (i < start + length && a[i] != b[i]) i++;
            if (i == from) continue;
            if (from > 0 && (char.IsLowSurrogate(a[from]) || char.IsLowSurrogate(b[from]))) from--;
            if (i < a.Length && (char.IsHighSurrogate(a[i - 1]) || char.IsHighSurrogate(b[i - 1]))) i++;
            places.Add(new(from, i - from));
        }

        return places;
    }

    // the longest common run of tokens; between two kept tokens lies one piece of each line. Gives the number of characters that are kept
    private static int Common(
        string a, string b, List<DiffSpan> left, List<DiffSpan> right, (int A, int B) from, (int A, int B) to, List<DiffSpan> old, List<DiffSpan> @new)
    {
        bool Same(int i, int j) => a.AsSpan(left[i].Start, left[i].Length).SequenceEqual(b.AsSpan(right[j].Start, right[j].Length));
        int[,] length = new int[left.Count + 1, right.Count + 1];
        for (int i = left.Count - 1; i >= 0; i--)
        {
            for (int j = right.Count - 1; j >= 0; j--) length[i, j] = Same(i, j) ? length[i + 1, j + 1] + 1 : Math.Max(length[i + 1, j], length[i, j + 1]);
        }

        int kept = 0;
        void Piece(int endA, int endB)
        {
            if (endA == from.A && endB == from.B) return;
            old.Add(new(from.A, endA - from.A));
            @new.Add(new(from.B, endB - from.B));
        }

        for (int x = 0, y = 0; x < left.Count && y < right.Count;)
        {
            if (Same(x, y))
            {
                Piece(left[x].Start, right[y].Start);
                from = (left[x].Start + left[x].Length, right[y].Start + right[y].Length);
                kept += left[x].Length;
                x++;
                y++;
            }
            else if (length[x + 1, y] >= length[x, y + 1])
            {
                x++;
            }
            else
            {
                y++;
            }
        }

        Piece(to.A, to.B);
        return kept;
    }

    // a word or a number is one token, a run of spaces too, and every other character is one of its own
    private static List<DiffSpan> Tokens(string text, int start, int length)
    {
        List<DiffSpan> tokens = [];
        for (int i = start; i < start + length;)
        {
            int from = i++;
            int kind = KindOf(text[from]);
            while (kind != 0 && i < start + length && KindOf(text[i]) == kind) i++;
            tokens.Add(new(from, i - from));
        }

        return tokens;
    }

    private static int KindOf(char c) => char.IsLetterOrDigit(c) || c == '_' || char.IsSurrogate(c) ? 1 : char.IsWhiteSpace(c) ? 2 : 0;
}
