namespace Ample.Serendipity;

/// <summary>One note as the piano roll edits it: the start in beats from bar 1, the length in beats, the pitch and the velocity.</summary>
/// <param name="Start">The start in beats from bar 1.</param>
/// <param name="Length">The length in beats.</param>
/// <param name="Pitch">The MIDI pitch.</param>
/// <param name="Velocity">The velocity (1 to 127).</param>
public readonly record struct RollItem(double Start, double Length, int Pitch, int Velocity);

/// <summary>
/// The note edits of the piano roll that are not a drag: copy, paste, duplicate, quantize, split, a velocity ramp and the loop bars of a ruler drag (plan/native-studio-gaps.md D1 to
/// D5, after web/lib/lite-roll-model.mjs, lite-gestures.mjs and notes-model.mjs). Pure: no WPF, so the rules are tested. A note never crosses a bar line in the notes text, so
/// every placement keeps a note inside the bar it starts in (shortened at the bar line, as the web pastes).
/// </summary>
public static class RollEdits
{
    /// <summary>The shortest note an edit makes (in beats); a shorter piece is dropped.</summary>
    public const double MinLength = 1.0 / 64;

    /// <summary>Copies notes for the clipboard: their starts become offsets from the earliest one, so a paste can put them anywhere.</summary>
    /// <param name="chosen">The notes.</param>
    /// <returns>The copied notes, in time order (empty for none).</returns>
    public static List<RollItem> Copy(IEnumerable<RollItem> chosen)
    {
        List<RollItem> list = [.. (chosen ?? []).OrderBy(n => n.Start).ThenBy(n => n.Pitch)];
        if (list.Count == 0) return list;
        double first = list[0].Start;
        return [.. list.Select(n => n with { Start = R(n.Start - first) })];
    }

    /// <summary>Places copied notes with their first start at a beat: each lands in the bar it starts in and is shortened at the bar line; a note that would start before
    /// bar 1 or be shorter than <see cref="MinLength"/> is left out.</summary>
    /// <param name="copied">The notes of <see cref="Copy"/>.</param>
    /// <param name="at">Where the first one starts (beats from bar 1).</param>
    /// <param name="beatsPerBar">The beats in a bar.</param>
    /// <returns>The placed notes.</returns>
    public static List<RollItem> Place(IEnumerable<RollItem> copied, double at, double beatsPerBar)
    {
        List<RollItem> placed = [];
        foreach (RollItem n in copied ?? [])
        {
            double start = R(at + n.Start);
            if (start < -1e-9) continue;
            start = Math.Max(0, start);
            double length = R(Math.Min(n.Length, BarEnd(start, beatsPerBar) - start));
            if (length < MinLength) continue;
            placed.Add(n with { Start = start, Length = length });
        }

        return placed;
    }

    /// <summary>The place of a duplicate: right after the selection (its last end), as the web's Ctrl+B does.</summary>
    /// <param name="chosen">The selected notes.</param>
    /// <returns>The beat where the copy starts, or null for no notes.</returns>
    public static double? DuplicateAt(IReadOnlyCollection<RollItem> chosen) => chosen is { Count: > 0 } ? R(chosen.Max(n => n.Start + n.Length)) : null;

    /// <summary>
    /// Quantizes one note: its start moves towards the nearest grid line by a strength (1: onto it, 0.5: half way). A start that would land in the next bar moves to the start of
    /// that bar; the length is kept, shortened at the bar line. Quantizing at full strength twice gives the same note as once.
    /// </summary>
    /// <param name="note">The note.</param>
    /// <param name="grid">The grid step in beats.</param>
    /// <param name="strength">How far it moves (0 to 1).</param>
    /// <param name="beatsPerBar">The beats in a bar.</param>
    /// <returns>The quantized note.</returns>
    public static RollItem Quantize(RollItem note, double grid, double strength, double beatsPerBar)
    {
        if (!(grid > 0) || !double.IsFinite(grid)) return note;
        double s = Math.Clamp(double.IsFinite(strength) ? strength : 1, 0, 1);
        double target = Math.Round(note.Start / grid) * grid;
        double start = R(Math.Max(0, note.Start + ((target - note.Start) * s)));
        double barOfNote = Math.Floor((note.Start + 1e-9) / beatsPerBar), barOfStart = Math.Floor((start + 1e-9) / beatsPerBar);
        if (barOfStart > barOfNote) start = R(barOfStart * beatsPerBar);   // onto the next bar line: the note goes into that bar
        else if (barOfStart < barOfNote) start = R(barOfNote * beatsPerBar);
        double length = R(Math.Max(MinLength, Math.Min(note.Length, BarEnd(start, beatsPerBar) - start)));
        return note with { Start = start, Length = length };
    }

    /// <summary>Removes notes that landed on the same start and pitch as an earlier one (the first wins), as the web does after a quantize.</summary>
    /// <param name="notes">The notes.</param>
    /// <returns>The notes without such doubles.</returns>
    public static List<RollItem> WithoutDoubles(IEnumerable<RollItem> notes)
    {
        HashSet<(double, int)> seen = [];
        return [.. (notes ?? []).Where(n => seen.Add((R(n.Start), n.Pitch)))];
    }

    /// <summary>Splits a note in two at a beat: the first part ends there, the second starts there with the same pitch and velocity. Null when the beat is not inside the
    /// note or a part would be shorter than <see cref="MinLength"/>.</summary>
    /// <param name="note">The note.</param>
    /// <param name="at">The beat to cut at.</param>
    /// <returns>The two parts, or null.</returns>
    public static (RollItem First, RollItem Second)? Split(RollItem note, double at)
    {
        double cut = R(at), end = R(note.Start + note.Length);
        if (cut - note.Start < MinLength - 1e-9 || end - cut < MinLength - 1e-9) return null;
        return (note with { Length = R(cut - note.Start) }, note with { Start = cut, Length = R(end - cut) });
    }

    /// <summary>The velocities along a ramp from (beat A, velocity A) to (beat B, velocity B) for the notes that start between them (web velocityRamp).</summary>
    /// <param name="starts">The starts of the notes (beats), by their index.</param>
    /// <param name="beatA">One end of the ramp.</param>
    /// <param name="velocityA">Its velocity.</param>
    /// <param name="beatB">The other end.</param>
    /// <param name="velocityB">Its velocity.</param>
    /// <returns>The new velocity by index of the notes that start inside the ramp.</returns>
    public static Dictionary<int, int> Ramp(IReadOnlyList<double> starts, double beatA, int velocityA, double beatB, int velocityB)
    {
        (double t0, int v0, double t1, int v1) = beatA <= beatB ? (beatA, velocityA, beatB, velocityB) : (beatB, velocityB, beatA, velocityA);
        Dictionary<int, int> result = [];
        for (int i = 0; i < (starts?.Count ?? 0); i++)
        {
            double at = starts![i];
            if (at < t0 - 1e-9 || at > t1 + 1e-9) continue;
            double f = t1 - t0 < 1e-9 ? 1 : (at - t0) / (t1 - t0);
            result[i] = Math.Clamp((int)Math.Round(v0 + ((v1 - v0) * f)), 1, 127);
        }

        return result;
    }

    /// <summary>The bars of a drag on the ruler (beats from bar 1): every bar the drag touches, at least one.</summary>
    /// <param name="beatA">Where the drag began.</param>
    /// <param name="beatB">Where it is now.</param>
    /// <param name="beatsPerBar">The beats in a bar.</param>
    /// <returns>The loop range in bars (1-based, inclusive).</returns>
    public static LoopRange LoopBars(double beatA, double beatB, double beatsPerBar)
    {
        double low = Math.Max(0, Math.Min(beatA, beatB)), high = Math.Max(0, Math.Max(beatA, beatB));
        int first = (int)Math.Floor((low + 1e-9) / beatsPerBar) + 1;
        int last = Math.Max(first, (int)Math.Ceiling((high - 1e-9) / beatsPerBar));
        return LoopRange.Of(first, last);
    }

    private static double BarEnd(double start, double beatsPerBar) => (Math.Floor((start + 1e-9) / beatsPerBar) + 1) * beatsPerBar;

    private static double R(double value) => Math.Round(value, 6);
}
