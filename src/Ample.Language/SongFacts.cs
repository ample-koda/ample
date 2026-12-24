using System.Globalization;

namespace Ample.Language;

/// <summary>
/// What an upgrade step may know about the whole song, so that a migration writes a legacy word only where the migrated song would otherwise sound different
/// (owner, 2026-12-07): the meter, and which samplers can get a note tied over a bar line. Without facts (a single block) a step writes its word, which is
/// always the old sound.
/// </summary>
/// <param name="BeatsPerBar">The beats of a bar in quarter notes (4 in 4/4).</param>
/// <param name="Blocks">The blocks of the song.</param>
public sealed record SongFacts(double BeatsPerBar, IReadOnlyList<BlockNode> Blocks)
{
    /// <summary>The facts of a parsed song.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="blocks">The blocks.</param>
    /// <returns>The facts.</returns>
    public static SongFacts Of(ProjectInfo? project, IReadOnlyList<BlockNode> blocks) => new(project?.BeatsPerBar ?? 4.0, blocks);

    /// <summary>The facts of a parsed song with its helpers.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="blocks">The blocks.</param>
    /// <param name="helpers">The helpers and constants of the song.</param>
    /// <returns>The facts.</returns>
    public static SongFacts Of(ProjectInfo? project, IReadOnlyList<BlockNode> blocks, IEnumerable<HelperInfo> helpers) =>
        Of(project, blocks) with { Helpers = new HashSet<string>(helpers.Where(h => h.Kind == "helper").Select(h => h.Name), StringComparer.OrdinalIgnoreCase) };

    /// <summary>
    /// Gets what a host that knows the project says about a <c>set</c> value: the semitones the set sounds from its note names in the table of a version
    /// (set, version; <see cref="SetTuning.ShiftOf"/>). With it the migration writes the legacy tuning word only where the shift is not 0 (from ample 2) or
    /// changes (from ample 3); without it (a browser, a plain parse) it writes the word for every project folder.
    /// </summary>
    public Func<string, int, int>? SetShift { get; init; }

    /// <summary>
    /// Gets the blocks whose author takes the new sound in a migration (the dialog's "new sound" per block, <c>ample migrate --new-sound</c>): a step that is a
    /// sound choice (<see cref="UpgradeStep.Choice"/>) writes no old word into them. Null: every block keeps its sound. Never set for a build.
    /// </summary>
    public Func<BlockNode, bool>? NewSound { get; init; }

    /// <summary>Gets a value indicating whether a project folder is left out of the tuning step (used to see whether a song has any other change that is audible).</summary>
    public bool QuietFolders { get; init; }

    /// <summary>Gets the names of the helpers of the song (compared ignoring case): a call of one of them is the helper's, not the built-in step with its name.</summary>
    public IReadOnlySet<string> Helpers { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a note pipeline of the song can read the piece of a tied note (a <c>;tie=</c> mark): a clip that writes one, or notes from a file (a notes file or
    /// a MIDI file) that the song text does not show.
    /// </summary>
    public bool MayHaveTiedPieces => Blocks.Any(b => b.Type == "midi" || (b.Type == "midi-clip" && b.Parameters.Any(p => p.Name is "file" or "notes-file"
        || (p.Name == "notes" && p.Value.Contains(";tie=", StringComparison.Ordinal)))));

    /// <summary>Whether the song's bar is four beats (4/4, 2/2, 8/8): a note held below four beats is then held inside the bar.</summary>
    public bool FourBeats => Math.Abs(BeatsPerBar - 4.0) < 1e-9;

    /// <summary>
    /// Whether a block can receive a note that goes over a bar line (the build cuts it and marks the second piece tied). It answers no only when every note that
    /// reaches the block comes, through transpose or chord, from a midi-clip whose notes are all written inside one bar; anything it cannot read is a yes.
    /// </summary>
    /// <param name="block">The block that takes the notes.</param>
    /// <param name="legacyLengths">Whether a melody fraction is one beat (an ample 1 song).</param>
    /// <returns>True when a tie can reach the block.</returns>
    public bool MayTie(BlockNode block, bool legacyLengths = true) => MayTie(block, legacyLengths, false, new HashSet<string>(StringComparer.Ordinal));

    /// <summary>
    /// Like <see cref="MayTie(BlockNode, bool)"/>, for a tie whose first piece starts after the first beat of its bar: only such a piece can end a frame or two
    /// before the bar line (a piece from beat 1 lasts the whole bar, so it ends exactly there at any tempo and sample rate).
    /// </summary>
    /// <param name="block">The block that takes the notes.</param>
    /// <param name="legacyLengths">Whether a melody fraction is one beat (an ample 1 song).</param>
    /// <returns>True when such a tie can reach the block.</returns>
    public bool MayTieOffBeat(BlockNode block, bool legacyLengths = true) => MayTie(block, legacyLengths, true, new HashSet<string>(StringComparer.Ordinal));

    private bool MayTie(BlockNode block, bool legacyLengths, bool offBeat, HashSet<string> seen)
    {
        if (!seen.Add(block.Name)) return true;
        foreach (FromLine from in block.Froms.Where(f => f.Input == "notes"))
        {
            BlockNode? source = Blocks.FirstOrDefault(b => b.Name == from.Block);
            if (source is null) return true;
            if (source.Type == "midi-clip")
            {
                if (ClipMayTie(source, legacyLengths, offBeat)) return true;
            }
            else if (source.Type is "transpose" or "chord")
            {
                if (MayTie(source, legacyLengths, offBeat, seen)) return true;
            }
            else
            {
                return true;
            }
        }

        return false;
    }

    // the notes of a clip as compact text (bar:beat:beats:...): a note that ends after the bar it starts in is cut at the bar line
    // offBeat: only a note (or a saved tied piece) that starts after the first beat of its bar counts
    private bool ClipMayTie(BlockNode clip, bool legacyLengths, bool offBeat)
    {
        string? Value(string name) => clip.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        if (clip.Parameters.Any(p => p.Name is "loop" or "file" or "notes-file")) return true;
        string? notes = Value("notes");
        if (notes is null)
        {
            int? bars = int.TryParse(Value("bars")?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) ? b : null;
            bool legacy = Value("melody-lengths") is { } written ? ClipShorthand.IsLegacyLengths(written) : legacyLengths;
            notes = ClipShorthand.ClipNotes(Value("melody"), Value("chords"), bars, BeatsPerBar, null, legacy);
            if (notes is null) return Value("melody") is not null || Value("chords") is not null;
        }

        string text = notes.Trim().Trim('"');
        if (text.Contains('(', StringComparison.Ordinal)) return true;   // an expression: read only by the note pipeline
        foreach (string token in text.Split((char[])[' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = token.Split(':');
            if (parts.Length < 3
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double beat)
                || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double beats))
            {
                return true;
            }

            if (offBeat && beat == 0) continue;
            if (beat + beats > BeatsPerBar + 1e-9) return true;
            if (token.Contains(";tie=", StringComparison.Ordinal)) return true;   // a piece written with its tie id (the form a cut note is saved in)
        }

        return false;
    }
}
