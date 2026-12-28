using System.Globalization;

namespace Ample.Language;

/// <summary>
/// The shorthand of a midi-clip as notes: a melody (<c>c4:1 d4:1 e4:2 r:1</c>) and chord symbols (<c>Am F.G C/E</c>). The build (BuiltInRenderers, the midi-clip renderer) and the
/// note pipelines (a clip written with melody or chords read as a source, NoteFlow) use this one implementation, so a pipeline reads exactly the notes the clip plays.
/// Moved verbatim from the renderer (2026-11-17).
/// </summary>
public static class ClipShorthand
{
    private static readonly string[] Names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    /// <summary>Parses a chord name (<c>Am</c>, <c>F</c>, <c>C#m</c>, <c>Bb</c>) into a triad of MIDI notes around C3.</summary>
    public static int[] Triad(string chord)
    {
        string root = chord.Length > 1 && chord[1] is '#' or 'b' ? chord[..2] : chord[..1];
        bool minor = chord[root.Length..].StartsWith('m');
        int index = root.EndsWith('b') ? (Array.IndexOf(Names, root[..1]) + 11) % 12 : Array.IndexOf(Names, root);
        if (index < 0)
        {
            index = 0;
        }

        int baseNote = 48 + index;
        return [baseNote, baseNote + (minor ? 3 : 4), baseNote + 7];
    }

    /// <summary>
    /// The tones of one chord symbol: the root and quality of <see cref="NoteTheory.TryChord"/> (Am, F, G7, Cmaj7, Dsus4 ...), and a slash chord <c>C/E</c> puts the named bass note lowest
    /// (an inversion when it is a tone of the chord, otherwise an extra bass note below the root). <paramref name="legacyChords"/> reads it as 0.3.1 did (<see cref="ClipChords"/>).
    /// </summary>
    public static int[] ChordTones(string symbol, bool legacyChords) => ClipChords.Tones(symbol, legacyChords);

    /// <summary>The chords of one bar of the request (bar counted as the renderer counts it): the symbol of <c>chords[(bar - 1) % count]</c>, or several joined by <c>.</c> (<c>Am.F</c> is two chords of two beats) that share the bar evenly.</summary>
    public static IEnumerable<(int[] Notes, double Beat, double Beats)> ChordsOfBar(IReadOnlyList<string> chords, int bar, double beatsPerBar, bool legacyChords)
    {
        string[] parts = chords[(bar - 1) % chords.Count].Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) parts = ["C"];
        double each = beatsPerBar / parts.Length;
        return parts.Select((p, i) => (ChordTones(p, legacyChords), i * each, each));
    }

    // a clip that does not say its length: a loop of N plays or until bar N makes it that long (both at most 512); `loop on` has no end of its own, so it repeats the
    // melody to the melody's own length (MelodyBeats, trailing rests included), that is once, never up to int.MaxValue bars
    private static int UnsaidBars(string melody, ClipBars meter, ClipLoop? loop, bool legacyLengths, bool legacyBarLine = false) =>
        loop is { Plays: int.MaxValue, Until: int.MaxValue } ? BarsOf(MelodyBeats(melody, legacyLengths, legacyBarLine), meter) : int.MaxValue;

    /// <summary>The whole bars that so many beats from the start of a clip need.</summary>
    /// <param name="beats">The quarter notes.</param>
    /// <param name="meter">The bars of the clip.</param>
    /// <returns>At least 1.</returns>
    public static int BarsOf(double beats, ClipBars meter)
    {
        ArgumentNullException.ThrowIfNull(meter);
        return meter.Same ? (int)Math.Max(1, Math.Ceiling(beats / meter.FirstBeats)) : meter.Count((long)Math.Round(beats * NotePipeline.Beat));
    }

    /// <summary>The value of the <c>melody-lengths</c> option that keeps the old reading of a fraction as a melody length (one beat), as AMPLE 0.1.32 and before.</summary>
    public const string LegacyLengths = "ample-legacy-v0.1.32";

    /// <summary>Whether the <c>melody-lengths</c> option of a clip asks for the old reading (<see cref="LegacyLengths"/>).</summary>
    /// <param name="option">The text of the option, or null.</param>
    public static bool IsLegacyLengths(string? option) => string.Equals((option ?? string.Empty).Trim().Trim('"').Trim(), LegacyLengths, StringComparison.Ordinal);

    /// <summary>
    /// The length word of a melody note (<c>c4:1/8</c>) in beats. A fraction is a note value, a part of a whole note:
    /// 1/4 is one beat, 1/8 half a beat, 1/2 two, 3/8 one and a half; a plain number is beats.
    /// A word that is not a positive number or fraction is one beat; with <paramref name="legacyLengths"/> a fraction is one beat as well (AMPLE 0.1.32 and before).
    /// </summary>
    /// <param name="word">The text after the first colon.</param>
    /// <param name="legacyLengths">Read a fraction as one beat.</param>
    public static double LengthBeats(string word, bool legacyLengths = false)
    {
        int slash = word.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0)
        {
            int top = 0, bottom = 0;
            bool read = int.TryParse(word[..slash], NumberStyles.None, CultureInfo.InvariantCulture, out top)
                && int.TryParse(word[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out bottom)
                && top > 0 && bottom > 0;
            return !read || legacyLengths ? 1 : 4.0 * top / bottom;
        }

        return double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double b) && b > 0 ? b : 1;
    }

    /// <summary>
    /// The notes a midi-clip written with <c>melody</c> or <c>chords</c> plays, as compact note text (<c>bar:beat:length:pitch:velocity</c>, bars of the clip from 1), the same notes
    /// the midi-clip renderer makes for a clip that is not placed: a melody wins over chords, a melody stops at the end of the clip, chords repeat bar by bar over the clip.
    /// <paramref name="bars"/> is the length of the clip in bars, or null when the clip does not say it (a melody then runs to its end, chords play their list once).
    /// Null when the clip has neither (a clip with notes is read as notes).
    /// </summary>
    public static string? ClipNotes(string? melody, string? chords, int? bars, double beatsPerBar = 4.0, ClipLoop? loop = null, bool legacyLengths = false, bool legacyBarLine = false) =>
        ClipNotes(melody, chords, bars, ClipBars.Of(beatsPerBar), loop, legacyLengths, longNotes: false, legacyChords: false, legacyBarLine: legacyBarLine);

    /// <summary>The notes of a melody or a chord list as compact text, with the bars of the clip as they are in a song that changes its meter.</summary>
    /// <param name="melody">The melody, or null.</param>
    /// <param name="chords">The chords, or null.</param>
    /// <param name="bars">The length of the clip in bars, or null.</param>
    /// <param name="meter">The bars of the clip.</param>
    /// <param name="loop">The loop, or null.</param>
    /// <param name="legacyLengths">Read a fraction as one beat.</param>
    /// <param name="longNotes">Whether a note of the melody sounds over the bar line (<see cref="LongNotes"/>); it is then written as tied pieces.</param>
    /// <param name="legacyChords">Read the chord symbols as 0.3.1 did (<see cref="ClipChords"/>).</param>
    /// <param name="places">The placements of a clip that begins again at each (<see cref="ClipPlaces"/>), or null.</param>
    /// <param name="legacyBarLine">Read a lone | as a rest of one beat (ample 3 and older).</param>
    /// <returns>The text, or null without either.</returns>
    public static string? ClipNotes(
        string? melody, string? chords, int? bars, ClipBars meter, ClipLoop? loop, bool legacyLengths, bool longNotes, bool legacyChords, IReadOnlyList<ClipPlace>? places = null,
        bool legacyBarLine = false)
    {
        ArgumentNullException.ThrowIfNull(meter);
        static string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        List<string> entries = [];
        string tune = (melody ?? string.Empty).Trim().Trim('"');
        if (tune.Length > 0)
        {
            int length = bars ?? UnsaidBars(tune, meter, loop, legacyLengths, legacyBarLine);
            IEnumerable<(int, int, double, double, int)> notes = places is null
                ? MelodyLooped(tune, 1, length, meter, loop, legacyLengths, longNotes, legacyBarLine)
                : ClipPlaces.Melody(places, tune, meter, loop, legacyLengths, longNotes, legacyBarLine);
            foreach ((int bar, int pitch, double beat, double beats, int velocity, int tie, bool _) in LongNotes.Pieces(notes, meter))
            {
                entries.Add($"{bar}:{N(beat)}:{N(beats)}:{pitch}:{velocity}" + (tie > 0 ? $";tie={tie}" : string.Empty));
            }

            return string.Join(' ', entries);
        }

        List<string> list = ChordList(chords);
        if (list.Count == 0) return null;
        if (places is not null)
        {
            foreach ((int bar, int source) in ClipPlaces.ChordBars(places, loop, list.Count))
            {
                foreach ((int[] notes, double beat, double beats) in ChordsOfBar(list, source, meter.Beats(bar), legacyChords))
                {
                    entries.AddRange(notes.Select(pitch => $"{bar}:{N(beat)}:{N(beats)}:{pitch}:96"));
                }
            }

            return string.Join(' ', entries);
        }

        for (int bar = 1; bar <= (bars ?? list.Count); bar++)
        {
            if (loop is not null && !loop.Value.Allows(bar - 1, list.Count)) continue;
            foreach ((int[] notes, double beat, double beats) in ChordsOfBar(list, bar, meter.Beats(bar), legacyChords))
            {
                entries.AddRange(notes.Select(pitch => $"{bar}:{N(beat)}:{N(beats)}:{pitch}:96"));
            }
        }

        return string.Join(' ', entries);
    }

    /// <summary>
    /// The melody of a clip with its <c>loop</c> option (<see cref="ClipLoop"/>): null plays it once, as before; otherwise it repeats from its own length in bars as the option
    /// says, inside the clip.
    /// </summary>
    public static IEnumerable<(int Bar, int Pitch, double Beat, double Beats, int Velocity)> MelodyLooped(
        string text, int firstBar, int barCount, double beatsPerBar, ClipLoop? loop, bool legacyLengths = false, bool legacyBarLine = false) =>
        MelodyLooped(text, firstBar, barCount, ClipBars.Of(beatsPerBar), loop, legacyLengths, longNotes: false, legacyBarLine);

    /// <summary>A melody with the loop of its clip, with the bars as they are in a song that changes its meter: in a copy that falls in a shorter bar a note past its end is left out.</summary>
    /// <param name="text">The melody.</param>
    /// <param name="firstBar">The number of the first bar.</param>
    /// <param name="barCount">The bars of the clip.</param>
    /// <param name="meter">The bars of the clip, from 1.</param>
    /// <param name="loop">The loop, or null.</param>
    /// <param name="legacyLengths">Read a fraction as one beat.</param>
    /// <param name="longNotes">Whether a note sounds over the bar line, to the end of the clip or of the loop at most (<see cref="LongNotes"/>).</param>
    /// <param name="legacyBarLine">Read a lone | as a rest of one beat (ample 3 and older).</param>
    /// <returns>The notes.</returns>
    public static IEnumerable<(int Bar, int Pitch, double Beat, double Beats, int Velocity)> MelodyLooped(
        string text, int firstBar, int barCount, ClipBars meter, ClipLoop? loop, bool legacyLengths, bool longNotes, bool legacyBarLine = false)
    {
        ArgumentNullException.ThrowIfNull(meter);
        return Looped(text, firstBar, barCount, meter, loop, legacyLengths, longNotes, legacyBarLine);
    }

    private static IEnumerable<(int Bar, int Pitch, double Beat, double Beats, int Velocity)> Looped(
        string text, int firstBar, int barCount, ClipBars meter, ClipLoop? loop, bool legacyLengths, bool longNotes, bool legacyBarLine)
    {
        if (loop is null)
        {
            foreach (var note in MelodyWithVelocity(text, firstBar, barCount, meter, legacyLengths, longNotes, legacyBarLine)) yield return note;
            yield break;
        }

        int period = BarsOf(MelodyBeats(text, legacyLengths, legacyBarLine), meter);
        List<(int Bar, int Pitch, double Beat, double Beats, int Velocity)> one = [.. MelodyWithVelocity(text, firstBar, period, meter, legacyLengths, longNotes, legacyBarLine)];
        for (int k = 0; k < loop.Value.Plays && (long)k * period < barCount && k * period < loop.Value.Until; k++)
        {
            foreach (var note in one)
            {
                int relative = note.Bar - firstBar + (k * period);
                if (relative >= barCount || relative >= loop.Value.Until) continue;
                if (longNotes)
                {
                    if (meter.Beats(relative + 1) <= note.Beat) continue;
                    double sounds = LongNotes.Fit(meter, relative + 1, note.Beat, note.Beats, Math.Min(barCount, loop.Value.Until));
                    yield return (note.Bar + (k * period), note.Pitch, note.Beat, sounds, note.Velocity);
                    continue;
                }

                double room = meter.Same ? double.PositiveInfinity : meter.Beats(relative + 1) - note.Beat;
                if (room > 0) yield return (note.Bar + (k * period), note.Pitch, note.Beat, Math.Min(note.Beats, room), note.Velocity);
            }
        }
    }

    /// <summary>
    /// The chord symbols of a <c>chords</c> value, in order: the quotes around the value are not part of the first and last symbol (<c>"Am F G"</c> and <c>Am F G</c> are the same).
    /// The one reading, for the renderer and the note pipeline.
    /// </summary>
    /// <param name="chords">The value of the option.</param>
    /// <returns>The symbols.</returns>
    public static List<string> ChordList(string? chords) => [.. (chords ?? string.Empty).Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>Parses a melody such as <c>c4:1 d4:1 e4:2 r:1</c> (note name, optional # or b, octave, then beats; r is a rest, 1 beat when no length is given) into notes per bar. A note stops at the end of its bar.</summary>
    public static IEnumerable<(int Bar, int Pitch, double Beat, double Beats)> Melody(
        string text, int firstBar, int barCount, double beatsPerBar = 4.0, bool legacyLengths = false, bool legacyBarLine = false) =>
        MelodyWithVelocity(text, firstBar, barCount, beatsPerBar, legacyLengths, legacyBarLine).Select(n => (n.Bar, n.Pitch, n.Beat, n.Beats));

    /// <summary>Whether a melody has a length that the two readings read differently (<c>c4:1/8</c>: half a beat, or one beat with <see cref="LegacyLengths"/>).</summary>
    /// <param name="text">The melody.</param>
    /// <returns>True when a fraction is not one beat.</returns>
    public static bool HasFractionLengths(string? text)
    {
        foreach (string token in (text ?? string.Empty).Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = token.Split(':');
            if (parts.Length > 1 && LengthBeats(parts[1]) != LengthBeats(parts[1], legacyLengths: true)) return true;
        }

        return false;
    }

    /// <summary>
    /// The length of a melody in beats, rests included (a trailing rest is part of the melody: <c>c4:1 r:3</c> is 4 beats long). Dynamic markers and hairpins take no time. Not cut at a clip length.
    /// </summary>
    public static double MelodyBeats(string text, bool legacyLengths = false, bool legacyBarLine = false)
    {
        double at = 0;
        foreach (string token in (text ?? string.Empty).Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = token.Split(':');
            if (WordKind(token, legacyBarLine) is MelodyWordKind.Dynamic or MelodyWordKind.Hairpin or MelodyWordKind.BarLine) continue;
            at += parts.Length > 1 ? LengthBeats(parts[1], legacyLengths) : 1;
        }

        return at;
    }

    /// <summary>What a word of a melody is. The one reading for the build, <c>ample check</c> and the melody editor.</summary>
    public enum MelodyWordKind
    {
        /// <summary>A note: <c>c4</c>, <c>f#3:2</c>, <c>c4:1:110</c>.</summary>
        Note,

        /// <summary>A rest: <c>r</c>, <c>r:2</c>.</summary>
        Rest,

        /// <summary>A dynamic marker: <c>pp p mp mf f ff</c>. It takes no time.</summary>
        Dynamic,

        /// <summary>A crescendo or decrescendo: <c>&lt;</c>, <c>&gt;</c>. It takes no time.</summary>
        Hairpin,

        /// <summary>A lone <c>|</c>: a bar line. It takes no time from ample 4 (an older song reads it as <see cref="Unknown"/>).</summary>
        BarLine,

        /// <summary>Anything else: a typo such as <c>c</c> without an octave. The build takes it as a rest of one beat; a check says it is wrong.</summary>
        Unknown,
    }

    /// <summary>The kind of a melody word (the text between two spaces).</summary>
    /// <param name="token">The word.</param>
    /// <param name="legacyBarLine">Read a lone <c>|</c> as an unknown word that plays one beat (ample 3 and older).</param>
    /// <returns>The kind.</returns>
    public static MelodyWordKind WordKind(string token, bool legacyBarLine = false)
    {
        ArgumentNullException.ThrowIfNull(token);
        string[] parts = token.Split(':');
        string name = parts[0].ToLowerInvariant();
        if (parts.Length == 1 && DynamicMarkers.ContainsKey(name)) return MelodyWordKind.Dynamic;
        if (parts.Length == 1 && name is "<" or ">") return MelodyWordKind.Hairpin;
        if (parts.Length == 1 && name == "|" && !legacyBarLine) return MelodyWordKind.BarLine;
        if (name == "r") return MelodyWordKind.Rest;
        return NoteOf(name) is null ? MelodyWordKind.Unknown : MelodyWordKind.Note;
    }

    /// <summary>Whether a clip reads a lone <c>|</c> of its melody as a rest of one beat (ample 3 and older): the version of the block is under <see cref="AmpleVersions.BarLineFrom"/>.</summary>
    /// <param name="block">The clip.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True for an older clip.</returns>
    public static bool IsLegacyBarLine(BlockNode block, int songVersion) => AmpleVersions.OfBlock(block, songVersion) < AmpleVersions.BarLineFrom;

    /// <summary>The words of a melody text (the quotes around it are not part of a word).</summary>
    /// <param name="text">The melody.</param>
    /// <returns>The words, in order.</returns>
    public static string[] MelodyWords(string? text) => (text ?? string.Empty).Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The melody with every lone <c>|</c> written as <c>r</c> (the rest of one beat that ample 3 read), the other words and the quotes as they were.</summary>
    /// <param name="text">The melody.</param>
    /// <returns>The text.</returns>
    public static string BarLinesAsRests(string text) => string.Join(' ', (text ?? string.Empty).Split(' ').Select(w => w == "|" ? "r" : w));

    // the pitch class and the octave of a lower-case note name (c4, f#3, bb2), or null
    private static (int Semitone, int Octave)? NoteOf(string name)
    {
        if (name.Length < 2 || !"cdefgab".Contains(name[0])) return null;
        int semitone = name[0] switch { 'c' => 0, 'd' => 2, 'e' => 4, 'f' => 5, 'g' => 7, 'a' => 9, _ => 11 };
        int i = 1;
        if (name[i] == '#') { semitone++; i++; }
        else if (name[i] == 'b' && name.Length > i + 1) { semitone--; i++; }
        return int.TryParse(name[i..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int octave) ? (semitone, octave) : null;
    }

    /// <summary>The velocity of a dynamic marker word in a melody: <c>pp p mp mf f ff</c> (32 to 112 in steps of 16; <c>f</c> is the default of 96).</summary>
    public static readonly IReadOnlyDictionary<string, int> DynamicMarkers = new Dictionary<string, int>(StringComparer.Ordinal) { ["pp"] = 32, ["p"] = 48, ["mp"] = 64, ["mf"] = 80, ["f"] = 96, ["ff"] = 112 };

    /// <summary>Like <see cref="Melody"/>, with a MIDI velocity (1 to 127, default 96). A note can carry its own as a third field (<c>c4:1:110</c>); a marker word (<c>pp p mp mf f ff</c>, see <see cref="DynamicMarkers"/>) sets the velocity of the notes after it; <c>&lt;</c> (crescendo) or <c>&gt;</c> (decrescendo) ramps the notes after it, by their place in time, to the next marker word (to <c>ff</c> or <c>pp</c> at the end of the melody when none follows). A note with its own velocity is never changed by a marker. Markers take no time.</summary>
    public static IEnumerable<(int Bar, int Pitch, double Beat, double Beats, int Velocity)> MelodyWithVelocity(
        string text, int firstBar, int barCount, double beatsPerBar = 4.0, bool legacyLengths = false, bool legacyBarLine = false) =>
        MelodyWithVelocity(text, firstBar, barCount, ClipBars.Of(beatsPerBar), legacyLengths, longNotes: false, legacyBarLine);

    /// <summary>A melody with velocities, with the bars as they are in a song that changes its meter. </summary>
    /// <param name="text">The melody.</param>
    /// <param name="firstBar">The number of the first bar.</param>
    /// <param name="barCount">The most bars.</param>
    /// <param name="meter">The bars of the clip, from 1.</param>
    /// <param name="legacyLengths">Read a fraction as one beat.</param>
    /// <param name="longNotes">Whether a note sounds over the bar line, to the last bar at most (<see cref="LongNotes"/>); without it a note stops at the end of its bar.</param>
    /// <param name="legacyBarLine">Read a lone | as a rest of one beat (ample 3 and older).</param>
    /// <returns>The notes.</returns>
    public static IEnumerable<(int Bar, int Pitch, double Beat, double Beats, int Velocity)> MelodyWithVelocity(
        string text, int firstBar, int barCount, ClipBars meter, bool legacyLengths, bool longNotes, bool legacyBarLine = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(meter);
        double beatsPerBar = meter.FirstBeats;
        List<(int Bar, int Pitch, double Beat, double Beats, int Velocity)> result = [];
        List<double> starts = [];
        double at = 0;
        int current = 96;
        double hairAt = 0;
        int hairFrom = 0, hairDir = 0;
        List<int> hairNotes = [];

        void Resolve(int target, double endAt)
        {
            double span = endAt - hairAt;
            foreach (int index in hairNotes)
            {
                double t = span > 0 ? Math.Clamp((starts[index] - hairAt) / span, 0, 1) : 0;
                (int bar, int pitch, double beat, double beats, _) = result[index];
                result[index] = (bar, pitch, beat, beats, Math.Clamp((int)Math.Round(hairFrom + ((target - hairFrom) * t), MidpointRounding.AwayFromZero), 1, 127));
            }

            hairNotes = [];
            hairDir = 0;
        }

        foreach (string token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = token.Split(':');
            string name = parts[0].ToLowerInvariant();
            MelodyWordKind kind = WordKind(token, legacyBarLine);
            if (kind == MelodyWordKind.BarLine) continue;
            if (kind == MelodyWordKind.Dynamic)
            {
                int marker = DynamicMarkers[name];
                if (hairDir != 0) Resolve(marker, at);
                current = marker;
                continue;
            }

            if (kind == MelodyWordKind.Hairpin)
            {
                if (hairDir != 0) Resolve(hairDir > 0 ? 112 : 32, at);
                hairDir = name == "<" ? 1 : -1;
                hairAt = at;
                hairFrom = current;
                continue;
            }

            double beats = parts.Length > 1 ? LengthBeats(parts[1], legacyLengths) : 1;
            int barIndex;
            double beat;
            if (meter.Same)
            {
                barIndex = (int)(at / beatsPerBar);
                beat = at - (barIndex * beatsPerBar);
            }
            else
            {
                (int bar, long inBar) = meter.Place((long)Math.Round(at * NotePipeline.Beat));
                (barIndex, beat, beatsPerBar) = (bar - 1, inBar / (double)NotePipeline.Beat, meter.Beats(bar));
            }

            if (barIndex >= barCount)
            {
                break;
            }

            if (kind == MelodyWordKind.Note && NoteOf(name) is { } read)
            {
                (int semitone, int octave) = read;
                bool own = parts.Length > 2 && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out _);
                int velocity = own ? Math.Clamp(int.Parse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture), 1, 127) : current;
                if (hairDir != 0 && !own) hairNotes.Add(result.Count);
                starts.Add(at);
                double sounds = longNotes ? LongNotes.Fit(meter, barIndex + 1, beat, beats, barCount) : Math.Min(beats, beatsPerBar - beat);
                result.Add((firstBar + barIndex, Math.Clamp(12 * (octave + 1) + semitone, 0, 127), beat, sounds, velocity));
            }

            at += beats;
        }

        if (hairDir != 0) Resolve(hairDir > 0 ? 112 : 32, at);
        return result;
    }
}

/// <summary>
/// The <c>loop</c> option of a midi-clip: <c>off</c> plays the written part once, <c>on</c> repeats it to the end of the clip, <c>N</c> plays it N times, <c>until N</c> repeats it up to
/// the end of bar N of the clip. The part is the melody, the chord list or the notes (up to their last bar).
/// Without the option a clip does what it always did: chords repeat, melody and notes play once.
/// </summary>
/// <param name="Plays">How many times the part plays (<see cref="int.MaxValue"/>: to the end).</param>
/// <param name="Until">The first bar offset (0 based) that stays silent (<see cref="int.MaxValue"/>: none).</param>
public readonly record struct ClipLoop(int Plays, int Until)
{
    /// <summary>Reads the option text; null or empty gives no loop and true, a text that is not <c>off</c>, <c>on</c>, a whole number from 1 to 512 or <c>until N</c> gives false.</summary>
    /// <param name="text">The option text.</param>
    /// <param name="loop">The loop, or null for none.</param>
    public static bool TryParse(string? text, out ClipLoop? loop)
    {
        loop = null;
        string t = (text ?? string.Empty).Trim().Trim('"').Trim().ToLowerInvariant();
        if (t.Length == 0) return true;
        if (t == "off") { loop = new ClipLoop(1, int.MaxValue); return true; }
        if (t == "on") { loop = new ClipLoop(int.MaxValue, int.MaxValue); return true; }
        string[] words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool until = words.Length == 2 && words[0] == "until";
        bool shaped = words.Length == 1 || until;
        if (shaped && int.TryParse(words[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is >= 1 and <= 512)
        {
            loop = until ? new ClipLoop(int.MaxValue, n) : new ClipLoop(n, int.MaxValue);
            return true;
        }

        return false;
    }

    /// <summary>
    /// The notes of a clip with their <c>loop</c> applied: the part is the notes up to their last bar, it is copied as the loop says, and a note of a copy that falls outside the clip
    /// (or after "until") is left out. The one rule for structured notes: the renderer and the note pipeline (NoteFlow) both call it, so what is heard is what other blocks read.
    /// </summary>
    /// <typeparam name="T">A note.</typeparam>
    /// <typeparam name="TResult">What is made of a note in a copy.</typeparam>
    /// <param name="notes">The notes of the clip (copy 0).</param>
    /// <param name="barOf">The bar of a note counted from the start of the clip (0 based).</param>
    /// <param name="barCount">The length of the clip in bars.</param>
    /// <param name="make">Makes the note of a copy from the note, the copy number and the offset in bars.</param>
    /// <param name="maxNotes">The most notes made (default: the pipeline cap); the copies stop there.</param>
    /// <returns>The notes, copy by copy.</returns>
    public IEnumerable<TResult> Apply<T, TResult>(IReadOnlyList<T> notes, Func<T, int> barOf, int barCount, Func<T, int, int, TResult> make, int maxNotes = NotePipeline.MaxEvents)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(barOf);
        ArgumentNullException.ThrowIfNull(make);
        int period = notes.Count == 0 ? 1 : notes.Max(barOf) + 1;
        int limit = Math.Min(barCount, Until);
        int made = 0;
        for (int copy = 0; copy < Plays && (long)copy * period < limit; copy++)
        {
            foreach (T note in notes)
            {
                if (barOf(note) + (copy * period) >= limit) continue;   // the first play stops at `until` too
                if (made++ >= maxNotes) yield break;   // the pipeline's own cap (NotePipeline.MaxEvents)
                yield return make(note, copy, copy * period);
            }
        }
    }

    /// <summary>Whether the bar at this offset from the start of the clip plays, for a part of <paramref name="length"/> bars.</summary>
    /// <param name="offset">Bars since the start of the clip (0 based).</param>
    /// <param name="length">Bars of the part.</param>
    public bool Allows(int offset, int length) => offset < Until && (Plays == int.MaxValue || (long)offset < (long)length * Plays);
}
