using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A note of a melody: its MIDI pitch, where it starts and how long it is (beats), and its own velocity or null.</summary>
/// <param name="Midi">The MIDI pitch.</param>
/// <param name="At">The start in beats from the start of the clip.</param>
/// <param name="Length">The length in beats.</param>
/// <param name="Velocity">The velocity written on the note, or null.</param>
public sealed record MelodyNote(int Midi, double At, double Length, int? Velocity);

/// <summary>A dynamics word of a melody (pp p mp mf f ff, &lt; or &gt;) at a beat; it takes no time.</summary>
/// <param name="At">The beat.</param>
/// <param name="Text">The word.</param>
public sealed record MelodyMark(double At, string Text);

/// <summary>A melody read from its text: the notes, the marks, the beats it lasts and the rest at its end; <see cref="Problem"/> says why it could not be read.</summary>
/// <param name="Notes">The notes.</param>
/// <param name="Marks">The marks.</param>
/// <param name="Total">The beats the text lasts.</param>
/// <param name="TrailingRest">The rest after the last note.</param>
/// <param name="Problem">The first word that is not understood, or empty.</param>
public sealed record Melody(IReadOnlyList<MelodyNote> Notes, IReadOnlyList<MelodyMark> Marks, double Total, double TrailingRest, string Problem)
{
    /// <summary>Gets whether every word was understood (the editor only changes such a text).</summary>
    public bool Ok => Problem.Length == 0;
}

/// <summary>A chord of a chords line: its root (C, F#, Bb), the quality as written (m, 7, maj7) and a bass note, or the word as it was when it is not understood.</summary>
/// <param name="Root">The root.</param>
/// <param name="Quality">The quality suffix.</param>
/// <param name="Bass">The bass note after a slash, or empty.</param>
/// <param name="Raw">The word as written when it is not understood, else null.</param>
public sealed record ChordWord(string Root, string Quality, string Bass, string? Raw = null)
{
    /// <summary>Gets the chord as it is written.</summary>
    public string Name => Raw ?? Root + Quality + (Bass.Length > 0 ? "/" + Bass : string.Empty);
}

/// <summary>
/// The text of a midi-clip <c>melody</c> and <c>chords</c> line as a model an editor can change, and back to text (plan/native-studio-gaps.md I3): the native twin of
/// web/lib/melody-model.mjs. Pure. melody: a note name with octave, length in beats and an optional velocity (c4:1:60), r:2 a rest, pp..ff and &lt; &gt; dynamics;
/// chords: one name per bar (Am F G7), C/E puts E lowest, Am.F shares a bar.
/// </summary>
public static partial class MelodyText
{
    /// <summary>The velocity of a note without one and without a marker before it.</summary>
    public const int DefaultVelocity = 96;

    /// <summary>The levels of the dynamics words.</summary>
    public static readonly IReadOnlyDictionary<string, int> Levels = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["pp"] = 32,
        ["p"] = 48,
        ["mp"] = 64,
        ["mf"] = 80,
        ["f"] = 96,
        ["ff"] = 112,
    };

    /// <summary>The qualities a person picks from (suffix, label), as in the web editor.</summary>
    public static readonly IReadOnlyList<(string Suffix, string Label)> QualityChoices =
    [
        (string.Empty, "major"), ("m", "minor"), ("7", "7"), ("maj7", "maj7"), ("m7", "m7"), ("sus2", "sus2"), ("sus4", "sus4"), ("dim", "dim"), ("aug", "aug"),
        ("6", "6"), ("9", "9"), ("add9", "add9"), ("5", "power"),
    ];

    /// <summary>The roots a person picks from.</summary>
    public static readonly IReadOnlyList<string> Roots = ["C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"];

    private static readonly string[] SharpNames = ["c", "c#", "d", "d#", "e", "f", "f#", "g", "g#", "a", "a#", "b"];

    private static readonly Dictionary<string, string> Qualities = new(StringComparer.Ordinal)
    {
        [string.Empty] = "major",
        ["maj"] = "major",
        ["M"] = "major",
        ["m"] = "minor",
        ["min"] = "minor",
        ["-"] = "minor",
        ["dim"] = "dim",
        ["aug"] = "aug",
        ["+"] = "aug",
        ["sus2"] = "sus2",
        ["sus4"] = "sus4",
        ["sus"] = "sus4",
        ["7"] = "dom7",
        ["maj7"] = "maj7",
        ["M7"] = "maj7",
        ["m7"] = "min7",
        ["min7"] = "min7",
        ["m7b5"] = "min7b5",
        ["dim7"] = "dim7",
        ["6"] = "maj6",
        ["m6"] = "min6",
        ["9"] = "dom9",
        ["maj9"] = "maj9",
        ["m9"] = "min9",
        ["add9"] = "add9",
        ["7sus4"] = "7sus4",
        ["5"] = "power5",
        ["mMaj7"] = "minMaj7",
        ["11"] = "dom11",
        ["13"] = "dom13",
    };

    /// <summary>The MIDI number of a note name (c4 is 60, f#3, bb2), or null.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The pitch, or null.</returns>
    public static int? MidiOf(string name)
    {
        Match m = SafeRegex.Match(NoteName(), (name ?? string.Empty).Trim());
        if (!m.Success || !int.TryParse(m.Groups[3].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int octave) || octave is < -1 or > 9) return null;

        // cb4 is a semitone under c4 and b#4 one above b4, also over the line of the octave, as the engine plays them
        int step = m.Groups[2].Value switch { "#" => 1, "b" => -1, _ => 0 };
        int midi = (12 * (octave + 1)) + PitchClass(m.Groups[1].Value) + step;
        return midi is >= 0 and <= 127 ? midi : null;
    }

    /// <summary>The note name of a MIDI number, with sharps (61 is c#4).</summary>
    /// <param name="midi">The pitch.</param>
    /// <returns>The name.</returns>
    public static string NameOf(int midi) => SharpNames[((midi % 12) + 12) % 12] + ((int)Math.Floor(midi / 12.0) - 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>A number as short text: at most six decimals, no trailing zeros.</summary>
    /// <param name="n">The number.</param>
    /// <returns>The text.</returns>
    public static string Short(double n) => WebRounding.HalfUp(n, 6).ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>Reads a melody text (with or without its quotes).</summary>
    /// <param name="text">The text.</param>
    /// <param name="ample">The version of the song: a lone | is a bar line without time from ample 4, a rest of one beat before.</param>
    /// <returns>The melody; a word that is not understood gives a <see cref="Melody.Problem"/>.</returns>
    public static Melody ParseMelody(string? text, int ample = AmpleVersions.Current)
    {
        string body = Unquote(text);
        List<MelodyNote> notes = [];
        List<MelodyMark> marks = [];
        string problem = string.Empty;
        double at = 0, trailing = 0;
        foreach (string word in body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            Match note = SafeRegex.Match(NoteWord(), word), rest = SafeRegex.Match(RestWord(), word);
            if (note.Success && MidiOf(note.Groups[1].Value + note.Groups[2].Value + note.Groups[3].Value) is { } midi
                && Number(note.Groups[4], 1) is { } length && (!note.Groups[5].Success || Velocity(note.Groups[5].Value) is not null))
            {
                notes.Add(new MelodyNote(midi, at, length, note.Groups[5].Success ? Velocity(note.Groups[5].Value) : null));
                at += length;
                trailing = 0;
            }
            else if (rest.Success && Number(rest.Groups[1], 1) is { } restLength)
            {
                at += restLength;
                trailing += restLength;
            }
            else if (SafeRegex.IsMatch(MarkWord(), word))
            {
                marks.Add(new MelodyMark(at, word.ToLowerInvariant()));
            }
            else if (ClipShorthand.WordKind(word, ample < AmpleVersions.BarLineFrom) == ClipShorthand.MelodyWordKind.BarLine)
            {
                // a bar line takes no time (ample 4, the one reading is ClipShorthand.WordKind); the editor does not keep it when it writes the melody again
            }
            else if (word == "|")
            {
                // ample 3 and older: a rest of one beat, written back as r:1
                at += 1;
                trailing += 1;
            }
            else if (problem.Length == 0)
            {
                problem = $"\"{word}\" is not a note, a rest or a dynamics marker";
            }
        }

        return new Melody(notes, marks, at, trailing, problem);
    }

    /// <summary>The velocity a note sounds with: its own, else the level of the last marker word before it, else 96.</summary>
    /// <param name="note">The note.</param>
    /// <param name="marks">The marks.</param>
    /// <returns>The velocity.</returns>
    public static int EffectiveVelocity(MelodyNote note, IEnumerable<MelodyMark> marks)
    {
        ArgumentNullException.ThrowIfNull(note);
        if (note.Velocity is { } own) return own;
        int v = DefaultVelocity;
        foreach (MelodyMark m in (marks ?? []).OrderBy(m => m.At))
        {
            if (m.At <= note.At + 1e-9 && Levels.TryGetValue(m.Text, out int level)) v = level;
        }

        return v;
    }

    /// <summary>The text of a melody: the notes in order, rests for the gaps, marker words before the first note at or after them, and the closing rest when there was one.</summary>
    /// <param name="notes">The notes.</param>
    /// <param name="marks">The marks.</param>
    /// <param name="trailingRest">The rest after the last note.</param>
    /// <returns>The text (without quotes).</returns>
    public static string Melody(IEnumerable<MelodyNote> notes, IEnumerable<MelodyMark>? marks = null, double trailingRest = 0)
    {
        List<MelodyNote> sorted = [.. (notes ?? []).OrderBy(n => n.At).ThenBy(n => n.Midi)];
        List<MelodyMark> ms = [.. (marks ?? []).OrderBy(m => m.At)];
        List<string> output = [];
        double at = 0;
        int mi = 0;
        foreach (MelodyNote n in sorted)
        {
            while (mi < ms.Count && ms[mi].At <= n.At + 1e-9)
            {
                if (ms[mi].At > at + 1e-9)
                {
                    output.Add("r:" + Short(ms[mi].At - at));
                    at = ms[mi].At;
                }

                output.Add(ms[mi].Text);
                mi++;
            }

            if (n.At > at + 1e-9) output.Add("r:" + Short(n.At - at));
            output.Add(NameOf(n.Midi) + ":" + Short(n.Length) + (n.Velocity is { } v ? ":" + v.ToString(CultureInfo.InvariantCulture) : string.Empty));
            at = n.At + n.Length;
        }

        for (; mi < ms.Count; mi++) output.Add(ms[mi].Text);
        if (trailingRest > 0) output.Add("r:" + Short(trailingRest));
        return string.Join(' ', output);
    }

    /// <summary>Whether a note from <paramref name="at"/> for <paramref name="length"/> beats would overlap a note of the list (<paramref name="except"/> does not count).</summary>
    /// <param name="notes">The notes.</param>
    /// <param name="at">The start.</param>
    /// <param name="length">The length.</param>
    /// <param name="except">A note to leave out (the one being moved), or null.</param>
    /// <returns>True when it would.</returns>
    public static bool Overlaps(IEnumerable<MelodyNote> notes, double at, double length, MelodyNote? except = null) =>
        (notes ?? []).Any(n => !ReferenceEquals(n, except) && at < n.At + n.Length - 1e-9 && at + length > n.At + 1e-9);

    /// <summary>The longest a note can be from <paramref name="at"/> before the next note starts (up to <paramref name="limit"/> beats).</summary>
    /// <param name="notes">The notes.</param>
    /// <param name="at">The start.</param>
    /// <param name="limit">The most.</param>
    /// <param name="except">A note to leave out, or null.</param>
    /// <returns>The beats.</returns>
    public static double Room(IEnumerable<MelodyNote> notes, double at, double limit, MelodyNote? except = null)
    {
        double end = limit;
        foreach (MelodyNote n in notes ?? [])
        {
            if (!ReferenceEquals(n, except) && n.At >= at - 1e-9 && n.At < end) end = Math.Max(at, n.At);
        }

        return end - at;
    }

    /// <summary>Reads one chord word; a word that is not understood is kept as it is (<see cref="ChordWord.Raw"/>).</summary>
    /// <param name="word">The word.</param>
    /// <returns>The chord.</returns>
    public static ChordWord ParseChord(string word)
    {
        Match m = SafeRegex.Match(ChordName(), word ?? string.Empty);
        if (!m.Success || !Qualities.ContainsKey(m.Groups[3].Value)) return new ChordWord(string.Empty, string.Empty, string.Empty, word ?? string.Empty);
        string bass = m.Groups[4].Success ? char.ToUpperInvariant(m.Groups[4].Value[0]) + m.Groups[4].Value[1..] : string.Empty;
        return new ChordWord(char.ToUpperInvariant(m.Groups[1].Value[0]) + m.Groups[2].Value, m.Groups[3].Value, bass);
    }

    /// <summary>Reads a chords text into bars (a dot shares a bar).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The bars.</returns>
    public static IReadOnlyList<IReadOnlyList<ChordWord>> ParseChords(string? text) =>
        [.. Unquote(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => (IReadOnlyList<ChordWord>)[.. w.Split('.').Select(ParseChord)])];

    /// <summary>The text of chords bars.</summary>
    /// <param name="bars">The bars.</param>
    /// <returns>The text (without quotes).</returns>
    public static string Chords(IEnumerable<IEnumerable<ChordWord>> bars) => string.Join(' ', (bars ?? []).Select(bar => string.Join('.', bar.Select(c => c.Name))));

    /// <summary>The pitch classes (0-11) of a chord, the bass first for an inversion; none for a word that is not understood.</summary>
    /// <param name="chord">The chord.</param>
    /// <returns>The classes.</returns>
    public static IReadOnlyList<int> ChordClasses(ChordWord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        if (chord.Raw is not null || !Qualities.TryGetValue(chord.Quality, out string? id)) return [];
        int root = PitchClass(chord.Root);
        IReadOnlyList<int> pitches = ChordPitches(60 + root, id);
        List<int> classes = [.. pitches.Select(p => p % 12).Distinct()];
        if (chord.Bass.Length == 0) return classes;
        int bass = PitchClass(chord.Bass);
        return [bass, .. classes.Where(c => c != bass)];
    }

    /// <summary>The pitches to hear a chord (around middle C, the bass an octave below when there is one).</summary>
    /// <param name="chord">The chord.</param>
    /// <returns>The pitches.</returns>
    public static IReadOnlyList<int> ChordSound(ChordWord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        if (chord.Raw is not null || !Qualities.TryGetValue(chord.Quality, out string? id)) return [];
        List<int> pitches = [.. ChordPitches(60 + PitchClass(chord.Root), id)];
        if (chord.Bass.Length > 0) pitches.Insert(0, 48 + PitchClass(chord.Bass));
        return pitches;
    }

    /// <summary>The text quoted when it was quoted or holds a space (a melody of several words must be quoted).</summary>
    /// <param name="text">The text.</param>
    /// <param name="quoted">Whether the line was quoted.</param>
    /// <returns>The value to write.</returns>
    public static string Quote(string text, bool quoted) => quoted || text.Any(char.IsWhiteSpace) || text.Length == 0 ? "\"" + text + "\"" : text;

    /// <summary>Whether a value is written in quotes.</summary>
    /// <param name="value">The value as written.</param>
    /// <returns>True when it is.</returns>
    public static bool IsQuoted(string? value) => (value ?? string.Empty).Trim() is var t && (t.StartsWith('"') || t.Length == 0);

    /// <summary>Whether two roots are the same note (A# and Bb are).</summary>
    /// <param name="a">A root.</param>
    /// <param name="b">Another root.</param>
    /// <returns>True when they are.</returns>
    public static bool SameRoot(string a, string b) => PitchClass(a) == PitchClass(b);

    /// <summary>Whether a quality as written is the quality of a choice (m and min are both minor; maj and an empty quality both major).</summary>
    /// <param name="written">The quality of the chord.</param>
    /// <param name="choice">The suffix of the choice.</param>
    /// <returns>True when they mean the same chord.</returns>
    public static bool SameQuality(string written, string choice) =>
        Qualities.TryGetValue(written ?? string.Empty, out string? a) && Qualities.TryGetValue(choice ?? string.Empty, out string? b) && a == b;

    // the shapes of RollTools (the same table as web/lib/chords.mjs); a quality without a shape there falls back to the triad
    private static IReadOnlyList<int> ChordPitches(int root, string id)
    {

        return RollTools.ChordPitches(root, id) ?? [root, root + 4, root + 7];
    }

    private static string Unquote(string? text)
    {
        string t = (text ?? string.Empty).Trim();
        return t.Length >= 2 && t[0] == '"' && t[^1] == '"' ? t[1..^1] : t;
    }

    private static int PitchClass(string name)
    {
        string n = (name ?? string.Empty).Trim();
        if (n.Length == 0) return 0;
        int pc = char.ToLowerInvariant(n[0]) switch { 'c' => 0, 'd' => 2, 'e' => 4, 'f' => 5, 'g' => 7, 'a' => 9, 'b' => 11, _ => 0 };
        if (n.Length > 1) pc += n[1] == '#' ? 1 : n[1] == 'b' ? -1 : 0;
        return ((pc % 12) + 12) % 12;
    }

    private static double? Number(Group group, double fallback)
    {
        if (!group.Success) return fallback;
        return double.TryParse(group.Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n) && n > 0 && n <= 4096 ? n : null;
    }

    private static int? Velocity(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v is >= 0 and <= 127 ? v : null;

    [GeneratedRegex(@"^([a-gA-G])([#b]?)(-?\d+)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NoteName();

    [GeneratedRegex(@"^([a-gA-G])([#b]?)(-?\d+)(?::(\d+(?:\.\d+)?|\.\d+))?(?::(\d+))?$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NoteWord();

    [GeneratedRegex(@"^[rR](?::(\d+(?:\.\d+)?|\.\d+))?$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RestWord();

    [GeneratedRegex("^(pp|p|mp|mf|f|ff|<|>)$", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MarkWord();

    [GeneratedRegex("^([A-Ga-g])([#b]?)([^/]*)(?:/([A-Ga-g][#b]?))?$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ChordName();
}
