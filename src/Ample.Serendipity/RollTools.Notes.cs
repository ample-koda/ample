using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A note of the roll and whether it is chosen: what the note tools take and give back.</summary>
/// <param name="Note">The note.</param>
/// <param name="Selected">Whether it is selected.</param>
/// <param name="Source">The place of the note it comes from in the list the tool was given, or -1: the roll keeps the note it had for the first one that comes from it.</param>
public readonly record struct RollPick(RollItem Note, bool Selected, int Source = -1);

/// <summary>How the pieces of a chop are shaped.</summary>
/// <param name="Division">A name of <see cref="RollTools.ChopDivisions"/>.</param>
/// <param name="GatePercent">How much of each piece sounds, 1 to 100.</param>
/// <param name="Ramp">flat, rising, falling or humanised.</param>
/// <param name="Seed">The seed of the humanised ramp.</param>
public sealed record ChopOptions(string Division = "1/8", int GatePercent = 100, string Ramp = "flat", int Seed = 1);

/// <summary>How a strum is made.</summary>
/// <param name="Direction">down, up or alternate.</param>
/// <param name="Curve">even, slow-then-fast, fast-then-slow, guitar or harp.</param>
/// <param name="Span">The beats the strum takes.</param>
/// <param name="AccentPercent">How far the velocity fades along the strum.</param>
/// <param name="KeepEnds">Whether each note still ends where it did.</param>
public sealed record StrumOptions(string Direction = "down", string Curve = "even", double Span = 0.25, int AccentPercent = 20, bool KeepEnds = true);

/// <summary>
/// The note tools of the roll that rewrite notes that are there: legato, glue, chop and strum (the twins of web/lib/roll-tools.mjs, chop.mjs and strum.mjs, in beats). They take
/// every note with its selection and give the whole list back; they work on the selected notes, or on all when none is selected. A note of tied pieces stays whole.
/// </summary>
public static partial class RollTools
{
    /// <summary>The divisions of a chop, as on the web.</summary>
    public static IReadOnlyList<string> ChopDivisions { get; } = ["1/2", "1/4", "1/8", "1/16", "1/32", "1/4t", "1/8t", "1/16t"];

    /// <summary>The curves of a strum, as on the web.</summary>
    public static IReadOnlyList<string> StrumCurves { get; } = ["even", "slow-then-fast", "fast-then-slow", "guitar", "harp"];

    /// <summary>The directions of a strum, as on the web.</summary>
    public static IReadOnlyList<string> StrumDirections { get; } = ["down", "up", "alternate"];

    private static readonly Dictionary<string, int> ChopCounts = new(StringComparer.Ordinal)
    {
        ["1/2"] = 2,
        ["1/4"] = 4,
        ["1/8"] = 8,
        ["1/16"] = 16,
        ["1/32"] = 32,
        ["1/4t"] = 3,
        ["1/8t"] = 6,
        ["1/16t"] = 12,
    };

    private static double Six(double value) => Math.Round(value, 6);

    // the notes the tool works on: the selected ones, or all when none is selected
    private static IReadOnlyList<RollPick> Numbered(IReadOnlyList<RollPick> all) => [.. all.Select((p, i) => p with { Source = i })];

    private static bool[] Targets(IReadOnlyList<RollPick> all)
    {
        bool any = all.Any(p => p.Selected);
        return [.. all.Select(p => !any || p.Selected)];
    }

    /// <summary>Extends each note to the start of the next one that starts later (a line that is played smoothly). The last note stays as it is.</summary>
    /// <param name="all">Every note of the clip.</param>
    /// <param name="clipEnd">Where the clip ends: no note is made to reach beyond it.</param>
    /// <returns>Every note, the ones that changed with a new length.</returns>
    public static IReadOnlyList<RollPick> Legato(IReadOnlyList<RollPick> all, double clipEnd)
    {
        ArgumentNullException.ThrowIfNull(all);
        all = Numbered(all);
        bool[] on = Targets(all);
        List<int> order = [.. Enumerable.Range(0, all.Count).Where(i => on[i]).OrderBy(i => all[i].Note.Start).ThenBy(i => all[i].Note.Pitch)];
        List<RollPick> result = [.. all];
        foreach (int i in order)
        {
            RollItem n = all[i].Note;
            double? next = order.Select(j => all[j].Note.Start).Where(s => s > n.Start + 1e-6).Select(s => (double?)s).FirstOrDefault();
            if (next is not { } to || to > clipEnd + 1e-6) continue;
            (double start, double length) = RollTies.Settle(n.Start, to - n.Start);
            if (Math.Abs(length - n.Length) < 1e-9) continue;
            result[i] = all[i] with { Note = n with { Start = start, Length = length } };
        }

        return result;
    }

    /// <summary>A soft note just before each note, as a drummer plays it (a flam). A note at the very start of the clip has no room for one.</summary>
    /// <param name="all">Every note of the clip.</param>
    /// <param name="lead">How many beats before the note.</param>
    /// <param name="percent">How hard it sounds, in percent of the note.</param>
    /// <returns>Every note and the new ones; a note of the same pitch that still sounds there ends earlier.</returns>
    public static IReadOnlyList<RollPick> Flam(IReadOnlyList<RollPick> all, double lead = 0.0625, int percent = 60)
    {
        ArgumentNullException.ThrowIfNull(all);
        all = Numbered(all);
        bool[] on = Targets(all);
        List<RollPick> result = [.. all];
        for (int i = 0; i < all.Count; i++)
        {
            RollItem n = all[i].Note;
            double from = n.Start - lead;
            bool soft = n.Length <= lead + 1e-6 && all.Any(p => p.Note.Pitch == n.Pitch && Math.Abs(p.Note.Start - n.Start - lead) < 1e-6);   // it is the one before a note
            if (!on[i] || soft || from < -1e-9 || all.Any(p => p.Note.Pitch == n.Pitch && Math.Abs(p.Note.Start - from) < lead - 1e-6)) continue;
            for (int k = 0; k < all.Count; k++)
            {
                RollItem before = result[k].Note;
                if (before.Pitch == n.Pitch && before.Start < from - 1e-9 && before.Start + before.Length > from + 1e-9)
                {
                    result[k] = result[k] with { Note = before with { Length = Math.Round(from - before.Start, 6) } };
                }
            }

            (double start, double length) = RollTies.Settle(from, lead);
            int velocity = Math.Clamp((int)Math.Round(n.Velocity * percent / 100.0, MidpointRounding.AwayFromZero), 1, 127);
            result.Add(new RollPick(new RollItem(start, length, n.Pitch, velocity, Voice: n.Voice), all[i].Selected));
        }

        return result;
    }

    /// <summary>Puts notes on the nearest tone of a scale. Two notes of a chord that come on the same tone become one.</summary>
    /// <param name="all">Every note of the clip.</param>
    /// <param name="scale">The scale.</param>
    /// <returns>Every note.</returns>
    public static IReadOnlyList<RollPick> InScale(IReadOnlyList<RollPick> all, RollScale scale)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(scale);
        all = Numbered(all);
        bool[] on = Targets(all);
        HashSet<(double, int)> there = [.. all.Where((p, i) => !on[i] || scale.Has(p.Note.Pitch)).Select(p => (Math.Round(p.Note.Start, 6), p.Note.Pitch))];
        List<RollPick> result = [];
        for (int i = 0; i < all.Count; i++)
        {
            RollItem n = all[i].Note;
            int to = on[i] ? scale.Nearest(n.Pitch) : n.Pitch;
            if (to == n.Pitch) result.Add(all[i]);
            else if (there.Add((Math.Round(n.Start, 6), to))) result.Add(all[i] with { Note = n with { Pitch = to } });
        }

        return result;
    }

    /// <summary>Joins notes of one pitch that touch (one ends where the next starts) into one note. The first keeps its velocity and marks. A note of tied pieces is not joined.</summary>
    /// <param name="all">Every note of the clip.</param>
    /// <returns>Every note; a joined run is one note, in the place of its first.</returns>
    public static IReadOnlyList<RollPick> Glue(IReadOnlyList<RollPick> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        all = Numbered(all);
        bool[] on = Targets(all);
        HashSet<int> gone = [];
        Dictionary<int, RollPick> grown = [];
        foreach (IGrouping<int, int> pitch in Enumerable.Range(0, all.Count).Where(i => on[i] && !all[i].Note.Tied).GroupBy(i => all[i].Note.Pitch))
        {
            List<int> list = [.. pitch.OrderBy(i => all[i].Note.Start)];
            int head = list[0];
            double end = all[head].Note.Start + all[head].Note.Length;
            foreach (int i in list.Skip(1))
            {
                RollItem n = all[i].Note;
                if (Math.Abs(n.Start - end) < 1e-6)
                {
                    gone.Add(i);
                    end = Six(n.Start + n.Length);
                    RollItem first = grown.TryGetValue(head, out RollPick g) ? g.Note : all[head].Note;
                    (double start, double length) = RollTies.Settle(first.Start, end - first.Start);
                    grown[head] = all[head] with { Note = first with { Start = start, Length = length }, Selected = all[head].Selected };
                    continue;
                }

                head = i;
                end = Six(n.Start + n.Length);
            }
        }

        List<RollPick> result = [];
        for (int i = 0; i < all.Count; i++)
        {
            if (gone.Contains(i)) continue;
            result.Add(grown.TryGetValue(i, out RollPick g) ? g : all[i]);
        }

        return result;
    }

    private static int RampVelocity(int basis, int i, int count, string ramp, int seed)
    {
        if (count <= 1) return basis;
        double t = i / (double)(count - 1);
        double v = ramp switch
        {
            "rising" => basis * (0.5 + (0.5 * t)),
            "falling" => basis * (1 - (0.5 * t)),
            "humanised" => basis * (0.8 + (SeededRandom(seed + i) * 0.4)),
            _ => basis,
        };
        return Math.Clamp((int)Math.Round(v, MidpointRounding.AwayFromZero), 1, 127);
    }

    /// <summary>Cuts each note into equal pieces (a roll of a hi-hat). The pieces always add up to the note. A note of tied pieces stays whole.</summary>
    /// <param name="all">Every note of the clip.</param>
    /// <param name="options">How it is cut.</param>
    /// <returns>Every note; the pieces take the place of the note and are selected as it was.</returns>
    public static IReadOnlyList<RollPick> Chop(IReadOnlyList<RollPick> all, ChopOptions options)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(options);
        all = Numbered(all);
        bool[] on = Targets(all);
        if (!ChopCounts.TryGetValue(options.Division, out int count)) return [.. all];
        double gate = Math.Clamp(options.GatePercent, 1, 100) / 100.0;
        List<RollPick> result = [];
        for (int index = 0; index < all.Count; index++)
        {
            RollPick pick = all[index];
            RollItem n = pick.Note;
            if (!on[index] || n.Tied || n.Length / count < 1e-4)
            {
                result.Add(pick);
                continue;
            }

            for (int i = 0; i < count; i++)
            {
                double from = Six(n.Start + (n.Length * i / count)), to = Six(n.Start + (n.Length * (i + 1) / count));
                double length = Math.Max(1e-4, Six((to - from) * gate));
                long offset = (long)Math.Round((from - n.Start) * 1_000_000), micro = (long)Math.Round(length * 1_000_000);
                result.Add(pick with { Note = n with { Start = from, Length = length, Velocity = RampVelocity(n.Velocity, i, count, options.Ramp, options.Seed), Marks = NoteCurveParts.CutExt(n.Marks, offset, micro) } });
            }
        }

        return result;
    }

    private static double CurveAt(string curve, double t) => curve switch
    {
        "slow-then-fast" => t * t,
        "fast-then-slow" => 1 - ((1 - t) * (1 - t)),
        "guitar" => Math.Pow(t, 1.6),
        "harp" => Math.Sin(t * Math.PI / 2),
        _ => t,
    };

    /// <summary>Staggers the starts of notes that begin together (a chord) over a short span, following a curve, and fades the velocity along the strum.</summary>
    /// <param name="all">Every note of the clip.</param>
    /// <param name="options">How it is strummed.</param>
    /// <param name="tolerance">How far apart in beats the starts of one chord may be.</param>
    /// <returns>Every note; the ones of a chord with new starts, lengths and velocities.</returns>
    public static IReadOnlyList<RollPick> Strum(IReadOnlyList<RollPick> all, StrumOptions options, double tolerance = 0.125)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(options);
        all = Numbered(all);
        bool[] on = Targets(all);
        List<List<int>> groups = [];
        foreach (int i in Enumerable.Range(0, all.Count).Where(i => on[i]).OrderBy(i => all[i].Note.Start))
        {
            if (groups.Count > 0 && all[i].Note.Start - all[groups[^1][0]].Note.Start <= tolerance + 1e-9) groups[^1].Add(i);
            else groups.Add([i]);
        }

        List<RollPick> result = [.. all];
        double span = double.IsFinite(options.Span) && options.Span > 0 ? options.Span : 0.25;
        for (int g = 0; g < groups.Count; g++)
        {
            List<int> group = groups[g];
            if (group.Count < 2) continue;
            List<int> ordered = [.. group.OrderBy(i => all[i].Note.Pitch)];
            bool reversed = options.Direction == "down" || (options.Direction == "alternate" && g % 2 == 0);
            if (reversed) ordered.Reverse();
            for (int k = 0; k < ordered.Count; k++)
            {
                RollItem n = all[ordered[k]].Note;
                double t = CurveAt(options.Curve, k / (double)(ordered.Count - 1));
                (double start, double length) = RollTies.Settle(n.Start + (t * span), options.KeepEnds ? Math.Max(1e-4, n.Start + n.Length - (n.Start + (t * span))) : n.Length);
                int velocity = Math.Clamp((int)Math.Round(n.Velocity * (k == 0 ? 1 : 1 - (options.AccentPercent / 100.0 * t)), MidpointRounding.AwayFromZero), 1, 127);
                result[ordered[k]] = all[ordered[k]] with { Note = n with { Start = start, Length = length, Velocity = velocity } };
            }
        }

        return result;
    }
}
