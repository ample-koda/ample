using Ample.Tracker.Foundations;

namespace Ample.Tracker.Editing;

/// <summary>Changes the tunings of a module.</summary>
internal static class TuningEdits
{
    // The tuning whose steps a table has: it repeats with the ratio of its group, from C-5 on. The numbers are those that the text
    // and the file keep, of 32 bits.
    private static TrackerTuning Of(TuningTable table, string name)
    {
        List<double> ratios = [];
        for (int i = 0; i < table.Steps; i++) ratios.Add((float)table.Ratio(i));
        return new TrackerTuning(name, TuningKind.GroupGeometric, 0, [.. ratios], table.Steps, (float)table.GroupRatio, 0, []);
    }

    // The scale of a list of ratios: the steps above the first note, the last one the ratio of the group. A 1 in front is that first
    // note. Null and refused when the numbers are no scale.
    private static TuningTable? Listed(EditState state, string value)
    {
        List<double> ratios = [];
        foreach (string word in value.Replace(',', ' ').Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ').Split(' '))
        {
            if (word.Length == 0) continue;
            double ratio = Num.Parse(word);
            if (!(ratio > 0) || !(ratio <= 1000000))
            {
                state.Bad($"{word} is no ratio above 0.");
                return null;
            }

            if (ratios.Count > 0 || ratio != 1) ratios.Add(ratio);
        }

        if (!state.Within("The number of steps of a tuning", ratios.Count, 1, 1024)) return null;
        if (ratios[ratios.Count - 1] > 1) return TuningTable.FromRatios(ratios, "");
        state.Bad("The last number is the ratio of the group, such as 2 for an octave: it is above 1.");
        return null;
    }

    /// <summary>Adds a tuning.</summary>
    internal static void Add(EditState state, string name, string type, string value, int notes, double ratio)
    {
        if (!EditRun.IsLine(state, "A name", name) || state.Choice("The type", type, ["equal", "scala", "ratios"]) < 0) return;
        if (state.Now.Tunings.Length >= ModelLimits.Tunings)
        {
            state.Over($"A module has at most {ModelLimits.Tunings} tunings.");
            return;
        }

        TuningTable? table = null;
        string said = "";
        if (type == "equal")
        {
            if (!state.Within("The number of steps of a tuning", notes, 1, 1024)) return;
            if (!(ratio > 1) || !(ratio <= 1024))
            {
                state.Bad($"The ratio of a group is above 1 and at most 1024, not {Num.Shortest(ratio)}.");
                return;
            }

            table = TuningTable.Equal(notes, ratio);
        }
        else if (type == "scala")
        {
            ScalaScale read = TuningTable.ReadScala(value);
            if (read.Table is null) state.Bad($"Line {read.Line} of this Scala file is wrong: {read.Error}.");
            else said = read.Table.Name;
            table = read.Table;
        }
        else
        {
            table = Listed(state, value);
        }

        if (table is null) return;
        TrackerTuning made = Of(table, name.Length > 0 ? name : said.Length > 0 ? said : $"{table.Steps} steps");
        state.Now = state.Now with { Tunings = [.. state.Now.Tunings, made] };
    }

    private static bool IsThere(EditState state, int tuning)
    {
        if (tuning >= 1 && tuning <= state.Now.Tunings.Length) return true;
        state.NotThere($"tuning {tuning}");
        return false;
    }

    /// <summary>Sets the name, the first note, the fine steps or the ratios of a tuning.</summary>
    internal static void Set(EditState state, int tuning, string? name, int? firstNote, int? fineSteps, string? ratios)
    {
        if (!IsThere(state, tuning) || (name is not null && !EditRun.IsLine(state, "A name", name))) return;
        TrackerTuning t = state.Now.Tunings[tuning - 1];
        if (firstNote is not null && !state.Within("The first note", firstNote.Value, -32768, 32767)) return;
        if (fineSteps is not null && !state.Within("The number of fine steps", fineSteps.Value, 0, 1000)) return;
        if (ratios is not null)
        {
            TuningTable? table = Listed(state, ratios);
            if (table is null) return;
            t = Of(table, t.Name) with { FirstNote = t.FirstNote, FineSteps = t.FineSteps, NoteNames = t.NoteNames };
        }

        if (name is not null) t = t with { Name = name };
        if (firstNote is not null) t = t with { FirstNote = firstNote.Value };
        if (fineSteps is not null) t = t with { FineSteps = fineSteps.Value };
        TrackerTuning[] all = [.. state.Now.Tunings];
        all[tuning - 1] = t;
        state.Now = state.Now with { Tunings = [.. all] };
    }

    /// <summary>Deletes a tuning. Instruments that have it play in twelve steps again; those with a higher one follow.</summary>
    internal static void Delete(EditState state, int tuning)
    {
        if (!IsThere(state, tuning)) return;
        int count = state.Now.Tunings.Length, uses = 0;
        int[] to = new int[count + 1];
        for (int i = 1; i <= count; i++) to[i] = i == tuning ? -1 : i > tuning ? i - 1 : i;
        state.Move("tuning", to);
        List<TrackerTuning> rest = [];
        for (int i = 1; i <= count; i++)
        {
            if (i != tuning) rest.Add(state.Now.Tunings[i - 1]);
        }

        state.Now = state.Now with { Tunings = [.. rest] };
        for (int n = 1; n <= state.Now.Instruments.Length; n++)
        {
            TrackerInstrument i = state.Now.Instruments[n - 1];
            int had = i.Tuning ?? 0;
            if (had < tuning) continue;
            uses += had == tuning ? 1 : 0;
            state.SetInstrument(n, i with { Tuning = had == tuning ? null : had - 1 });
        }

        if (uses > 0) state.StillUsed($"{uses} {(uses == 1 ? "instrument" : "instruments")} had this tuning and {(uses == 1 ? "plays" : "play")} in twelve equal steps now.");
    }
}
