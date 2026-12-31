using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// Which pieces of a clip go on with an earlier piece (<c>;tie=N</c>) and are not struck. Up to ample 3 every piece with a number that was seen before in the clip did, also of another
/// pitch: two clips that both count their ties from 0 and are merged lost a note where only the first piece counts (a <c>choke</c> input, the pressure a plugin gets). From ample 4 on a
/// piece goes on only with a piece of the same number, pitch and channel that ends where it starts (<c>tied-notes same-pitch</c>, the default); <c>tied-notes ample-legacy-v0.3.2</c>
/// keeps the old reading. A <c>gm</c> channel of a sequencer has the same word: there a second note with one number was struck again at the
/// bar line (<c>SequencerTies</c>). The twin is <c>clipNoteEvents</c> in <c>web/lib/preview-note-sources.mjs</c>.
/// </summary>
public static partial class TiedNotes
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "tied-notes";

    /// <summary>The word for a tie between pieces of one note (the default from ample 4 on).</summary>
    public const string SamePitch = "same-pitch";

    /// <summary>The word that keeps the reading of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a clip that says nothing has the new reading.</summary>
    public const int SamePitchFrom = 4;

    /// <summary>
    /// How far the end of a piece and the start of the next may lie apart, in millionths of a beat. It is as wide as the widest gap an instrument joins, so a marked piece is
    /// never lost to a rounded number: TieJoin allows 2 frames, and the start and the length are both cut down to a frame, so a gap of almost 4 frames can still join. At the
    /// highest tempo (300) and the rate of a song (44,100) that is 4 * 5 / 44,100 beat = 454 millionths. The instrument decides with its own frames, as it did in ample 3.
    /// </summary>
    public const int Tolerance = 500;

    // these instruments look themselves for the piece a tied piece goes on with (same pitch, ends where it starts), so they play both readings the same (measured, 2026-12-30)
    private static readonly HashSet<string> LookBack = new(StringComparer.Ordinal)
    {
        "synth", "modal", "physical", "opl", "piano", "bass", "miauw", "delay-llama", "mda-dx10", "mda-epiano", "mda-piano",
    };

    /// <summary>The rule. The bars of the clip tell whether its take differs (<see cref="Differs(BlockNode, ClipBars)"/>), so the word does not name it.</summary>
    public static readonly SoundWord Word = new(
        Parameter, SamePitch, Legacy, SamePitchFrom, new HashSet<string>(StringComparer.Ordinal) { "midi-clip", "sequencer" },
        block => block.Type != "midi-clip" ? MayTieInSequence(Value(block, "sequence")) : IsPipeline(block) || HasTwice(block))
    {
        NamesTheTake = false,
        DiffersInSong = (clip, song) =>
            // a build keeps the notes of an older song as they were, so its takes stay; only a text gets the word just where it can be heard
            clip.Type != "midi-clip" ? !song.WritesText || InSequence(clip, song)
            : !song.WritesText
                ? IsPipeline(clip) ? MayHoldTies(clip, song) : Compare(clip, BarsOf(clip, song)).Differs
                : Played(clip, song) is { Differs: true, Meets: bool meets } && MayBeHeard(clip, song, meets),
    };

    /// <summary>One piece as the clip plays it.</summary>
    /// <param name="Tie">Its number, or -1.</param>
    /// <param name="Pitch">The pitch.</param>
    /// <param name="Channel">The channel, or -1.</param>
    /// <param name="Pass">The pass of the loop or the placement it is in: a tie never goes from one pass to another.</param>
    /// <param name="Start">Where it starts, in millionths of a beat from the start of the clip.</param>
    /// <param name="Length">Its length.</param>
    public readonly record struct Piece(int Tie, int Pitch, int Channel, int Pass, long Start, long Length);

    /// <summary>A note as a piece.</summary>
    /// <param name="note">The note.</param>
    /// <param name="pass">The pass it is in.</param>
    /// <param name="bar">Where its bar starts, in millionths of a beat.</param>
    /// <returns>The piece.</returns>
    public static Piece PieceOf(StructuredMidiNote note, int pass, long bar)
    {
        ArgumentNullException.ThrowIfNull(note);
        return new(note.TieId, note.Pitch, note.Channel, pass, bar + note.BeatMicrobeats, note.LengthMicrobeats);
    }

    /// <summary>Whether a piece that is marked in one reading only meets another one of its pitch: what plays the notes then joins it in that reading.</summary>
    /// <param name="pieces">The pieces.</param>
    /// <param name="was">The marks of one reading.</param>
    /// <param name="now">The marks of the other.</param>
    /// <returns>True when one does.</returns>
    public static bool Meets(IReadOnlyList<Piece> pieces, IReadOnlyList<bool> was, IReadOnlyList<bool> now)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(was);
        ArgumentNullException.ThrowIfNull(now);
        EndsByPlace ends = new();
        foreach (Piece p in pieces) ends.Add((0, p.Pitch, 0, 0), p.Start + p.Length);
        return Enumerable.Range(0, pieces.Count).Any(i => was[i] != now[i] && ends.Near((0, pieces[i].Pitch, 0, 0), pieces[i].Start));
    }

    /// <summary>
    /// Whether a text with notes can hold a tie: the word (<c>tie=</c>, <c>.tie</c>), or an entry with all nine fields, of which the last one is the number. The one answer for the notes of a
    /// clip, a pipeline, a declaration and the rows of a sequence; a yes in doubt only costs a closer look.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>False when it surely holds none.</returns>
    public static bool MayTie(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        for (int at = 0; (at = text.IndexOf("tie", at, StringComparison.OrdinalIgnoreCase)) >= 0; at += 3)
        {
            if (at + 3 >= text.Length || char.ToLowerInvariant(text[at + 3]) != 's') return true;   // ties=join is the setting of a step, no tie
        }

        int fields = 1;
        foreach (char c in text)
        {
            if (c == ':') fields++;
            else if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '#' or '-' or '+')) fields = 1;
            if (fields == 9) return true;
        }

        return false;
    }

    /// <summary>Whether the text of a sequence can hold a tie in a gm channel: a mark, or a row that begins with <c>=</c>, which numbers its notes over a bar line itself.</summary>
    /// <param name="sequence">The text, or an empty one when it is in a file.</param>
    /// <returns>False when it surely holds none.</returns>
    public static bool MayTieInSequence(string sequence)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        return string.IsNullOrWhiteSpace(sequence) || (sequence.Contains("gm", StringComparison.Ordinal) && (MayTie(sequence) || HasFormula(sequence)));
    }

    // a row after its name begins with =, with a space before it; a setting (vol=-6) has none
    internal static bool HasFormula(string sequence) =>
        Enumerable.Range(1, Math.Max(0, sequence.Length - 1)).Any(i => sequence[i] == '=' && char.IsWhiteSpace(sequence[i - 1]));

    // the host reads the rows as the build does; what it cannot read keeps the old sound
    private static bool InSequence(BlockNode sequencer, SongFacts song) =>
        song.SequenceBends is { } host ? host.Ties(sequencer, song) != false : !song.QuietFolders;

    /// <summary>For every piece, whether it goes on with another one.</summary>
    /// <param name="pieces">The pieces in the order of the notes.</param>
    /// <param name="legacy">True for the reading of ample 1 to 3: every piece after the first with its number.</param>
    /// <returns>One answer for each piece.</returns>
    public static bool[] GoOn(IReadOnlyList<Piece> pieces, bool legacy)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        bool[] found = new bool[pieces.Count];
        if (legacy)
        {
            HashSet<(int, int)> seen = [];
            for (int i = 0; i < found.Length; i++) found[i] = pieces[i].Tie >= 0 && !seen.Add((pieces[i].Tie, pieces[i].Pass));
            return found;
        }

        // in the order of time: a piece goes on with one that starts before it, so two short pieces are never each other's predecessor
        EndsByPlace ends = new();
        foreach (IGrouping<long, int> together in Enumerable.Range(0, found.Length).Where(i => pieces[i].Tie >= 0).GroupBy(i => pieces[i].Start).OrderBy(g => g.Key))
        {
            foreach (int i in together) found[i] = ends.Near(KeyOf(pieces[i]), together.Key);
            foreach (int i in together) ends.Add(KeyOf(pieces[i]), together.Key + pieces[i].Length);
        }

        return found;
    }

    /// <summary>The pieces at or behind an edge that go on with a note from before it, straight away or through other pieces (<see cref="ClipWindow.WithoutHeld"/>).</summary>
    /// <param name="pieces">The pieces.</param>
    /// <param name="edge">The edge, in millionths of a beat from the start of the clip.</param>
    /// <returns>Their places in the list.</returns>
    internal static HashSet<int> HeldOver(IReadOnlyList<Piece> pieces, long edge)
    {
        HashSet<int> held = [];
        EndsByPlace ends = new();
        foreach (IGrouping<long, int> together in Enumerable.Range(0, pieces.Count).Where(i => pieces[i].Tie >= 0).GroupBy(i => pieces[i].Start).OrderBy(g => g.Key))
        {
            int[] goOn = [.. together.Where(i => together.Key < edge || ends.Near(KeyOf(pieces[i]), together.Key))];
            foreach (int i in goOn) ends.Add(KeyOf(pieces[i]), together.Key + pieces[i].Length);
            if (together.Key >= edge) held.UnionWith(goOn);
        }

        return held;
    }

    private static (int, int, int, int) KeyOf(Piece p) => (p.Tie, p.Pitch, Math.Max(0, p.Channel), p.Pass);

    // where pieces end, per voice: in steps as wide as the tolerance only the first and the last end of a step count, so a look is three lookups however many notes there are
    private sealed class EndsByPlace
    {
        private readonly Dictionary<((int, int, int, int) Voice, long Step), (long First, long Last)> steps = [];

        public void Add((int, int, int, int) voice, long end)
        {
            (long First, long Last) known = steps.GetValueOrDefault((voice, end / Tolerance), (end, end));
            steps[(voice, end / Tolerance)] = (Math.Min(known.First, end), Math.Max(known.Last, end));
        }

        public bool Near((int, int, int, int) voice, long start) => steps.ContainsKey((voice, start / Tolerance))
            || (steps.TryGetValue((voice, (start / Tolerance) - 1), out (long First, long Last) before) && before.Last >= start - Tolerance)
            || (steps.TryGetValue((voice, (start / Tolerance) + 1), out (long First, long Last) after) && after.First <= start + Tolerance);
    }

    /// <summary>Whether the two readings mark other pieces of the notes of a clip.</summary>
    /// <param name="clip">The clip, with its notes as they are played (no pipeline).</param>
    /// <param name="meter">The bars of the clip.</param>
    /// <returns>True when they do.</returns>
    public static bool Differs(BlockNode clip, ClipBars meter)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(meter);
        return Compare(clip, meter).Differs;
    }

    // whether the readings mark other pieces, and whether such a piece meets another one of its pitch: an instrument that looks back then joins it in one reading only
    private static (bool Differs, bool Meets) Compare(BlockNode clip, ClipBars meter)
    {
        if (!HasTwice(clip)) return (false, false);
        int ppq = int.TryParse(Value(clip, "ppq"), out int written) ? written : StructuredMidiNotes.MicrobeatsPerBeat;
        // hidden bars at the start (ClipWindow) lay the notes in other bars, as a next pass does
        bool again = clip.Parts.Count > 1 || ClipWindow.Hidden(clip) > 0 || clip.Parameters.Any(p => p.Name is "loop" or ClipPlaces.Parameter);
        // a pass that comes in other bars than the notes were written in may cut a note there
        if (!meter.Same && again) return (true, true);
        if (!StructuredMidiNotes.TryParse(Value(clip, "notes"), ppq, out IReadOnlyList<StructuredMidiNote> notes, meter)) return (true, true);
        Piece[] pieces = [.. notes.Select(n => PieceOf(n, 0, meter.Start(n.Bar)))];
        bool[] was = GoOn(pieces, legacy: true), now = GoOn(pieces, legacy: false);
        int[] changed = [.. Enumerable.Range(0, pieces.Length).Where(i => was[i] != now[i])];
        if (changed.Length == 0) return (false, false);
        // the next pass begins where this one ends, and a tied slide goes on with any voice
        if (again || changed.Any(i => notes[i].Slide != 0)) return (true, true);
        return (true, Meets(pieces, was, now));
    }

    // the same for the notes a clip plays: those a pipeline makes; where they are not known everything is possible
    private static (bool Differs, bool Meets) Played(BlockNode clip, SongFacts song)
    {
        if (!IsPipeline(clip)) return Compare(clip, BarsOf(clip, song));
        if (!MayHoldTies(clip, song)) return (false, false);
        return song.PlayedNotes?.Invoke(clip) is { } notes
            ? Compare(AmpleVersions.WithParameters(clip, [.. clip.Parameters.Where(p => p.Name != "notes"), new Parameter("notes", notes, clip.Line)]), BarsOf(clip, song))
            : (true, true);
    }

    private static ClipBars BarsOf(BlockNode clip, SongFacts song) => song.Bars?.Invoke(clip) ?? ClipBars.Of(song.BeatsPerBar);

    // whether what reads the notes of a clip can play the two readings differently. An instrument that looks back does so only where a changed piece meets another one of its pitch;
    // a choke input, a plugin, a block that passes the notes on (it moves or drops some) and what is not known (a module, another type) may always
    private static bool MayBeHeard(BlockNode clip, SongFacts song, bool meets) => song.ReadByUses.ContainsKey(clip.Name) || song.Blocks.Any(block =>
    {
        FromLine[] reads = [.. block.Froms.Where(f => f.Block == clip.Name && !f.Disabled)];
        return reads.Length > 0 && (meets || reads.Any(f => f.Input != "notes") || block.Froms.Count(f => f.Input == "notes" && !f.Disabled) > 1
            || !(LookBack.Contains(block.Type) || (block.Type == "sampler" && block.Sections.All(s => s.Kind != "choke"))));
    });   // a clip that nobody reads is not heard; a pipeline that names it has its own pieces

    // whether a pipeline can hold a tie: it writes one, something the song does not show may, or it reads another clip in a song with ties
    private static bool MayHoldTies(BlockNode clip, SongFacts song)
    {
        string notes = Value(clip, "notes");
        if (MayTie(notes) || song.ElsewhereMayTie) return true;
        if (!song.MayHaveTiedPieces && !song.Blocks.Any(b => b.Type == "midi-clip" && b.Parameters.Any(p => p.Name == LongNotes.Parameter))) return false;
        HashSet<string> names = [.. Name().Matches(notes).Select(m => m.Value)];
        return song.Helpers.Overlaps(names) || song.Blocks.Any(b => b.Name != clip.Name && names.Contains(b.Name));
    }

    [GeneratedRegex(@"[\p{L}_][\p{L}\p{N}_-]*", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Name();

    private static string Value(BlockNode clip, string name) => (clip.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim().Trim('"');

    private static bool IsPipeline(BlockNode clip) => NotePipeline.IsExpression(Value(clip, "notes"));

    // whether a number stands on two notes: the fifth mark after a ; or the ninth field
    private static bool HasTwice(BlockNode clip)
    {
        string notes = Value(clip, "notes");
        if (!MayTie(notes)) return false;
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string entry in notes.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            int marks = entry.IndexOf(';', StringComparison.Ordinal);
            string[] fields = (marks < 0 ? entry : entry[..marks]).Split(':');
            string? tie = fields.Length == 9 ? fields[8] : marks < 0 ? null : NoteMarks.Get(entry[(marks + 1)..], "tie");
            if (tie is not null && !seen.Add(int.TryParse(tie, out int n) ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : tie)) return true;
        }

        return false;
    }
}
