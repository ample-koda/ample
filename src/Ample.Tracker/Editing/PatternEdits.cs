namespace Ample.Tracker.Editing;

/// <summary>Changes the rows and the length of patterns, and the patterns themselves.</summary>
internal static class PatternEdits
{
    /// <summary>Whether the channels of a command are there.</summary>
    private static bool AreThere(EditState state, ReadOnlySpan<int> channels)
    {
        for (int i = 0; i < channels.Length; i++)
        {
            if (!state.HasChannel(channels[i])) return false;
        }

        return true;
    }

    // A pattern whose rows come from other rows of it, in some channels or in all; from says which row, -1 is an empty one.
    private static TrackerPattern Taken(TrackerPattern p, int[] from, ReadOnlySpan<int> channels)
    {
        TrackerCell[] cells = new TrackerCell[from.Length * p.Channels];
        for (int r = 0; r < from.Length; r++)
        {
            for (int c = 0; c < p.Channels; c++)
            {
                int source = channels.Length == 0 || channels.IndexOf(c + 1) >= 0 ? from[r] : r;
                cells[r * p.Channels + c] = source < 0 || source >= p.Rows ? CellEdits.Nothing : p.Cells[source * p.Channels + c];
            }
        }

        return p with { Rows = from.Length, Cells = [.. cells] };
    }

    // The raw periods of a pattern go along with their rows; to gives the new row of an old one, or -1.
    private static void MovePeriods(EditState state, int pattern, int[] to, ReadOnlySpan<int> channels)
    {
        List<RawPeriod> periods = [];
        foreach (RawPeriod r in state.Now.RawPeriods)
        {
            bool moves = r.Pattern == pattern && (channels.Length == 0 || channels.IndexOf(r.Channel) >= 0);
            if (!moves) periods.Add(r);
            else if (r.Row < to.Length && to[r.Row] >= 0) periods.Add(r with { Row = to[r.Row] });
        }

        state.Now = state.Now with { RawPeriods = [.. periods] };
    }

    private static void Take(EditState state, int number, int[] from, ReadOnlySpan<int> channels)
    {
        TrackerPattern p = state.Now.Patterns[number];
        int[] to = new int[p.Rows];
        for (int i = 0; i < to.Length; i++) to[i] = -1;
        for (int i = 0; i < from.Length; i++)
        {
            if (from[i] >= 0 && from[i] < to.Length) to[from[i]] = i;
        }

        state.SetPattern(number, Taken(p, from, channels));
        MovePeriods(state, number, to, channels);
    }

    /// <summary>Puts empty rows in: the rest goes down, or the pattern becomes longer, and then in all channels.</summary>
    internal static void InsertRows(EditState state, int pattern, int row, ReadOnlySpan<int> channels, string mode, int count)
    {
        TrackerPattern? p = state.Pattern(pattern);
        if (p is null || !state.HasRow(p, row) || !AreThere(state, channels) || state.Choice("What happens to the end", mode, ["shift", "resize"]) < 0) return;
        if (!state.Within("The number of rows", count, 1, ModelLimits.Rows)) return;
        bool longer = mode == "resize";
        if (longer && p.Rows + count > ModelLimits.Rows)
        {
            state.Over($"A pattern has at most {ModelLimits.Rows} rows; this would make {p.Rows + count}.");
            return;
        }

        int[] from = new int[longer ? p.Rows + count : p.Rows];
        for (int i = 0; i < from.Length; i++) from[i] = i < row ? i : i < row + count ? -1 : i - count;
        Take(state, pattern, from, longer ? [] : channels);
    }

    /// <summary>Takes rows out: the rest comes up, or the pattern becomes shorter, and then in all channels.</summary>
    internal static void DeleteRows(EditState state, int pattern, int row, ReadOnlySpan<int> channels, string mode, int count)
    {
        TrackerPattern? p = state.Pattern(pattern);
        if (p is null || !state.HasRow(p, row) || !AreThere(state, channels) || state.Choice("What happens at the end", mode, ["shift", "resize"]) < 0) return;
        if (!state.Within("The number of rows", count, 1, ModelLimits.Rows)) return;
        bool shorter = mode == "resize";
        int gone = Math.Min(count, p.Rows - row);
        if (shorter && gone == p.Rows)
        {
            state.Over("A pattern has at least one row.");
            return;
        }

        int[] from = new int[shorter ? p.Rows - gone : p.Rows];
        for (int i = 0; i < from.Length; i++) from[i] = i < row ? i : i + gone < p.Rows ? i + gone : -1;
        Take(state, pattern, from, shorter ? [] : channels);
    }

    /// <summary>An empty pattern as wide as the module.</summary>
    internal static TrackerPattern Empty(TrackerModule m, int rows) => new TrackerPattern(rows, m.Channels.Length, [.. new TrackerCell[rows * m.Channels.Length]]);

    /// <summary>Puts a pattern at a number, or behind the last; the number that it got, or -1 and refused.</summary>
    internal static int Add(EditState state, TrackerPattern p, int? at)
    {
        int number = at ?? state.Now.Patterns.Length;
        if (number < 0 || number >= ModelLimits.Patterns)
        {
            state.Over($"Patterns have the numbers 0 to {ModelLimits.Patterns - 1}.");
            return -1;
        }

        if (number < state.Now.Patterns.Length && state.Now.Patterns[number].Exists)
        {
            state.Bad($"Pattern {number} is there already.");
            return -1;
        }

        List<TrackerPattern> all = [.. state.Now.Patterns];
        while (all.Count <= number) all.Add(Empty(state.Now, 64) with { Exists = false });
        all[number] = p;
        state.Now = state.Now with { Patterns = [.. all] };
        return number;
    }

    /// <summary>Adds an empty pattern.</summary>
    internal static void AddEmpty(EditState state, int rows, string name, int? at)
    {
        if (!state.Within("The number of rows", rows, 1, ModelLimits.Rows) || !EditRun.IsLine(state, "A name", name)) return;
        Add(state, Empty(state.Now, rows) with { Name = name }, at);
    }

    private static void Copy(EditState state, int from, int to)
    {
        List<RawPeriod> periods = [.. state.Now.RawPeriods];
        foreach (RawPeriod r in state.Now.RawPeriods)
        {
            if (r.Pattern == from) periods.Add(r with { Pattern = to });
        }

        state.Now = state.Now with { RawPeriods = [.. periods] };
    }

    /// <summary>Adds a copy of a pattern behind the last; its number, or -1 and refused.</summary>
    internal static int Duplicate(EditState state, int pattern)
    {
        TrackerPattern? p = state.Pattern(pattern);
        int number = p is null ? -1 : Add(state, p, null);
        if (number >= 0) Copy(state, pattern, number);
        return number;
    }

    // How many orders name a pattern.
    private static int Uses(TrackerModule m, int pattern)
    {
        int uses = 0;
        foreach (TrackerSequence s in m.Sequences)
        {
            for (int i = 0; i < s.Orders.Length; i++) uses += s.Orders[i] == pattern ? 1 : 0;
        }

        return uses;
    }

    // Takes the numbers without a pattern off the end of the list.
    private static void Trim(EditState state)
    {
        List<TrackerPattern> all = [.. state.Now.Patterns];
        while (all.Count > 0 && !all[all.Count - 1].Exists) all.RemoveAt(all.Count - 1);
        state.Now = state.Now with { Patterns = [.. all] };
    }

    internal static void Drop(EditState state, int pattern)
    {
        state.SetPattern(pattern, Empty(state.Now, 64) with { Exists = false });
        List<RawPeriod> periods = [];
        foreach (RawPeriod r in state.Now.RawPeriods)
        {
            if (r.Pattern != pattern) periods.Add(r);
        }

        state.Now = state.Now with { RawPeriods = [.. periods] };
        Trim(state);
    }

    /// <summary>Deletes a pattern; its number stays free.</summary>
    internal static void Delete(EditState state, int pattern)
    {
        if (state.Pattern(pattern) is null) return;
        int uses = Uses(state.Now, pattern);
        Drop(state, pattern);
        if (uses > 0) state.StillUsed($"{uses} {(uses == 1 ? "order names" : "orders name")} pattern {pattern}, which is gone.");
    }

    /// <summary>Cuts a pattern in two; every order of it is followed by the new one.</summary>
    internal static void Split(EditState state, int pattern, int row)
    {
        TrackerPattern? p = state.Pattern(pattern);
        if (p is null || !state.HasRow(p, row)) return;
        if (row == 0)
        {
            state.Bad("A pattern is cut at a row behind the first one.");
            return;
        }

        int[] first = new int[row], second = new int[p.Rows - row];
        for (int i = 0; i < first.Length; i++) first[i] = i;
        for (int i = 0; i < second.Length; i++) second[i] = row + i;
        int number = Duplicate(state, pattern);
        if (number < 0) return;
        Take(state, pattern, first, []);
        Take(state, number, second, []);
        List<TrackerSequence> sequences = [];
        foreach (TrackerSequence s in state.Now.Sequences)
        {
            List<ushort> orders = [];
            int restart = s.Restart;
            for (int i = 0; i < s.Orders.Length; i++)
            {
                orders.Add(s.Orders[i]);
                if (s.Orders[i] != pattern) continue;
                orders.Add((ushort)number);
                if (i < s.Restart) restart++;
            }

            if (orders.Count > ModelLimits.Orders)
            {
                state.Over($"A sequence has at most {ModelLimits.Orders} orders.");
                return;
            }

            sequences.Add(s with { Orders = [.. orders], Restart = restart });
        }

        state.Now = state.Now with { Sequences = [.. sequences] };
    }

    /// <summary>Puts a second pattern under the first and takes its orders out where they follow each other. The second pattern goes
    /// when no order names it any more.</summary>
    internal static void Join(EditState state, int pattern, int with)
    {
        TrackerPattern? p = state.Pattern(pattern), q = state.Pattern(with);
        if (p is null || q is null) return;
        if (p.Rows + q.Rows > ModelLimits.Rows)
        {
            state.Over($"A pattern has at most {ModelLimits.Rows} rows; these two have {p.Rows + q.Rows}.");
            return;
        }

        state.SetPattern(pattern, p with { Rows = p.Rows + q.Rows, Cells = [.. p.Cells, .. q.Cells] });
        List<RawPeriod> periods = [.. state.Now.RawPeriods];
        foreach (RawPeriod r in state.Now.RawPeriods)
        {
            if (r.Pattern == with && r.Row + p.Rows < 64) periods.Add(r with { Pattern = pattern, Row = r.Row + p.Rows });
        }

        List<TrackerSequence> sequences = [];
        foreach (TrackerSequence s in state.Now.Sequences)
        {
            List<ushort> orders = [];
            int restart = s.Restart;
            for (int i = 0; i < s.Orders.Length; i++)
            {
                orders.Add(s.Orders[i]);
                if (s.Orders[i] != pattern || i + 1 >= s.Orders.Length || s.Orders[i + 1] != with) continue;
                i++;
                if (i <= s.Restart) restart--;
            }

            sequences.Add(s with { Orders = [.. orders], Restart = Math.Max(restart, Math.Min(0, s.Restart)) });
        }

        state.Now = state.Now with { Sequences = [.. sequences], RawPeriods = [.. periods] };
        if (pattern != with && Uses(state.Now, with) == 0) Drop(state, with);
    }

    /// <summary>Changes the number of rows at the end or at the start.</summary>
    internal static void Resize(EditState state, int pattern, int rows, string where)
    {
        TrackerPattern? p = state.Pattern(pattern);
        if (p is null || !state.Within("The number of rows", rows, 1, ModelLimits.Rows) || state.Choice("Where the rows change", where, ["end", "start"]) < 0) return;
        int[] from = new int[rows];
        int by = where == "start" ? p.Rows - rows : 0;
        for (int i = 0; i < rows; i++) from[i] = i + by >= 0 && i + by < p.Rows ? i + by : -1;
        Take(state, pattern, from, []);
    }

    /// <summary>Sets what is said about a pattern; null leaves it.</summary>
    internal static void Set(EditState state, int pattern, string? name, string? color, int? beat, int? measure, double[]? swing)
    {
        TrackerPattern? p = state.Pattern(pattern);
        if (p is null || (name is not null && !EditRun.IsLine(state, "A name", name))) return;
        if (name is not null) p = p with { Name = name };
        if (color is not null)
        {
            int value = EditRun.Color(state, color);
            p = p with { Color = value < 0 ? null : value };
        }

        if (beat is not null && state.Within("Rows per beat", beat.Value, 0, ModelLimits.Rows)) p = p with { RowsPerBeat = beat.Value };
        if (measure is not null && state.Within("Rows per measure", measure.Value, 0, ModelLimits.Rows)) p = p with { RowsPerMeasure = measure.Value };
        if (swing is not null)
        {
            if (swing.Length > ModelLimits.Rows)
            {
                state.Over($"A swing has at most {ModelLimits.Rows} weights.");
                return;
            }

            uint[] weights = new uint[swing.Length];
            for (int i = 0; i < swing.Length; i++)
            {
                if (!state.Within("A weight of the swing", swing[i], 0, 4294967295)) return;
                weights[i] = (uint)Math.Floor(swing[i]);
            }

            p = p with { Swing = [.. weights] };
        }

        if (!state.Refused) state.SetPattern(pattern, p);
    }

    // Gives the patterns new numbers; to has the new number of each old one, or -1.
    private static void Number(EditState state, int[] to, int count)
    {
        TrackerModule m = state.Now;
        TrackerPattern[] all = new TrackerPattern[count];
        for (int i = 0; i < to.Length; i++)
        {
            if (to[i] >= 0) all[to[i]] = m.Patterns[i];
        }

        List<TrackerSequence> sequences = [];
        foreach (TrackerSequence s in m.Sequences)
        {
            // An order without a pattern keeps saying nothing: it gets the first number behind the patterns.
            ushort[] orders = [.. s.Orders];
            for (int i = 0; i < orders.Length; i++)
            {
                if (orders[i] < TrackerSequence.Skip) orders[i] = (ushort)(orders[i] < to.Length && to[orders[i]] >= 0 ? to[orders[i]] : count);
            }

            sequences.Add(s with { Orders = [.. orders] });
        }

        List<RawPeriod> periods = [];
        for (int i = 0; i < m.RawPeriods.Length; i++)
        {
            int number = m.RawPeriods[i].Pattern < to.Length ? to[m.RawPeriods[i].Pattern] : -1;
            if (number >= 0) periods.Add(m.RawPeriods[i] with { Pattern = number });
        }

        state.Move("pattern", to);
        state.Now = m with { Patterns = [.. all], Sequences = [.. sequences], RawPeriods = [.. periods] };
    }

    /// <summary>Numbers the patterns as the song first plays them; those that no order names come behind, or go.</summary>
    internal static void Renumber(EditState state, bool drop)
    {
        TrackerModule m = state.Now;
        int[] to = new int[m.Patterns.Length];
        for (int i = 0; i < to.Length; i++) to[i] = -1;
        int count = 0;
        foreach (TrackerSequence s in m.Sequences)
        {
            for (int i = 0; i < s.Orders.Length; i++)
            {
                int order = s.Orders[i];
                if (!drop && order < to.Length && m.Patterns[order].Exists && to[order] < 0) to[order] = count++;
                if (drop && order < to.Length) to[order] = 0;
            }
        }

        for (int i = 0; i < to.Length; i++)
        {
            if (!m.Patterns[i].Exists) to[i] = -1;
            else if (drop ? to[i] == 0 : to[i] < 0) to[i] = count++;
        }

        if (count == 0) state.Bad("No order names a pattern: the song would have none left.");
        else Number(state, to, count);
    }
}
