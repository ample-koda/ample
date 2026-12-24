namespace Ample.Tracker.Playing;

/// <summary>Until where two versions of a song are the same: an editor goes on from a state of the version before.</summary>
internal static class Sameness
{
    /// <summary>The first frame whose sound or state may differ; long.MaxValue when none does.</summary>
    internal static long Until(TrackerPlan before, TrackerPlan after)
    {
        if (ReferenceEquals(before, after)) return long.MaxValue;
        if (OptionRules.Text(before.Options) != OptionRules.Text(after.Options)) return 0;
        Score a = before.Score ?? new Score(before.Module, before.Options, TrackerLimits.Default);
        Score b = after.Score ?? new Score(after.Module, after.Options, TrackerLimits.Default);
        if (a.Voices != b.Voices || a.Channels != b.Channels || a.HasOpl != b.HasOpl || a.HasPaula != b.HasPaula || a.Amiga != b.Amiga) return 0;
        bool[] sounds = new bool[Math.Max(Math.Max(a.Samples.Length, b.Samples.Length), Math.Max(a.Instruments.Length, b.Instruments.Length))];
        if (!FindChanges(a, b, sounds)) return 0;
        long same = WalkRows(before, after, a, b, sounds);
        foreach (TrackerOutsideNote note in before.Options.Notes)
        {
            if (note.Cell.Instrument > 0 && note.Cell.Instrument < sounds.Length && sounds[note.Cell.Instrument]) return Math.Min(same, note.Frame);
        }

        return same;
    }

    /// <summary>Marks the numbers in the instrument column whose sound differs. False when something differs that holds for the whole song.</summary>
    private static bool FindChanges(Score a, Score b, bool[] sounds)
    {
        if (a.Samples.Length != b.Samples.Length || a.Instruments.Length != b.Instruments.Length || a.ByInstruments != b.ByInstruments) return false;
        if (a.FirstSpeed != b.FirstSpeed || a.FirstTempo != b.FirstTempo || !Same(a.Chase, b.Chase)
            || !PluginChase.Same(a.PlugChase, b.PlugChase)) return false;
        bool[] samples = new bool[a.Samples.Length];
        List<ModuleChange> changes = ModuleDifference.Find(a.Module, b.Module);
        if (changes.Count >= ModuleDifference.Most) return false;
        foreach (ModuleChange change in changes)
        {
            string what = change.What;
            if (change.Place.Pattern >= 0 || change.Place.Sequence >= 0 || what.StartsWith("number of patterns", StringComparison.Ordinal)) continue;
            if (IsText(what)) continue;
            int number = NumberIn(what);
            if (what.StartsWith("sample ", StringComparison.Ordinal) && number < samples.Length) samples[number] = true;
            else if (what.StartsWith("instrument ", StringComparison.Ordinal) && number < sounds.Length) sounds[number] = true;
            else return false;
        }

        for (int i = 1; i < samples.Length; i++)
        {
            if (!samples[i] && !ReferenceEquals(a.Samples[i].Source, b.Samples[i].Source)) samples[i] = !SameSample(a.Samples[i].Source, b.Samples[i].Source);
            if (samples[i] && !a.ByInstruments && i < sounds.Length) sounds[i] = true;
        }

        for (int i = 1; i < a.Instruments.Length && a.ByInstruments; i++)
        {
            TrackerInstrument one = a.Instruments[i].Source, two = b.Instruments[i].Source;
            if (!ReferenceEquals(one, two) && !one.Map.AsSpan().SequenceEqual(two.Map.AsSpan())) sounds[i] = true;
            foreach (NoteMapEntry entry in one.Map)
            {
                if (entry.Sample > 0 && entry.Sample < samples.Length && samples[entry.Sample]) sounds[i] = true;
            }
        }

        return true;
    }

    private static bool SameSample(TrackerSample a, TrackerSample b) => a.Frames == b.Frames && a.Channels == b.Channels && a.Encoding == b.Encoding
        && a.Volume == b.Volume && a.GlobalVolume == b.GlobalVolume && a.C5Rate == b.C5Rate && a.Data.Span.SequenceEqual(b.Data.Span);

    /// <summary>Texts and notes about the file, which nobody hears.</summary>
    private static bool IsText(string what)
    {
        if (what is "title" or "artist" or "message" or "made with" or "saved with" or "raw periods" or "MIDI mappings") return true;
        if (what.StartsWith("edit history", StringComparison.Ordinal) || what.StartsWith("number of edit history", StringComparison.Ordinal)) return true;
        if (what.StartsWith("kept chunk", StringComparison.Ordinal) || what.StartsWith("number of kept chunks", StringComparison.Ordinal)) return true;
        if (!what.StartsWith("sample ", StringComparison.Ordinal) && !what.StartsWith("instrument ", StringComparison.Ordinal)) return false;
        return what.EndsWith(": name", StringComparison.Ordinal) || what.EndsWith(": file name", StringComparison.Ordinal)
            || what.EndsWith(": cue points", StringComparison.Ordinal) || what.EndsWith(": external file", StringComparison.Ordinal)
            || what.EndsWith(": way it is stored", StringComparison.Ordinal) || what.EndsWith(": type byte", StringComparison.Ordinal);
    }

    /// <summary>The first number in a text.</summary>
    private static int NumberIn(string text)
    {
        int at = 0, number = 0;
        while (at < text.Length && (text[at] < '0' || text[at] > '9')) at++;
        while (at < text.Length && text[at] >= '0' && text[at] <= '9' && number < 100000)
        {
            number = number * 10 + (text[at] - '0');
            at++;
        }

        return number;
    }

    private static bool Same(int[] a, int[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i]) return false;
        }

        return true;
    }

    /// <summary>Walks both songs row by row.</summary>
    private static long WalkRows(TrackerPlan before, TrackerPlan after, Score a, Score b, bool[] sounds)
    {
        if (!before.Options.PlayPatterns) return before.SongFrames == after.SongFrames ? long.MaxValue : Math.Min(before.SongFrames, after.SongFrames);
        List<TrackerRowTime> one = RowWalk.All(a, before, CancellationToken.None), two = RowWalk.All(b, after, CancellationToken.None);
        int rows = Math.Min(one.Count, two.Count);
        for (int i = 0; i < rows; i++)
        {
            TrackerRowTime x = one[i], y = two[i];

            // the row before has already chosen where the song goes, and a delay may have read the row after it
            long back = i > 0 ? one[i - 1].Frame : 0;
            if (x.Frame != y.Frame || x.Order != y.Order || x.Row != y.Row || x.Pass != y.Pass || x.Speed != y.Speed || x.TempoTenThousandths != y.TempoTenThousandths) return back;
            TrackerPattern p = a.Module.Patterns[x.Pattern], q = b.Module.Patterns[y.Pattern];
            if (p.Rows != q.Rows || p.RowsPerBeat != q.RowsPerBeat || !p.Swing.AsSpan().SequenceEqual(q.Swing.AsSpan())) return back;
            if (!SameRow(p, q, x.Row)) return back;
            if (HasNumber(p, x.Row, sounds)) return x.Frame;
        }

        if (one.Count == two.Count && before.SongFrames == after.SongFrames && before.End == after.End) return long.MaxValue;
        return rows > 0 ? one[rows - 1].Frame : 0;
    }

    /// <summary>Whether two patterns have the same cells in a row, and in the rows below that only extend its parameters.</summary>
    private static bool SameRow(TrackerPattern p, TrackerPattern q, int row)
    {
        if (p.Channels != q.Channels) return false;
        for (int r = row; r < p.Rows; r++)
        {
            bool more = false;
            for (int c = 0; c < p.Channels; c++)
            {
                TrackerCell x = p.Cells[r * p.Channels + c], y = q.Cells[r * q.Channels + c];
                bool longer = x.Effect == TrackerEffect.ParameterExtension || y.Effect == TrackerEffect.ParameterExtension;
                if (x != y && (r == row || longer)) return false;
                more = more || (r > row && longer);
            }

            if (r > row && !more) return true;
        }

        return true;
    }

    private static bool HasNumber(TrackerPattern pattern, int row, bool[] sounds)
    {
        for (int c = 0; c < pattern.Channels; c++)
        {
            int number = pattern.Cells[row * pattern.Channels + c].Instrument;
            if (number < sounds.Length && sounds[number]) return true;
        }

        return false;
    }
}
