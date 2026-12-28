// After OpenMPT soundlib/tuning.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Playing;

/// <summary>What a tuning makes of a note.</summary>
internal static class TuningRatios
{
    /// <summary>The lowest note that a tuning of OpenMPT has, seen from C-5, and how many it has.</summary>
    internal const int Lowest = -64;
    internal const int Notes = 128;

    /// <summary>The ratio of a note in a tuning (0 is C-5) with fine steps above it.</summary>
    internal static double Of(TrackerTuning tuning, int note, int fine)
    {
        int whole = tuning.FineSteps + 1, steps = (int)Math.Floor((double)fine / whole), rest = fine - steps * whole;
        double ratio = Plain(tuning, note + steps);
        if (rest == 0) return ratio;
        double step = Plain(tuning, note + steps + 1) / ratio;
        return step > 0 && double.IsFinite(step) ? ratio * Logs.Pow(step, (double)rest / whole) : ratio;
    }

    /// <summary>The ratio of a note. A free tuning has 1 outside its list; the others go on for ever.</summary>
    internal static double Plain(TrackerTuning tuning, int note)
    {
        // equal steps have no list of ratios in a file
        if (tuning.Kind == TuningKind.Geometric && tuning.GroupSize > 0 && tuning.GroupRatio > 0)
        {
            return Logs.Pow(tuning.GroupRatio, (double)note / tuning.GroupSize);
        }

        int at = note - tuning.FirstNote, count = tuning.Ratios.Length;
        double ratio = 1;
        if (at < 0 || at >= count)
        {
            if (!Repeats(tuning)) return 1;
            int groups = (int)Math.Floor((double)at / tuning.GroupSize);
            at -= groups * tuning.GroupSize;
            for (int i = 0; i < groups; i++) ratio *= tuning.GroupRatio;
            for (int i = 0; i < -groups; i++) ratio /= tuning.GroupRatio;
        }

        double found = tuning.Ratios[at] * ratio;
        return found > 0 ? found : 1;
    }

    private static bool Repeats(TrackerTuning tuning) => tuning.Kind == TuningKind.GroupGeometric && tuning.GroupSize > 0
        && tuning.GroupSize <= tuning.Ratios.Length && tuning.GroupRatio > 0;

    /// <summary>The same tuning for a file. OpenMPT knows no note below the first one of a tuning, so one that starts higher is told from
    /// <see cref="Lowest"/> on.</summary>
    internal static TrackerTuning FromLowest(TrackerTuning tuning)
    {
        if (tuning.FirstNote <= -60) return tuning;
        if (tuning.Kind == TuningKind.Geometric) return tuning with { FirstNote = Lowest };
        if (!Repeats(tuning)) return tuning;
        List<double> ratios = [];
        for (int i = 0; i < tuning.GroupSize; i++) ratios.Add((float)Plain(tuning, Lowest + i));
        return tuning with { FirstNote = Lowest, Ratios = [.. ratios] };
    }

    /// <summary>A tuning that a file ends somewhere: when notes of a pattern lie outside, it becomes a free one with the notes that it has.</summary>
    internal static TrackerTuning Within(TrackerTuning tuning, int notes)
    {
        int last = tuning.FirstNote + notes - 1;
        if (tuning.Kind == TuningKind.General || notes < 1 || (tuning.FirstNote <= -60 && last >= 59)) return tuning;
        int from = Math.Max(tuning.FirstNote, Lowest * 2), until = Math.Min(last, Lowest + Notes * 2);
        List<double> ratios = [];
        List<TuningName> names = [];
        for (int note = from; note <= until; note++)
        {
            ratios.Add((float)Plain(tuning, note));
            foreach (TuningName name in tuning.NoteNames)
            {
                if (tuning.GroupSize > 0 && (note - name.Index) % tuning.GroupSize == 0) names.Add(name with { Index = note });
            }
        }

        return new TrackerTuning(tuning.Name, TuningKind.General, from, [.. ratios], 0, 0, tuning.FineSteps, [.. names]);
    }
}
