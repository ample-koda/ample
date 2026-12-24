namespace Ample.Tracker.Formats;

/// <summary>Makes the order list and the patterns of a song into ones that a format holds: marks and places that it does not have are
/// taken out, patterns of another length are cut and filled up, and every jump keeps going to the same place.</summary>
internal sealed class OrderFit
{
    private readonly FlavourRules rules;
    private readonly ModuleDraft d;
    private readonly LossList losses;
    private readonly string name;
    private readonly bool skipsMissing;

    /// <summary>A fit for one song in a draft.</summary>
    /// <param name="rules">What the flavour holds.</param>
    /// <param name="d">The draft: its orders, patterns and restart place are changed.</param>
    /// <param name="skipsMissing">Whether the source skips an order whose pattern is not there; the others play 64 empty rows.</param>
    /// <param name="losses">What is lost.</param>
    internal OrderFit(FlavourRules rules, ModuleDraft d, bool skipsMissing, LossList losses)
    {
        this.rules = rules;
        this.d = d;
        this.skipsMissing = skipsMissing;
        this.losses = losses;
        name = FormatRules.Of(rules.Format).Name;
    }

    private bool HasMarks => rules.Format is TrackerFormat.S3m or TrackerFormat.It;

    private static bool IsPattern(ushort order) => order < TrackerSequence.Skip;

    internal void Run()
    {
        Missing();
        if (!HasMarks) Marks();
        while (d.Orders.Count > 0 && d.Orders[d.Orders.Count - 1] == TrackerSequence.End) d.Orders.RemoveAt(d.Orders.Count - 1);
        if (rules.Format is TrackerFormat.Mod or TrackerFormat.Xm)
        {
            if (d.Orders.Count == 0) d.Orders.Add(0);
            if (d.Patterns.Count == 0) d.Patterns.Add(Blank(64));
        }

        Rows();
        if (d.Restart >= d.Orders.Count) d.Restart = 0;
    }

    /// <summary>An empty pattern.</summary>
    private TrackerPattern Blank(int rows) => new(rows, Width, [.. new TrackerCell[rows * Width]]);

    private int Width => d.Patterns.Count > 0 ? d.Patterns[0].Channels : Math.Max(1, d.Channels.Count);

    // ---- Orders ----

    // An order of a pattern that is not there means another thing in the two families.
    private void Missing()
    {
        bool skips = rules.Format is TrackerFormat.Mod or TrackerFormat.S3m;
        int blank = -1, count = d.Patterns.Count;
        for (int i = 0; i < d.Orders.Count; i++)
        {
            if (!IsPattern(d.Orders[i]) || d.Orders[i] < count) continue;
            if (skipsMissing && (!skips || rules.Format == TrackerFormat.Mod))
            {
                d.Orders[i] = TrackerSequence.Skip;
            }
            else if (!skipsMissing && skips)
            {
                if (blank < 0)
                {
                    blank = d.Patterns.Count;
                    d.Patterns.Add(Blank(64));
                }

                d.Orders[i] = (ushort)blank;
            }
            else if (d.Orders[i] > Highest && count <= Highest)
            {
                d.Orders[i] = (ushort)Highest;
            }
        }
    }

    // The highest number of a pattern that the order list of a format can hold: any pattern that is not there will do for another.
    private int Highest => HasMarks ? 253 : 255;

    // MOD and XM have patterns only: skip marks go, and so does all that stands behind the end mark.
    private void Marks()
    {
        int end = d.Orders.IndexOf(TrackerSequence.End);
        if (end < 0) end = d.Orders.Count;
        bool behind = false;
        for (int i = end; i < d.Orders.Count; i++) behind |= IsPattern(d.Orders[i]);
        int[] moved = new int[d.Orders.Count];
        List<ushort> kept = [];
        for (int i = 0; i < d.Orders.Count; i++)
        {
            moved[i] = kept.Count;
            if (i < end && IsPattern(d.Orders[i])) kept.Add(d.Orders[i]);
        }

        if (kept.Count == d.Orders.Count) return;
        if (behind)
        {
            bool reached = d.Restart > end;
            foreach (TrackerPattern p in d.Patterns)
            {
                foreach (TrackerCell c in p.Cells)
                {
                    if (c.Effect == TrackerEffect.PositionJump && c.Param > end) reached = true;
                }
            }

            losses.Add($"The orders behind an end mark: {name} has no such mark, so they are left out.", new TrackerPlace(Sequence: 0, Order: end), reached);
        }

        Remap(moved, kept.Count);
        d.Orders.Clear();
        d.Orders.AddRange(kept);
    }

    // Jumps and the restart place go to where their order went.
    private void Remap(int[] moved, int count)
    {
        for (int p = 0; p < d.Patterns.Count; p++)
        {
            TrackerPattern old = d.Patterns[p];
            TrackerCell[]? cells = null;
            for (int i = 0; i < old.Cells.Length; i++)
            {
                if (old.Cells[i].Effect != TrackerEffect.PositionJump) continue;
                int to = old.Cells[i].Param < moved.Length ? moved[old.Cells[i].Param] : Math.Min(255, count);
                if (to == old.Cells[i].Param) continue;
                if (cells is null) cells = [.. old.Cells];
                cells[i] = old.Cells[i] with { Param = (ushort)Math.Min(to, 255) };
            }

            if (cells is not null) d.Patterns[p] = old with { Cells = [.. cells] };
        }

        d.Restart = d.Restart < moved.Length ? moved[d.Restart] : 0;
    }

    // ---- Rows ----

    private int Pieces(TrackerPattern p) => Math.Max(1, (p.Rows + rules.HighRows - 1) / rules.HighRows);

    private static bool Leaves(TrackerPattern p, int row)
    {
        for (int c = 0; c < p.Channels; c++)
        {
            if (p.Cells[row * p.Channels + c].Effect is TrackerEffect.PatternBreak or TrackerEffect.PositionJump) return true;
        }

        return false;
    }

    // Whether a pattern of more than one piece is left before its last piece: such a pattern needs its own way out for every order.
    private bool LeavesEarly(TrackerPattern p)
    {
        int last = (Pieces(p) - 1) * rules.HighRows;
        for (int row = 0; row < last; row++)
        {
            if (Leaves(p, row)) return true;
        }

        return false;
    }

    private void Rows()
    {
        bool any = false;
        foreach (TrackerPattern p in d.Patterns) any |= p.Rows < rules.LowRows || p.Rows > rules.HighRows;
        if (!any) return;
        List<TrackerPattern> old = [.. d.Patterns];
        List<ushort> orders = [.. d.Orders];
        int[] moved = new int[orders.Count];
        int count = 0;
        for (int i = 0; i < orders.Count; i++)
        {
            moved[i] = count;
            count += IsPattern(orders[i]) && orders[i] < old.Count ? Pieces(old[orders[i]]) : 1;
        }

        int restart = d.Restart < moved.Length ? moved[d.Restart] : 0;
        Remap(moved, count);
        old = [.. d.Patterns];
        d.Patterns.Clear();
        int[] first = new int[old.Count];
        for (int p = 0; p < old.Count; p++)
        {
            first[p] = d.Patterns.Count;
            Cut(old[p], p);
        }

        List<TrackerPattern> clean = [.. d.Patterns];
        d.Orders.Clear();
        bool[] used = new bool[old.Count];
        for (int i = 0; i < orders.Count; i++)
        {
            if (!IsPattern(orders[i]) || orders[i] >= old.Count)
            {
                d.Orders.Add(orders[i]);
                continue;
            }

            int p = orders[i], from = first[p], pieces = Pieces(old[p]);
            if (pieces > 1 && LeavesEarly(old[p]))
            {
                if (used[p])
                {
                    from = d.Patterns.Count;
                    for (int k = 0; k < pieces; k++) d.Patterns.Add(clean[first[p] + k]);
                }

                used[p] = true;
                WaysOut(from, pieces, i + 1 < moved.Length ? moved[i + 1] : restart, p, old[p]);
            }

            for (int k = 0; k < pieces; k++) d.Orders.Add((ushort)(from + k));
        }
    }

    // One pattern as pieces of the rows that the format has; the last one is filled up and left where the pattern ended.
    private void Cut(TrackerPattern p, int number)
    {
        if (p.Rows >= rules.LowRows && p.Rows <= rules.HighRows)
        {
            d.Patterns.Add(p);
            return;
        }

        string rows = rules.LowRows == rules.HighRows ? $"{rules.LowRows} rows" : $"{rules.LowRows} to {rules.HighRows} rows";
        losses.Add($"Patterns of another length: {name} ({rules.Flavour}) has {rows}, so they are cut in pieces or filled up with rows that are not played.", new TrackerPlace(Pattern: number), false);
        LoopsAcross(p, number);
        for (int at = 0; at < p.Rows; at += rules.HighRows)
        {
            int size = Math.Min(rules.HighRows, p.Rows - at), whole = Math.Max(size, rules.LowRows);
            TrackerCell[] cells = new TrackerCell[whole * p.Channels];
            for (int i = 0; i < size * p.Channels; i++) cells[i] = p.Cells[at * p.Channels + i];
            TrackerPattern piece = new TrackerPattern(whole, p.Channels, [.. cells]) { Name = at == 0 ? p.Name : "", Color = p.Color, RowsPerBeat = p.RowsPerBeat, RowsPerMeasure = p.RowsPerMeasure };
            if (whole > size && !Leaves(piece, size - 1)) piece = LeaveAt(piece, size - 1, number);
            d.Patterns.Add(piece);
        }
    }

    private TrackerPattern LeaveAt(TrackerPattern p, int row, int number)
    {
        int at = Free(p, row, p.Channels);
        if (at < 0)
        {
            losses.Refuse($"Pattern {number} has no free effect in row {row}, so it cannot be left there; {name} has only longer patterns.", new TrackerPlace(Pattern: number, Row: row));
            return p;
        }

        return With(p, at, TrackerEffect.PatternBreak, 0);
    }

    // The first cell of a row, before a channel, that has no effect; -1 when there is none.
    private static int Free(TrackerPattern p, int row, int before)
    {
        for (int c = 0; c < before; c++)
        {
            if (p.Cells[row * p.Channels + c].Effect == TrackerEffect.None) return row * p.Channels + c;
        }

        return -1;
    }

    private static TrackerPattern With(TrackerPattern p, int at, TrackerEffect effect, int param) =>
        p with { Cells = p.Cells.SetItem(at, p.Cells[at] with { Effect = effect, Param = (ushort)param }) };

    // A pattern loop has to begin and end in one piece.
    private void LoopsAcross(TrackerPattern p, int number)
    {
        int[] start = new int[p.Channels];
        for (int i = 0; i < p.Cells.Length; i++)
        {
            TrackerCell c = p.Cells[i];
            int kind = c.Effect == TrackerEffect.ModExtended ? 6 : c.Effect == TrackerEffect.S3mExtended ? 11 : -1, row = i / p.Channels, channel = i % p.Channels;
            if (c.Param >> 4 != kind) continue;
            if ((c.Param & 15) == 0) start[channel] = row;
            else if (start[channel] / rules.HighRows != row / rules.HighRows)
                losses.Add(
                    "Pattern loops that begin in another piece of a pattern than they end: they go back to the first row of the last piece.",
                    new TrackerPlace(Pattern: number, Row: row, Channel: channel + 1),
                    true);
        }
    }

    // In the pieces before the last one a break has to jump over the pieces that are left.
    private void WaysOut(int from, int pieces, int next, int number, TrackerPattern whole)
    {
        for (int k = 0; k < pieces - 1; k++)
        {
            for (int row = 0; row < rules.HighRows; row++)
            {
                if (Leaves(whole, k * rules.HighRows + row)) d.Patterns[from + k] = Jump(d.Patterns[from + k], row, next, new TrackerPlace(Pattern: number, Row: k * rules.HighRows + row), true);
            }
        }
    }

    /// <summary>A row that is left with a break is left for a given order; nothing changes when it has a jump of its own.</summary>
    private TrackerPattern Jump(TrackerPattern p, int row, int order, TrackerPlace place, bool refuse)
    {
        int leave = -1;
        for (int c = 0; c < p.Channels; c++)
        {
            TrackerCell cell = p.Cells[row * p.Channels + c];
            if (cell.Effect == TrackerEffect.PositionJump) return p;
            if (cell.Effect == TrackerEffect.PatternBreak) leave = c;
        }

        if (order > 255)
        {
            losses.Refuse($"Order {order} is over 255, where a jump of {name} cannot go.", place);
            return p;
        }

        // A break to the first row and a jump do the same. To another row both are needed, the jump first, because in ProTracker it
        // sets the row back to 0.
        if (leave >= 0 && p.Cells[row * p.Channels + leave].Param == 0) return With(p, row * p.Channels + leave, TrackerEffect.PositionJump, order);
        int at = Free(p, row, leave < 0 ? p.Channels : leave);
        if (at < 0 && rules.Format != TrackerFormat.Mod) at = Free(p, row, p.Channels);
        if (at >= 0) return With(p, at, TrackerEffect.PositionJump, order);
        string what = $"Row {place.Row} of pattern {place.Pattern} has no free effect for a jump to order {order}";
        if (refuse) losses.Refuse($"{what}, which is needed because {name} has shorter patterns.", place);
        else losses.Add($"{what}: the song goes back to its start.", place, true);
        return p;
    }

    // ---- What the head of the file has no place for ----

    /// <summary>A copy of the pattern of an order when another order plays it too, so that this one can be changed.</summary>
    private void Alone(int order)
    {
        int uses = 0;
        foreach (ushort o in d.Orders)
        {
            if (o == d.Orders[order]) uses++;
        }

        if (uses < 2) return;
        d.Patterns.Add(d.Patterns[d.Orders[order]]);
        d.Orders[order] = (ushort)(d.Patterns.Count - 1);
    }

    /// <summary>Writes the restart place as a jump at the end of the song, for a format that has no field for it.</summary>
    internal void WriteRestart()
    {
        if (d.Restart == 0) return;
        int order = d.Orders.IndexOf(TrackerSequence.End) - 1, target = d.Restart;
        if (order < 0) order = d.Orders.Count - 1;
        while (order >= 0 && (!IsPattern(d.Orders[order]) || d.Orders[order] >= d.Patterns.Count)) order--;
        d.Restart = 0;
        if (order < 0) return;
        Alone(order);
        int number = d.Orders[order], row = 0;
        TrackerPattern p = d.Patterns[number];
        while (row < p.Rows - 1 && !Leaves(p, row)) row++;
        d.Patterns[number] = Jump(p, row, target, new TrackerPlace(Order: order, Pattern: number, Row: row), false);
    }

    /// <summary>Writes a value of the start of the song as an effect in its first row, for a format whose head does not have it.</summary>
    /// <returns>Whether there was a place for it.</returns>
    internal bool WriteStart(TrackerEffect effect, int param)
    {
        int order = 0;
        while (order < d.Orders.Count && (!IsPattern(d.Orders[order]) || d.Orders[order] >= d.Patterns.Count)) order++;
        if (order == d.Orders.Count) return true;
        TrackerPattern p = d.Patterns[d.Orders[order]];
        for (int c = 0; c < p.Channels; c++)
        {
            if (p.Cells[c].Effect == effect && (effect is TrackerEffect.GlobalVolume or TrackerEffect.Tempo || p.Cells[c].Param != 0)) return true;
        }

        if (Free(p, 0, p.Channels) < 0) return false;
        Alone(order);
        int number = d.Orders[order];
        d.Patterns[number] = With(d.Patterns[number], Free(p, 0, p.Channels), effect, param);
        return true;
    }
}
