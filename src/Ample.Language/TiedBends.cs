using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// How the bends of notes are read. The bend of a note over a bar line: such a note is written as tied pieces with the same <c>;bend=</c>. Up to 0.3.1 every
/// piece glided from its own pitch, so the pitch jumped back at the bar line. From ample 4 pieces of one tie that follow each other and have the same
/// bend are one glide over the whole note; a piece with
/// another bend starts again, as before.
/// And its place: up to 0.3.1 the bend of a note of a midi-clip counted four quarters in every bar, so in 3/4 it began before its note and was shorter; from ample 4 it lies on its
/// note in every meter (PitchBend.MeterKey). One word holds both: <c>bends ample-legacy-v0.3.1</c> keeps the old reading in a midi-clip or a sequencer, <c>bends joined</c> asks for the
/// new one. Twin: web/lib/tied-bends.mjs; both read spec-tests/nectar/tied-bends.json.
/// </summary>
public static partial class TiedBends
{
    /// <summary>The name of the line.</summary>
    public const string Parameter = "bends";

    /// <summary>The word of the one glide (the default from ample 4 on).</summary>
    public const string Joined = "joined";

    /// <summary>The word of the old reading (0.3.1 is the last release that had it).</summary>
    public const string Legacy = "ample-legacy-v0.3.1";

    /// <summary>The first version whose blocks join the bend of tied pieces when they say nothing.</summary>
    public const int JoinsFrom = 4;

    // what two times rounded to six decimals can be apart, in millionths of a beat
    private const long Slack = 2;

    /// <summary>The block types the line belongs to: the ones that hold notes.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "midi-clip", "sequencer" };

    /// <summary>Whether a line of a block is the <c>bends</c> line. It is left out of the identity of a take: the plan names a joined bend only where there is one.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="name">The name of the line.</param>
    public static bool IsLine(string type, string name) => name == Parameter && Types.Contains(type);

    /// <summary>Whether a block joins the bend of tied pieces: its own line, else its version.</summary>
    /// <param name="block">The block.</param>
    /// <param name="version">The version the block is read as.</param>
    public static bool Joins(BlockNode block, int version)
    {
        ArgumentNullException.ThrowIfNull(block);
        string written = block.Parameters.LastOrDefault(p => p.Name == Parameter)?.Value ?? string.Empty;
        string word = Comments.WithoutTrailing(written).Trim().Trim('"').Trim();
        if (word.Equals(Legacy, StringComparison.OrdinalIgnoreCase)) return false;
        return word.Equals(Joined, StringComparison.OrdinalIgnoreCase) || version >= JoinsFrom;
    }

    /// <summary>
    /// The part of the bend that every piece plays: 0 to 1 is the whole of it. Only pieces of a joined bend are in the result, every other note glides from 0 to 1.
    /// </summary>
    /// <param name="notes">All notes of the text, also those outside the bars that are played.</param>
    /// <param name="barStart">Where a bar starts, in millionths of a beat.</param>
    /// <returns>The parts by note (the same object as in <paramref name="notes"/>).</returns>
    public static IReadOnlyDictionary<StructuredMidiNote, (decimal From, decimal To)> Parts(IReadOnlyList<StructuredMidiNote> notes, Func<int, long> barStart)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(barStart);
        Dictionary<StructuredMidiNote, (decimal From, decimal To)> parts = new(ReferenceEqualityComparer.Instance);
        List<List<StructuredMidiNote>> runs = [];
        Dictionary<(int Tie, int Pitch, int Channel, int Bank, int Program), (List<StructuredMidiNote> Run, long End)> open = [];
        long At(StructuredMidiNote n) => barStart(n.Bar) + n.BeatMicrobeats;
        foreach (StructuredMidiNote note in notes.Where(n => n.TieId >= 0 && n.Bend != 0).OrderBy(At))
        {
            (int, int, int, int, int) voice = (note.TieId, note.Pitch, Math.Max(0, note.Channel), Math.Max(0, note.Bank), Math.Max(0, note.Program));
            long at = At(note);
            if (!open.TryGetValue(voice, out (List<StructuredMidiNote> Run, long End) last) || last.Run[^1].Bend != note.Bend || Math.Abs(last.End - at) > Slack)
            {
                last = ([], at);
                runs.Add(last.Run);
            }

            last.Run.Add(note);
            open[voice] = (last.Run, at + note.LengthMicrobeats);
        }

        foreach (List<StructuredMidiNote> run in runs.Where(r => r.Count > 1))
        {
            decimal whole = run.Sum(n => (long)n.LengthMicrobeats);
            long before = 0;
            foreach (StructuredMidiNote piece in run)
            {
                long after = before + piece.LengthMicrobeats;
                parts[piece] = (Math.Round(before / whole, 9), Math.Round(after / whole, 9));
                before = after;
            }
        }

        return parts;
    }

    /// <summary>Whether a tied piece with a bend can be in the notes of a block: written there, made by a pipeline, or in a file that is not read here.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for yes, false for no, null when the block does not tell.</returns>
    public static bool? MayHave(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? Text(string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        if (block.Type == "sequencer")
        {
            if (Text("sequence") is not { } rows || string.IsNullOrWhiteSpace(rows)) return null;
            // a row that begins with = makes its notes, and cuts and ties them at a bar line, also without a step
            return Both(rows) ? true : rows.Contains("bend", StringComparison.Ordinal) && TiedNotes.HasFormula(rows) ? null : false;
        }

        if (block.Type != "midi-clip") return false;
        if (block.Parameters.Any(p => p.Name is "file" or "notes-file")) return null;
        string notes = Text("notes") ?? string.Empty;
        return NotePipeline.IsExpression(notes) ? null : Both(notes);

        // a note with a bend and a tie: ;tie=, or the ninth field of a note with a channel
        static bool Both(string text) => text.Contains("bend=", StringComparison.Ordinal) && text.Split([' ', '\t', '\n', '\r', '"'], StringSplitOptions.RemoveEmptyEntries)
            .Any(n => n.Contains("bend=", StringComparison.Ordinal) && (n.Contains("tie=", StringComparison.Ordinal) || n.Split(';')[0].Count(c => c == ':') >= 8));
    }

    /// <summary>Whether a midi-clip can hold a note with a bend, tied or not: what is heard at another place outside 4/4. A sequencer has a line of its own for its bars.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for yes, false for no, null when the block does not tell.</returns>
    public static bool? MayBend(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "midi-clip") return false;
        if (block.Parameters.Any(p => p.Name is "file" or "notes-file")) return null;
        string notes = block.Parameters.LastOrDefault(p => p.Name == "notes")?.Value ?? string.Empty;
        return NotePipeline.IsExpression(notes) ? null : notes.Contains("bend=", StringComparison.Ordinal);
    }

    /// <summary>What the two readings of the bends mean for a block that the step reaches, for the question of a migration: what was heard, or why it may be heard.</summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The facts of the song.</param>
    /// <returns>The sentence, and whether the sound surely changes; an empty text for a block that sounds the same.</returns>
    public static (string Text, bool Sure) Meaning(BlockNode block, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(song);
        if (ReferenceEquals(KeepLegacy(block, song), block)) return (string.Empty, false);
        if (!song.FourBeats && MayBend(block) == true)
        {
            return ("It has a bent note in a song that is not in 4/4: ample 3 bent before the note and for a shorter time, ample 4 bends the note from its start to its end.", true);
        }

        if (MayHave(block) == true || (block.Type == "sequencer" && song.SequenceBends?.Bends(block, song) == true))
        {
            return ("It has a bent note over a bar line: ample 3 began the bend again there, ample 4 goes on with it.", true);
        }

        string then = "a bent note over a bar line would go on with its bend" + (song.FourBeats ? "." : ", and every bend would lie on its note.");
        return (block.Type == "midi-clip" && !song.ShowsBend
            ? "The song imports a file or uses a module, and it is not known whether that bends notes. The old sound is kept to be safe. If it does, in the new sound " + then
                + " If it does not, both sound the same."
            : "Its notes are made by a formula or stand in a file that was not read: " + then, false);
    }

    /// <summary>
    /// Whether the text of a song may hold a bent note (<see cref="UpgradeStep.InText"/>): the word stands in it, or its notes come from somewhere else (a MIDI file, a sequence,
    /// a file that is imported, a module).
    /// </summary>
    /// <param name="lines">The lines of the song.</param>
    /// <returns>True when it may.</returns>
    public static bool MayBeIn(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Any(line => line.Contains("bend", StringComparison.OrdinalIgnoreCase) || line.Contains("notes-file", StringComparison.Ordinal) || Elsewhere().IsMatch(line));
    }

    [GeneratedRegex(@"^\s*(?:midi|sequencer|tracker|import|use|embedded)\s", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Elsewhere();

    /// <summary>
    /// The step from ample 3 (a sound choice): a block that may hold a tied bend, or a midi-clip that may hold any bend, and says nothing gets the word of the old reading (it
    /// reads the same in 4/4); any other block is left as it is.
    /// </summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepLegacy(BlockNode block) => KeepLegacy(block, fourBeats: false);

    private static BlockNode KeepLegacy(BlockNode block, bool fourBeats)
    {
        ArgumentNullException.ThrowIfNull(block);
        return !Types.Contains(block.Type) || (MayHave(block) == false && (fourBeats || MayBend(block) == false)) || block.Parameters.Any(p => p.Name == Parameter)
            ? block
            : AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter(Parameter, Legacy, block.Line)]);
    }

    /// <summary>The same step with the song known: a pipeline can only make a bend when the word stands somewhere in the song, or when the song reads notes from a file,
    /// and a host that knows the project reads the file of a sequencer. In 4/4 only a tied bend is heard otherwise.</summary>
    /// <param name="block">The block.</param>
    /// <param name="song">The song.</param>
    public static BlockNode KeepLegacy(BlockNode block, SongFacts song)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(song);
        if (block.Type == "sequencer" && MayHave(block) != false)
        {
            // the host reads the rows as the build does; what it cannot read keeps the old sound
            if (song.SequenceBends?.Bends(block, song) == false) return block;
            if (song.SequenceBends is null && song.QuietFolders) return block;
        }

        bool pipeline = block.Type == "midi-clip" && NotePipeline.IsExpression(block.Parameters.LastOrDefault(p => p.Name == "notes")?.Value ?? string.Empty);
        return pipeline && !song.MayBendNotes ? block : KeepLegacy(block, song.FourBeats);
    }
}
