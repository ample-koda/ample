using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>Takes out what a song does not use, and repairs the errors of a text that have one good way to repair them.</summary>
internal static class RepairEdits
{
    // The furthest order that a position jump goes to.
    private static int FurthestJump(TrackerModule m)
    {
        int far = -1;
        foreach (TrackerPattern p in m.Patterns)
        {
            for (int i = 0; i < p.Cells.Length; i++)
            {
                if (p.Cells[i].Effect == TrackerEffect.PositionJump) far = Math.Max(far, p.Cells[i].Param);
            }
        }

        return far;
    }

    // Takes the orders behind the first end out, unless the song jumps or restarts there.
    private static void Orders(EditState state)
    {
        int far = FurthestJump(state.Now);
        List<TrackerSequence> sequences = [];
        foreach (TrackerSequence s in state.Now.Sequences)
        {
            int end = 0;
            while (end < s.Orders.Length && s.Orders[end] != TrackerSequence.End) end++;
            if (end + 1 >= s.Orders.Length || far > end || s.Restart > end)
            {
                sequences.Add(s);
                continue;
            }

            List<ushort> orders = [];
            for (int i = 0; i <= end; i++) orders.Add(s.Orders[i]);
            sequences.Add(s with { Orders = [.. orders] });
        }

        state.Now = state.Now with { Sequences = [.. sequences] };
    }

    private static void Patterns(EditState state)
    {
        bool[] used = new bool[state.Now.Patterns.Length];
        foreach (TrackerSequence s in state.Now.Sequences)
        {
            for (int i = 0; i < s.Orders.Length; i++)
            {
                if (s.Orders[i] < used.Length) used[s.Orders[i]] = true;
            }
        }

        for (int i = used.Length - 1; i >= 0; i--)
        {
            if (!used[i] && state.Now.Patterns[i].Exists) PatternEdits.Drop(state, i);
        }
    }

    // Which numbers the cells name.
    private static bool[] InCells(TrackerModule m, int count)
    {
        bool[] used = new bool[count + 1];
        foreach (TrackerPattern p in m.Patterns)
        {
            for (int i = 0; i < p.Cells.Length; i++)
            {
                if (p.Cells[i].Instrument <= count && !TrackerNote.IsParameter(p.Cells[i].Note)) used[p.Cells[i].Instrument] = true;
            }
        }

        return used;
    }

    private static void Instruments(EditState state)
    {
        if (!InstrumentEdits.InCells(state.Now)) return;
        List<TrackerInstrument> all = [.. state.Now.Instruments];
        bool[] used = InCells(state.Now, all.Count);
        for (int n = 1; n < used.Length; n++)
        {
            if (!used[n]) all[n - 1] = TrackerInstrument.Empty;
        }

        // One stays, so the cells go on naming instruments.
        int last = used.Length - 1;
        while (last > 1 && !used[last]) last--;
        while (all.Count > last) all.RemoveAt(all.Count - 1);
        state.Now = state.Now with { Instruments = [.. all] };
    }

    private static void Samples(EditState state)
    {
        List<TrackerSample> all = [.. state.Now.Samples];
        bool named = InstrumentEdits.InCells(state.Now);
        bool[] used = named ? new bool[all.Count + 1] : InCells(state.Now, all.Count);
        foreach (TrackerInstrument i in state.Now.Instruments)
        {
            for (int k = 0; k < i.Map.Length && named; k++)
            {
                if (i.Map[k].Sample < used.Length) used[i.Map[k].Sample] = true;
            }
        }

        for (int n = 1; n < used.Length; n++)
        {
            if (!used[n]) all[n - 1] = TrackerSample.Empty;
        }

        int last = used.Length - 1;
        while (last > 0 && !used[last]) last--;
        while (all.Count > last) all.RemoveAt(all.Count - 1);
        state.Now = state.Now with { Samples = [.. all] };
    }

    /// <summary>Takes out what the song does not use. Numbers of what stays do not change. The sample files stay on the disk.</summary>
    internal static void CleanUp(EditState state, bool samples, bool instruments, bool patterns, bool orders)
    {
        if (orders) Orders(state);
        if (patterns) Patterns(state);
        if (instruments) Instruments(state);
        if (samples) Samples(state);
    }

    // The place in the text of the start of a line, from 1; the length of the text when there are fewer.
    private static int LineStart(string text, int line)
    {
        int at = 0;
        for (int n = 1; n < line; n++)
        {
            int end = text.IndexOf('\n', at);
            if (end < 0) return text.Length;
            at = end + 1;
        }

        return at;
    }

    private static bool IsAt(TrackerIssue i, string code, int line) => i.Code == code && (line < 0 || i.Place.Line == line);

    private static int Count(IReadOnlyList<TrackerIssue> issues, string code)
    {
        int count = 0;
        foreach (TrackerIssue i in issues) count += i.Code == code ? 1 : 0;
        return count;
    }

    // The statement that an issue is in.
    private static TextSection? SectionAt(TrackerTextMap map, int offset)
    {
        foreach (TextSection s in map.Sections)
        {
            if (offset >= s.Start && offset < Math.Max(s.End, s.Start + 1)) return s;
        }

        return null;
    }

    // The change that repairs an issue; null when only a person can say what was meant.
    private static TextPatch? Repair(TrackerTextMap map, TrackerIssue i)
    {
        string text = map.Text, fix = i.Fix ?? "";
        int line = LineStart(text, i.Place.Line), start = line + i.Place.Column - 1, end = line + i.Place.EndColumn - 1;
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        if (i.Code == "AMP7001") return new TextPatch(0, 0, "tracker 1" + newline);
        if (i.Place.Line < 1 || i.Place.Column < 1 || start > text.Length) return null;
        TextSection? s = SectionAt(map, start);
        if (i.Code == "AMP7003" && fix.StartsWith("write rows", StringComparison.Ordinal))
        {
            int brace = text.IndexOf('{', line);
            return brace < 0 || s is null || brace >= s.End ? null : new TextPatch(brace, 0, "rows 64 ");
        }

        if (i.Code == "AMP7005" && s is not null)
        {
            // The brace stands behind the last line that says something, in front of the next statement.
            int last = s.End;
            while (last > s.Start && (Lexer.IsSpace(text[last - 1]) || text[last - 1] == '\n' || text[last - 1] == '\r')) last--;
            return new TextPatch(last, 0, newline + "}");
        }

        if (i.Code == "AMP7011") return new TextPatch(start, 0, "| ");
        if (i.Code == "AMP7025" && s is not null)
        {
            int hash = text.IndexOf("sha256", s.Start, StringComparison.Ordinal), stop = hash;
            if (hash < 0 || hash >= s.End) return null;
            while (stop < s.End && !Lexer.IsSpace(text[stop]) && text[stop] != '\n' && text[stop] != '\r') stop++;
            while (hash > s.Start && Lexer.IsSpace(text[hash - 1])) hash--;
            return new TextPatch(hash, stop - hash, "");
        }

        if (!fix.StartsWith("write ", StringComparison.Ordinal)) return null;
        return new TextPatch(start, Math.Min(end, text.Length) - start, fix.Substring(6));
    }

    /// <summary>Repairs the first issue with a code, on a line or anywhere, in the way its fix says. The issue is gone
    /// afterwards, or nothing is changed.</summary>
    internal static void Fix(EditState state, List<TextPatch> patches, TrackerSampleSource samples, string code, int line)
    {
        string text = state.Reading.Map.Text;
        TextReading read = TextParser.Read(text, null, samples, TrackerLimits.Default, CancellationToken.None);
        TrackerIssue? found = null;
        foreach (TrackerIssue i in read.Issues.Items)
        {
            if (found is null && IsAt(i, code, line)) found = i;
        }

        if (found is null)
        {
            state.NotThere(line < 0 ? $"{code} in this text" : $"{code} on line {line}");
            return;
        }

        TextPatch? patch = Repair(read.Map, found);
        if (patch is null)
        {
            string more = found.Fix is null ? "" : $" To repair it, {found.Fix}.";
            state.Refuse("AMP7092", $"This is for a person to repair: {found.Message}{more}", found.Place);
            return;
        }

        List<TextPatch> made = [patch.Value];
        TextReading again = TextParser.Read(PatchList.Patched(text, made), null, samples, TrackerLimits.Default, CancellationToken.None);
        if (Count(again.Issues.Items, code) >= Count(read.Issues.Items, code))
        {
            state.Refuse("AMP7092", $"The usual way to repair this does not help here: {found.Message}", found.Place);
            return;
        }

        patches.Add(patch.Value);
    }
}
