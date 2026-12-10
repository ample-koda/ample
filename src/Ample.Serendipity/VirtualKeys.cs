using System.Globalization;

namespace Ample.Serendipity;

/// <summary>One key of the on-screen keyboard.</summary>
/// <param name="Pitch">The MIDI pitch.</param>
/// <param name="Black">Whether it is a black key.</param>
/// <param name="White">The index of the white key (a black key counts the white key before it).</param>
public sealed record VirtualKey(int Pitch, bool Black, int White);

/// <summary>
/// The maths of the on-screen keyboard (todo K1, the twin of <c>web/lib/virtual-keys.mjs</c>): where the keys are, what a touch height means, how the range moves and
/// zooms, the keys of the computer keyboard, and the notes of a take as beats. No WPF here.
/// </summary>
public static class VirtualKeys
{
    private static readonly string[] Names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    // the computer keys from the first C of the keys shown: the lower row is the white keys, the row above the black keys (as most DAWs do)
    private static readonly (char Key, int Offset)[] ComputerKeys =
    [
        ('A', 0), ('W', 1), ('S', 2), ('E', 3), ('D', 4), ('F', 5), ('T', 6), ('G', 7), ('Y', 8), ('H', 9), ('U', 10), ('J', 11),
        ('K', 12), ('O', 13), ('L', 14), ('P', 15),
    ];

    /// <summary>Whether a pitch is a black key.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <returns>True for C#, D#, F#, G# and A#.</returns>
    public static bool IsBlack(int pitch) => (((pitch % 12) + 12) % 12) is 1 or 3 or 6 or 8 or 10;

    /// <summary>The name of a pitch: C4 is 60.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <returns>The name.</returns>
    public static string PitchName(int pitch) =>
        Names[((pitch % 12) + 12) % 12] + (((int)Math.Floor(pitch / 12.0)) - 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>The keys from <paramref name="first"/> to <paramref name="last"/> (both included) and how many of them are white.</summary>
    /// <param name="first">The first pitch.</param>
    /// <param name="last">The last pitch.</param>
    /// <returns>The keys.</returns>
    public static (IReadOnlyList<VirtualKey> Keys, int Whites) Layout(int first, int last)
    {
        List<VirtualKey> keys = [];
        int white = -1;
        for (int pitch = first; pitch <= last; pitch++)
        {
            bool black = IsBlack(pitch);
            if (!black) white++;
            keys.Add(new VirtualKey(pitch, black, Math.Max(0, white)));
        }

        return (keys, keys.Count(k => !k.Black));
    }

    /// <summary>A keyboard of <paramref name="octaves"/> octaves from the C of <paramref name="octave"/> (C4 is octave 4), inside 0 to 127.</summary>
    /// <param name="octave">The octave.</param>
    /// <param name="octaves">How many octaves.</param>
    /// <returns>The range.</returns>
    public static (int First, int Last) RangeFor(int octave, int octaves)
    {
        int first = Math.Max(0, Math.Min(127 - (octaves * 12), (octave + 1) * 12));
        return (first, Math.Min(127, first + (octaves * 12)));
    }

    /// <summary>A touch at <paramref name="fraction"/> of the key height (0 at the top, 1 at the bottom) is a velocity from 30 to 127; fixed is always 100.</summary>
    /// <param name="fraction">Where the key was hit.</param>
    /// <param name="fixedVelocity">True for the fixed velocity.</param>
    /// <returns>The velocity.</returns>
    public static int VelocityAt(double fraction, bool fixedVelocity = false) =>
        fixedVelocity ? 100 : (int)Math.Round(30 + (97 * Math.Clamp(double.IsFinite(fraction) ? fraction : 0, 0, 1)), MidpointRounding.AwayFromZero);

    /// <summary>The number of white keys from first to last.</summary>
    /// <param name="first">The first pitch.</param>
    /// <param name="last">The last pitch.</param>
    /// <returns>The count.</returns>
    public static int WhiteKeys(int first, int last)
    {
        int n = 0;
        for (int p = first; p <= last; p++)
        {
            if (!IsBlack(p)) n++;
        }

        return n;
    }

    /// <summary>A range for the screen: it begins and ends on a white key, has at least five white keys and at most six octaves, inside 0 to 127.</summary>
    /// <param name="first">The first pitch.</param>
    /// <param name="last">The last pitch.</param>
    /// <returns>The range.</returns>
    public static (int First, int Last) SnapRange(int first, int last)
    {
        int a = Math.Clamp(first, 0, 127), b = Math.Clamp(last, 0, 127);
        if (b < a) (a, b) = (b, a);
        while (IsBlack(a) && a > 0) a--;
        while (IsBlack(b) && b < 127) b++;
        while (IsBlack(b)) b--;
        if (b - a > 72) b = a + 72;
        while (IsBlack(b) && b > a) b--;
        while (WhiteKeys(a, b) < 5 && b < 127) b++;
        while (WhiteKeys(a, b) < 5 && a > 0) a--;
        while (IsBlack(b) && b < 127) b++;
        return (a, b);
    }

    /// <summary>A range moved by <paramref name="delta"/> semitones with the same number of white keys, beginning on a white key, inside 0 to 127.</summary>
    /// <param name="first">The first pitch.</param>
    /// <param name="last">The last pitch.</param>
    /// <param name="delta">The semitones.</param>
    /// <returns>The range.</returns>
    public static (int First, int Last) MoveRange(int first, int last, int delta)
    {
        int whites = WhiteKeys(first, last);
        int a = Math.Clamp(first + delta, 0, 127);
        while (IsBlack(a) && a > 0) a--;
        int b = a, seen = IsBlack(a) ? 0 : 1;
        while (seen < whites && b < 127)
        {
            b++;
            if (!IsBlack(b)) seen++;
        }

        if (seen < whites)
        {
            // not enough room above: move down instead
            while (IsBlack(b) && b > a) b--;
            a = b;
            seen = IsBlack(a) ? 0 : 1;
            while (seen < whites && a > 0)
            {
                a--;
                if (!IsBlack(a)) seen++;
            }
        }

        return (a, b);
    }

    /// <summary>The range with one white key less (or more) at each end, around the same middle; never fewer than five white keys, never more than six octaves.</summary>
    /// <param name="first">The first pitch.</param>
    /// <param name="last">The last pitch.</param>
    /// <param name="more">True for more keys (zoom out).</param>
    /// <returns>The range.</returns>
    public static (int First, int Last) ZoomRange(int first, int last, bool more)
    {
        static int Step(int p, int dir)
        {
            int q = p + dir;
            while (q > 0 && q < 127 && IsBlack(q)) q += dir;
            return Math.Clamp(q, 0, 127);
        }

        int a = first, b = last;
        if (more)
        {
            a = Step(a, -1);
            b = Step(b, 1);
        }
        else if (WhiteKeys(first, last) > 5)
        {
            a = Step(a, 1);
            b = Step(b, -1);
            if (WhiteKeys(a, b) < 5) (a, b) = (first, last);
        }

        return SnapRange(a, b);
    }

    /// <summary>The range with the same first key and <paramref name="octaves"/> octaves (a wider panel shows more), 1 to 6.</summary>
    /// <param name="first">The first pitch.</param>
    /// <param name="octaves">How many octaves.</param>
    /// <returns>The range.</returns>
    public static (int First, int Last) WithOctaves(int first, int octaves) => SnapRange(first, first + (Math.Clamp(octaves, 1, 6) * 12));

    /// <summary>How many octaves fit in a width (about 40 pixels per white key, as the web's dock).</summary>
    /// <param name="width">The width of the keys.</param>
    /// <returns>1 to 6.</returns>
    public static int OctavesFor(double width) => Math.Clamp((int)Math.Round(Math.Floor(Math.Max(0, width) / 40) / 7), 1, 6);

    /// <summary>The pitch a key of the computer keyboard plays: A is the first C of the keys shown, W its C#, and so on up to P.</summary>
    /// <param name="key">The key, as a capital letter.</param>
    /// <param name="first">The first pitch shown.</param>
    /// <returns>The pitch, or null for a key that plays nothing.</returns>
    public static int? ComputerKeyPitch(char key, int first)
    {
        int c = first + ((12 - (((first % 12) + 12) % 12)) % 12);   // the first C at or above the first key
        foreach ((char k, int offset) in ComputerKeys)
        {
            if (k == char.ToUpperInvariant(key)) return c + offset <= 127 ? c + offset : null;
        }

        return null;
    }

    /// <summary>Gets the scales the keyboard can lock to: the semitones above the root (the web's SCALES, in its order).</summary>
    public static IReadOnlyList<(string Name, int[] Steps)> Scales { get; } =
    [
        ("major", [0, 2, 4, 5, 7, 9, 11]), ("minor", [0, 2, 3, 5, 7, 8, 10]), ("harmonic minor", [0, 2, 3, 5, 7, 8, 11]), ("dorian", [0, 2, 3, 5, 7, 9, 10]),
        ("mixolydian", [0, 2, 4, 5, 7, 9, 10]), ("pentatonic", [0, 2, 4, 7, 9]), ("minor pentatonic", [0, 3, 5, 7, 10]), ("blues", [0, 3, 5, 6, 7, 10]),
    ];

    /// <summary>Gets the names of the roots, C to B.</summary>
    public static IReadOnlyList<string> Roots => Names;

    /// <summary>The pitch classes (0 to 11) of a scale on a root, or null for "off" or an unknown scale.</summary>
    /// <param name="root">The root, 0 for C.</param>
    /// <param name="scale">The scale name.</param>
    /// <returns>Twelve flags, true for a note of the scale.</returns>
    public static bool[]? ScaleSet(int root, string? scale)
    {
        int[]? steps = Scales.FirstOrDefault(s => s.Name == scale).Steps;
        if (steps is null) return null;
        bool[] set = new bool[12];
        foreach (int step in steps) set[(((root + step) % 12) + 12) % 12] = true;
        return set;
    }

    /// <summary>A pitch moved to the nearest pitch of the scale (a tie goes down); a pitch that is in the scale stays.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="set">The scale, or null for none.</param>
    /// <returns>The pitch.</returns>
    public static int SnapToScale(int pitch, bool[]? set)
    {
        static int Class(int p) => ((p % 12) + 12) % 12;
        if (set is not { Length: 12 } || !set.Contains(true) || set[Class(pitch)]) return pitch;
        for (int distance = 1; distance < 12; distance++)
        {
            if (set[Class(pitch - distance)]) return Math.Max(0, pitch - distance);
            if (set[Class(pitch + distance)]) return Math.Min(127, pitch + distance);
        }

        return pitch;
    }

    /// <summary>Gets the grids a take can be put on when it is kept (in beats; 0 is off), as the web's Quantize.</summary>
    public static IReadOnlyList<(string Name, double Beats)> Grids { get; } = [("1/4", 1), ("1/8", 0.5), ("1/16", 0.25), ("1/32", 0.125), ("Off", 0)];

    /// <summary>Notes put on a grid: the start rounds to the grid and the length to at least one step of it (0: as played).</summary>
    /// <param name="notes">The notes in beats.</param>
    /// <param name="grid">The grid in beats.</param>
    /// <returns>The notes.</returns>
    public static IReadOnlyList<ToolNote> Quantize(IReadOnlyList<ToolNote> notes, double grid)
    {
        ArgumentNullException.ThrowIfNull(notes);
        if (grid <= 0) return notes;
        double Snap(double beats) => Math.Round(Math.Round(beats / grid, MidpointRounding.AwayFromZero) * grid, 3);
        return [.. notes.Select(n => n with { Start = Snap(n.Start), Length = Math.Max(grid, Snap(n.Length)) }).OrderBy(n => n.Start).ThenBy(n => n.Pitch)];
    }

    /// <summary>How many whole bars a take covers (at least one).</summary>
    /// <param name="notes">The notes in beats.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The bars.</returns>
    public static int TakeBars(IReadOnlyList<ToolNote> notes, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(notes);
        double end = notes.Count == 0 ? 0 : notes.Max(n => n.Start + n.Length);
        return Math.Max(1, (int)Math.Ceiling((end / Math.Max(0.001, beatsPerBar)) - 1e-9));
    }

    /// <summary>The part of a take from bar <paramref name="fromBar"/> (0 based) up to but not including <paramref name="toBar"/>, moved to start at the beginning: a note that
    /// starts before the range is left out, one that runs past its end is shortened (the web's <c>selectRows</c>).</summary>
    /// <param name="notes">The notes in beats.</param>
    /// <param name="fromBar">The first bar.</param>
    /// <param name="toBar">The bar after the last.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The notes and the bars they fill.</returns>
    public static (IReadOnlyList<ToolNote> Notes, int Bars) SelectBars(IReadOnlyList<ToolNote> notes, int fromBar, int toBar, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(notes);
        double bar = Math.Max(0.001, beatsPerBar), from = Math.Max(0, fromBar) * bar, to = Math.Max(fromBar + 1, toBar) * bar;
        List<ToolNote> rows = [.. notes.Where(n => n.Start >= from && n.Start < to)
            .Select(n => n with { Start = Math.Round(n.Start - from, 3), Length = Math.Max(0.001, Math.Min(n.Length, Math.Round(to - n.Start, 3))) })];
        return (rows, Math.Max(1, (int)Math.Round((to - from) / bar)));
    }

    /// <summary>The bar (0 based) under a point at <paramref name="x"/> of <paramref name="width"/> when a strip shows <paramref name="bars"/> bars.</summary>
    /// <param name="x">The point.</param>
    /// <param name="width">The width of the strip.</param>
    /// <param name="bars">The bars shown.</param>
    /// <returns>The bar.</returns>
    public static int BarAt(double x, double width, int bars) => Math.Clamp((int)Math.Floor(x / Math.Max(1, width) * bars), 0, Math.Max(0, bars - 1));
    /// <summary>The notes of a take (seconds from its first note) as clip notes in beats at a tempo, rounded to a thousandth; a held note ends at <paramref name="end"/>.</summary>
    /// <param name="events">Every note on (velocity above 0) and off (0) with its time in seconds.</param>
    /// <param name="tempo">The tempo of the song.</param>
    /// <param name="end">When the take stopped, in seconds.</param>
    /// <returns>The notes, from the first note on.</returns>
    public static IReadOnlyList<ToolNote> TakeNotes(IReadOnlyList<(double Seconds, int Pitch, int Velocity)> events, double tempo, double end)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0) return [];
        double start = events.Where(e => e.Velocity > 0).Select(e => e.Seconds).DefaultIfEmpty(0).Min();
        double framesPerBeat = 60.0 / (tempo > 0 ? tempo : 120) * 1000;   // milliseconds as frames, so FuseRecording pairs the ons and offs
        List<(long Frame, int Pitch, int Velocity)> frames = [.. events.Select(e => ((long)Math.Round((e.Seconds - start) * 1000), e.Pitch, e.Velocity))];
        return Playback.FuseRecording.ToNotes(frames, framesPerBeat, (long)Math.Round((end - start) * 1000));
    }
}
